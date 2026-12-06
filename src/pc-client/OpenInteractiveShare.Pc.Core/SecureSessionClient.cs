using System.Diagnostics;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using OpenInteractiveShare.Protocol;

namespace OpenInteractiveShare.Pc.Core;

/// <summary>
/// PC side of the local TLS session. The monitor is the TLS server; the PC is
/// always the outbound (client) side, so no inbound port is opened on Windows.
/// </summary>
public sealed class SecureSessionClient : IAsyncDisposable
{
    private readonly SessionOptions _options;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly LatestFrameQueue _frameQueue = new(2);
    private readonly object _stateGate = new();

    private TcpClient? _tcp;
    private SslStream? _tls;
    private CancellationTokenSource? _sessionCts;
    private Task? _readerTask;
    private Task? _writerTask;
    private Task? _heartbeatTask;
    private InputPolicy _inputPolicy = new();

    private string _sessionId = string.Empty;
    private string _sessionToken = string.Empty;
    private string? _lastRejectedInputReason;
    private long _lastPongMs;
    private long _lastInboundMs;
    private long _lastOutboundMs;
    private long _lastInboundWarnMs;
    private string _lastStage = "idle";
    private long _framesSent;
    private long _bytesSent;
    private long _rateLimitedInputs;
    private long _rejectedInputs;
    private long _inputApplyFailures;
    private long _invalidFrames;
    private int _lastInputApplyUs;
    private int _protocolErrors;
    private int _ended;
    private int _frameCounter;
    private int _lastWrittenFrameId;
    private int _lastRttMs = -1;
    private int _lastSendMs;
    private int _lastQuality;
    private SessionState _state = SessionState.Idle;

    public SecureSessionClient(SessionOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public event Action<InputMessage>? InputReceived;
    /// <summary>
    /// Raised when applying an input event failed (for example Windows denied
    /// SendInput). The event is informational: the session stays alive and the
    /// subscriber is expected to release any held mouse buttons.
    /// </summary>
    public event Action<InputMessage, Exception>? InputApplyFailed;
    /// <summary>Free-form connection diagnostics for the UI log (never contains secrets).</summary>
    public event Action<string>? Diagnostics;
    public event Action<SessionEndedEventArgs>? SessionEnded;
    public event Action<long>? RoundTripMeasured;
    public event Action? StateChanged;

    public SessionState State
    {
        get { lock (_stateGate) { return _state; } }
    }

    public string? TlsProtocol { get; private set; }
    public string? CipherSuite { get; private set; }
    public string? CertificateFingerprint { get; private set; }
    public string? MonitorName { get; private set; }
    public string? LastError { get; private set; }
    public string SessionId => _sessionId;
    public long FramesSent => Interlocked.Read(ref _framesSent);
    public long BytesSent => Interlocked.Read(ref _bytesSent);
    public long DroppedFrames => _frameQueue.DroppedCount;
    public long RateLimitedInputs => Interlocked.Read(ref _rateLimitedInputs);
    /// <summary>Input events rejected by the input policy (replay, bad values, unknown action).</summary>
    public long RejectedInputs => Interlocked.Read(ref _rejectedInputs);
    /// <summary>Input events that passed validation but could not be applied locally.</summary>
    public long InputApplyFailures => Interlocked.Read(ref _inputApplyFailures);
    /// <summary>Local cost of applying the last input event (mouse injection only).</summary>
    public int LastInputApplyMicroseconds => Volatile.Read(ref _lastInputApplyUs);
    /// <summary>Captured frames rejected locally (invalid dimensions/quality/size).</summary>
    public long InvalidFrames => Interlocked.Read(ref _invalidFrames);
    public int ProtocolErrors => Volatile.Read(ref _protocolErrors);
    public int LastRoundTripMs => Volatile.Read(ref _lastRttMs);
    /// <summary>Diagnostic text for the most recent input event the policy rejected.</summary>
    public string? LastRejectedInputReason => Volatile.Read(ref _lastRejectedInputReason);
    public int LastEncodeAndQueueMs => Volatile.Read(ref _lastSendMs);
    public int LastFrameQuality => Volatile.Read(ref _lastQuality);
    public int QueuedFrames => _frameQueue.Count;

    /// <summary>
    /// Connection stage the client is in, or the stage it failed in: idle,
    /// connect, tls, pairing, awaiting_approval, starting, streaming. Reported in
    /// the UI log so a failed attempt can be pinpointed without guessing.
    /// </summary>
    public string LastStage => Volatile.Read(ref _lastStage);

    /// <summary>Milliseconds since the last inbound byte was fully received (-1 when unknown).</summary>
    public long SinceLastInboundMs => Since(_lastInboundMs);

    /// <summary>Milliseconds since the last successful write completed (-1 when unknown).</summary>
    public long SinceLastOutboundMs => Since(_lastOutboundMs);

    private static long Since(long stamp)
    {
        long value = Volatile.Read(ref stamp);
        return value == 0 ? -1 : Math.Max(0, Environment.TickCount64 - value);
    }

    public async Task<PairResultMessage> PairAsync(CancellationToken cancellationToken = default)
    {
        if (State != SessionState.Idle)
        {
            throw new InvalidOperationException("PairAsync can only be called once per session instance.");
        }

        if (!ProtocolValidator.IsSixDigitCode(_options.PairingCode))
        {
            throw new ArgumentException("Pairing code must contain exactly six digits.", nameof(_options));
        }

        SetState(SessionState.Connecting);
        SetStage("connect");
        try
        {
            await ConnectWithSingleRetryAsync(cancellationToken).ConfigureAwait(false);

            SetStage("tls");
            _tls = new SslStream(_tcp!.GetStream(), leaveInnerStreamOpen: false, OnRemoteCertificate);
            using var tlsCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            tlsCts.CancelAfter(_options.TlsHandshakeTimeout);
            await _tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = ProtocolConstants.TlsServerName,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                AllowRenegotiation = false
            }, tlsCts.Token).ConfigureAwait(false);

            TlsProtocol = _tls.SslProtocol.ToString();
            CipherSuite = _tls.NegotiatedCipherSuite.ToString();
            SetState(SessionState.AwaitingApproval);

            byte[] nonce = RandomNumberGenerator.GetBytes(32);
            var request = new PairRequestMessage
            {
                ProtocolVersion = ProtocolConstants.Version,
                Code = _options.PairingCode,
                PcName = Truncate(_options.PcName, 64),
                PcId = Truncate(_options.PcId, 128),
                ClientNonce = Convert.ToBase64String(nonce)
            };

            if (!ProtocolValidator.ValidatePairRequest(request, out string requestError))
            {
                throw new ProtocolException(requestError);
            }

            SetStage("pairing");
            await SendControlAsync(request, cancellationToken).ConfigureAwait(false);

            SetStage("awaiting_approval");
            using var approvalCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            approvalCts.CancelAfter(_options.PairResultTimeout);

            while (true)
            {
                WireFrame? frame = await FrameCodec.ReadAsync(_tls, approvalCts.Token).ConfigureAwait(false);
                if (frame is null)
                {
                    throw new EndOfStreamException("Monitor closed the connection before approving.");
                }

                MarkInbound();

                if (frame.Type != FrameType.ControlJson ||
                    !ProtocolJson.TryGetMessageType(frame.Payload, out string? type))
                {
                    throw new ProtocolException("Monitor sent an invalid pairing frame.");
                }

                if (type == MessageTypes.Error)
                {
                    ErrorMessage error = ProtocolJson.Deserialize<ErrorMessage>(frame.Payload);
                    throw new ProtocolException($"{error.Code}: {error.Message}");
                }

                if (type != MessageTypes.PairResult)
                {
                    throw new ProtocolException($"Unexpected message while pairing: {type}");
                }

                PairResultMessage result = ProtocolJson.Deserialize<PairResultMessage>(frame.Payload);
                if (result.ProtocolVersion != ProtocolConstants.Version)
                {
                    throw new ProtocolException("Monitor uses an incompatible protocol version.");
                }

                if (!result.Accepted)
                {
                    SetState(SessionState.Disconnected);
                    CloseTransport();
                    return result;
                }

                if (string.IsNullOrWhiteSpace(result.SessionId) ||
                    string.IsNullOrWhiteSpace(result.SessionToken))
                {
                    throw new ProtocolException("Monitor accepted pairing but did not provide a session.");
                }

                _sessionId = result.SessionId;
                _sessionToken = result.SessionToken;
                MonitorName = result.MonitorName;
                return result;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            SetState(SessionState.Failed);
            CloseTransport();
            throw new TimeoutException("Monitor did not respond in time.");
        }
        catch
        {
            SetState(SessionState.Failed);
            CloseTransport();
            throw;
        }
    }

    public async Task StartSessionAsync(CancellationToken cancellationToken = default)
    {
        if (State != SessionState.AwaitingApproval || _tls is null)
        {
            throw new InvalidOperationException("A successful pairing is required first.");
        }

        SetState(SessionState.StartingStream);
        SetStage("starting");
        try
        {
            await SendControlAsync(new SessionStartMessage
            {
                SessionId = _sessionId,
                SessionToken = _sessionToken,
                Width = _options.Width,
                Height = _options.Height,
                FpsCap = _options.FpsCap
            }, cancellationToken).ConfigureAwait(false);

            using var readyCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            readyCts.CancelAfter(_options.SessionStartTimeout);

            while (true)
            {
                WireFrame? frame = await FrameCodec.ReadAsync(_tls, readyCts.Token).ConfigureAwait(false);
                if (frame is null)
                {
                    throw new EndOfStreamException("Monitor closed the connection while starting the stream.");
                }

                MarkInbound();

                if (frame.Type != FrameType.ControlJson ||
                    !ProtocolJson.TryGetMessageType(frame.Payload, out string? type))
                {
                    throw new ProtocolException("Monitor sent an invalid stream-start frame.");
                }

                if (type == MessageTypes.Error)
                {
                    ErrorMessage error = ProtocolJson.Deserialize<ErrorMessage>(frame.Payload);
                    throw new ProtocolException($"{error.Code}: {error.Message}");
                }

                if (type != MessageTypes.SessionReady)
                {
                    throw new ProtocolException($"Unexpected message while starting stream: {type}");
                }

                SessionReadyMessage ready = ProtocolJson.Deserialize<SessionReadyMessage>(frame.Payload);
                if (!string.Equals(ready.SessionId, _sessionId, StringComparison.Ordinal))
                {
                    throw new ProtocolException("Monitor acknowledged the wrong session.");
                }

                break;
            }

            long now = Environment.TickCount64;
            _lastPongMs = now;
            Volatile.Write(ref _lastInboundMs, now);
            Volatile.Write(ref _lastOutboundMs, now);
            _sessionCts = new CancellationTokenSource();
            SetState(SessionState.Streaming);
            SetStage("streaming");
            _readerTask = Task.Run(() => ReaderLoopAsync(_sessionCts.Token));
            _writerTask = Task.Run(() => WriterLoopAsync(_sessionCts.Token));
            _heartbeatTask = Task.Run(() => HeartbeatLoopAsync(_sessionCts.Token));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The monitor accepted the pairing but never confirmed the stream
            // start. Report it as a timeout with a clear stage, never as a bare
            // "task was canceled".
            SetState(SessionState.Failed);
            CloseTransport();
            throw new TimeoutException("The monitor did not confirm the session start in time.");
        }
        catch
        {
            SetState(SessionState.Failed);
            CloseTransport();
            throw;
        }
    }

    /// <summary>Queues a frame; when the queue is full, the oldest frame is dropped.</summary>
    public bool TryQueueFrame(JpegFrame frame)
    {
        if (State != SessionState.Streaming)
        {
            return false;
        }

        // Invalid frames are rejected here, where they are produced. They must
        // never reach the writer, because a validation failure there would tear
        // down the whole session over a single bad capture.
        if (!VideoFrameCodec.IsValid(frame))
        {
            Interlocked.Increment(ref _invalidFrames);
            return false;
        }

        if (frame.FrameId <= 0)
        {
            frame = frame with { FrameId = Interlocked.Increment(ref _frameCounter) };
        }

        return _frameQueue.Enqueue(frame);
    }

    public async Task DisconnectAsync(string reason = "user")
    {
        SessionState state = State;
        if (state is SessionState.Disconnected or SessionState.Failed or SessionState.Idle)
        {
            return;
        }

        SetState(SessionState.Disconnecting);
        try
        {
            if (_tls is not null && !string.IsNullOrEmpty(_sessionId))
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await SendControlAsync(new DisconnectMessage
                {
                    SessionId = _sessionId,
                    Reason = reason
                }, cts.Token).ConfigureAwait(false);
            }
        }
        catch
        {
            // Best effort only; the socket is closed below.
        }

        EndSession(SessionEndReason.UserDisconnect);
        await Task.CompletedTask.ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync().ConfigureAwait(false);
        _frameQueue.Clear();
        CloseTransport();
        _writeGate.Dispose();
    }

    private async Task ReaderLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                WireFrame? frame;
                using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    // This timeout only unblocks the read so liveness can be
                    // re-evaluated; it never ends the session by itself. A
                    // single slow moment (Wi-Fi retransmission, GC pause, radio
                    // power saving) must not tear down a working stream.
                    readCts.CancelAfter(_options.HeartbeatTimeout);
                    frame = await FrameCodec.ReadAsync(_tls!, readCts.Token).ConfigureAwait(false);
                }

                if (frame is null)
                {
                    EndSession(SessionEndReason.PeerClosed);
                    return;
                }

                MarkInbound();

                if (frame.Type != FrameType.ControlJson ||
                    !ProtocolJson.TryGetMessageType(frame.Payload, out string? type))
                {
                    RegisterProtocolError("Monitor noto'g'ri kadr yubordi.");
                    continue;
                }

                switch (type)
                {
                    case MessageTypes.Input:
                    {
                        InputMessage message = ProtocolJson.Deserialize<InputMessage>(frame.Payload);
                        InputPolicyResult result = _inputPolicy.Evaluate(message, _sessionId, Environment.TickCount64);
                        if (result.Disposition == InputDisposition.Accepted)
                        {
                            ApplyInput(message);
                        }
                        else if (result.Disposition == InputDisposition.RateLimited)
                        {
                            Interlocked.Increment(ref _rateLimitedInputs);
                        }
                        else
                        {
                            // A rejected input is never applied, so it cannot corrupt
                            // the local input state. It is counted and reported, but it
                            // must not tear down an otherwise healthy screen-sharing
                            // session (a burst of duplicates would otherwise do so).
                            Interlocked.Increment(ref _rejectedInputs);
                            Volatile.Write(ref _lastRejectedInputReason, result.Reason);
                        }

                        break;
                    }

                    case MessageTypes.Pong:
                    {
                        PongMessage pong = ProtocolJson.Deserialize<PongMessage>(frame.Payload);
                        long now = Environment.TickCount64;
                        _lastPongMs = now;
                        long rtt = Math.Clamp(now - pong.Timestamp, 0, 60_000);
                        Volatile.Write(ref _lastRttMs, (int)rtt);
                        RoundTripMeasured?.Invoke(rtt);
                        break;
                    }

                    case MessageTypes.Ping:
                    {
                        PingMessage ping = ProtocolJson.Deserialize<PingMessage>(frame.Payload);
                        await SendControlAsync(new PongMessage { Timestamp = ping.Timestamp }, cancellationToken)
                            .ConfigureAwait(false);
                        _lastPongMs = Environment.TickCount64;
                        break;
                    }

                    case MessageTypes.Disconnect:
                    {
                        DisconnectMessage disconnect = ProtocolJson.Deserialize<DisconnectMessage>(frame.Payload);
                        EndSession(
                            disconnect.Reason == "user"
                                ? SessionEndReason.PeerDisconnect
                                : SessionEndReason.PeerSessionEnded,
                            disconnect.Reason);
                        return;
                    }

                    case MessageTypes.Error:
                    {
                        ErrorMessage error = ProtocolJson.Deserialize<ErrorMessage>(frame.Payload);
                        EndSession(SessionEndReason.PeerError, $"{error.Code}: {error.Message}");
                        return;
                    }

                    default:
                        RegisterProtocolError($"Kutilmagan xabar turi: {type}");
                        break;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (OperationCanceledException)
        {
            // A read timeout is expected while the peer is quiet; liveness is
            // decided by the heartbeat loop, which knows whether the transport
            // still makes progress in either direction.
            EndSessionIfPeerIsDead();
        }
        catch (Exception ex)
        {
            EndSession(SessionEndReason.TransportError, exception: ex);
        }
    }

    private async Task WriterLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                JpegFrame frame = await _frameQueue.DequeueAsync(cancellationToken).ConfigureAwait(false);
                long started = Stopwatch.GetTimestamp();
                await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    SslStream tls = _tls
                        ?? throw new InvalidOperationException("TLS transport was closed before the frame was written.");

                    // A partially written frame can never be resumed: the byte
                    // stream would lose its frame boundaries, so any write error
                    // ends the session instead of being retried.
                    await VideoFrameCodec.WriteAsync(tls, frame, cancellationToken).ConfigureAwait(false);
                    MarkOutbound();
                }
                finally
                {
                    _writeGate.Release();
                }

                int elapsedMs = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                Volatile.Write(ref _lastWrittenFrameId, frame.FrameId);
                Interlocked.Increment(ref _framesSent);
                Interlocked.Add(ref _bytesSent, frame.Jpeg.LongLength + VideoFrameCodec.HeaderSize + 5);
                Volatile.Write(ref _lastSendMs, elapsedMs);
                Volatile.Write(ref _lastQuality, frame.Quality);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            // Frame id/size and the queue state make it possible to tell a local
            // write failure apart from the monitor closing the transport.
            string detail = $"frame={Volatile.Read(ref _lastWrittenFrameId)} " +
                            $"bytes={Interlocked.Read(ref _bytesSent)} " +
                            $"queued={_frameQueue.Count} dropped={_frameQueue.DroppedCount} " +
                            $"invalid={Interlocked.Read(ref _invalidFrames)} " +
                            $"inboundGapMs={SinceLastInboundMs} outboundGapMs={SinceLastOutboundMs}";
            if (Volatile.Read(ref _framesSent) < 5)
            {
                Diagnose("Video yozish sessiya boshlanishidanoq muvaffaqiyatsiz bo'ldi " +
                         "(transport monitor tomonidan yopilgan bo'lishi mumkin).");
            }

            EndSession(SessionEndReason.VideoSendFailed, detail, ex);
        }
    }

    private async Task HeartbeatLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(_options.HeartbeatInterval, cancellationToken).ConfigureAwait(false);

                if (PeerLooksDead())
                {
                    EndSession(SessionEndReason.PeerTimeout);
                    return;
                }

                long now = Environment.TickCount64;
                await SendControlAsync(new PingMessage { Timestamp = now }, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            EndSession(SessionEndReason.HeartbeatError, exception: ex);
        }
    }

    private async Task SendControlAsync<T>(T message, CancellationToken cancellationToken)
    {
        // A closed transport is a normal state (session already ending), not an
        // error: control messages are simply dropped instead of throwing.
        SslStream? tls = _tls;
        if (tls is null)
        {
            return;
        }

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await FrameCodec.WriteControlAsync(tls, message, cancellationToken).ConfigureAwait(false);
            MarkOutbound();
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <summary>
    /// Applies one validated input event. A failure here (for example SendInput
    /// being denied by Windows) is contained: it is counted, reported and the
    /// subscriber releases held buttons, but the screen-sharing session and the
    /// video stream continue untouched.
    /// </summary>
    private void ApplyInput(InputMessage message)
    {
        Action<InputMessage>? handler = InputReceived;
        if (handler is null)
        {
            return;
        }

        long started = Stopwatch.GetTimestamp();
        try
        {
            handler(message);
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _inputApplyFailures);
            try
            {
                InputApplyFailed?.Invoke(message, ex);
            }
            catch
            {
                // Diagnostics must never break the reader loop.
            }
        }
        finally
        {
            double microseconds = Stopwatch.GetElapsedTime(started).TotalMicroseconds;
            Volatile.Write(ref _lastInputApplyUs, (int)Math.Clamp(microseconds, 0, int.MaxValue));
        }
    }

    private void SetStage(string stage) => Volatile.Write(ref _lastStage, stage);

    private void MarkInbound()
    {
        Volatile.Write(ref _lastInboundMs, Environment.TickCount64);
        Volatile.Write(ref _lastInboundWarnMs, 0);
    }

    private void MarkOutbound() => Volatile.Write(ref _lastOutboundMs, Environment.TickCount64);

    /// <summary>
    /// Liveness rule for a LAN stream, checked by the heartbeat loop:
    ///
    ///  1. dead when nothing arrived and nothing could be written for a full
    ///     heartbeat timeout (both directions stalled),
    ///  2. dead when nothing arrived for twice the heartbeat timeout, even while
    ///     writing still succeeds (the peer acknowledges video but its session
    ///     no longer answers).
    ///
    /// A one-way stall therefore no longer ends a healthy screen-sharing session
    /// the moment a single ping is late.
    /// </summary>
    private bool PeerLooksDead()
    {
        long now = Environment.TickCount64;
        long timeoutMs = (long)_options.HeartbeatTimeout.TotalMilliseconds;
        long hardTimeoutMs = timeoutMs * 2;

        long inboundGap = now - Volatile.Read(ref _lastInboundMs);
        long outboundGap = now - Volatile.Read(ref _lastOutboundMs);

        if (inboundGap > hardTimeoutMs)
        {
            Diagnose($"Monitor {inboundGap / 1000} s dan beri javob bermadi (yozish davom etgan bo'lsa ham).");
            return true;
        }

        if (inboundGap > timeoutMs && outboundGap > timeoutMs)
        {
            Diagnose("Aloqa ikki tomonga ham to'xtadi (o'qish ham, yozish ham).");
            return true;
        }

        if (inboundGap > timeoutMs && now - Volatile.Read(ref _lastInboundWarnMs) > timeoutMs)
        {
            Volatile.Write(ref _lastInboundWarnMs, now);
            string progress = outboundGap < timeoutMs
                ? "video yozilmoqda, javob kutilmoqda"
                : "yozish ham sekinlashgan";
            Diagnose($"Monitor {inboundGap / 1000} s dan beri javob bermadi ({progress}); sessiya davom etmoqda.");
        }

        return false;
    }

    /// <summary>Ends the session only when the peer is genuinely gone.</summary>
    private void EndSessionIfPeerIsDead()
    {
        if (PeerLooksDead())
        {
            EndSession(SessionEndReason.PeerTimeout);
        }
    }

    private void Diagnose(string message)
    {
        try
        {
            Diagnostics?.Invoke(message);
        }
        catch
        {
            // Diagnostics must never affect the session.
        }
    }

    private async Task ConnectWithSingleRetryAsync(CancellationToken cancellationToken)
    {
        try
        {
            await ConnectOnceAsync(_options.ConnectTimeout, cancellationToken).ConfigureAwait(false);
            return;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or TimeoutException)
        {
            // Exactly one bounded retry, only before any TLS or pairing byte is
            // sent: a monitor whose Wi-Fi radio is in power saving often misses
            // the first SYN. This cannot create a duplicate session because no
            // session exists yet.
            Diagnose("TCP ulanish birinchi urinishda o'rnatilmadi " +
                     $"({ex.GetType().Name}); qayta urinilmoqda…");
        }

        await ConnectOnceAsync(_options.ConnectRetryTimeout, cancellationToken).ConfigureAwait(false);
    }

    private async Task ConnectOnceAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        CloseTransport();
        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connectCts.CancelAfter(timeout);
        _tcp = new TcpClient
        {
            NoDelay = true,
            SendBufferSize = 512 * 1024,
            ReceiveBufferSize = 256 * 1024
        };
        try
        {
            await _tcp.ConnectAsync(_options.Host, _options.Port, connectCts.Token).ConfigureAwait(false);
        }
        catch
        {
            CloseTransport();
            throw;
        }
    }

    private void RegisterProtocolError(string reason)
    {
        int count = Interlocked.Increment(ref _protocolErrors);
        if (count >= 20)
        {
            EndSession(SessionEndReason.ProtocolError, reason);
        }
    }

    private void EndSession(SessionEndReason reason, string? detail = null, Exception? exception = null)
    {
        if (Interlocked.Exchange(ref _ended, 1) != 0)
        {
            return;
        }

        // The stage is intentionally not overwritten here: it must stay at the
        // step where the failure happened, which is what the UI reports.
        if (reason.IsError())
        {
            LastError = detail is null ? reason.ToDiagnosticCode() : $"{reason.ToDiagnosticCode()}:{detail}";
        }

        SetState(reason.IsError() ? SessionState.Failed : SessionState.Disconnected);
        try
        {
            _sessionCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed.
        }

        _frameQueue.Clear();
        CloseTransport();

        try
        {
            SessionEnded?.Invoke(new SessionEndedEventArgs(reason, detail, exception));
        }
        catch
        {
            // A UI callback must never crash the network thread.
        }
    }

    private void CloseTransport()
    {
        try { _tls?.Dispose(); } catch { }
        try { _tcp?.Dispose(); } catch { }
        _tls = null;
        _tcp = null;
    }

    private bool OnRemoteCertificate(
        object sender,
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors sslPolicyErrors)
    {
        if (certificate is null)
        {
            return false;
        }

        string fingerprint = Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData()));
        CertificateFingerprint = fingerprint;

        if (!string.IsNullOrWhiteSpace(_options.ExpectedTlsFingerprint))
        {
            string expected = _options.ExpectedTlsFingerprint
                .Replace(":", string.Empty, StringComparison.Ordinal)
                .Replace(" ", string.Empty, StringComparison.Ordinal)
                .Trim()
                .ToUpperInvariant();
            byte[] presented = System.Text.Encoding.ASCII.GetBytes(fingerprint);
            byte[] expectedBytes = System.Text.Encoding.ASCII.GetBytes(expected);
            if (presented.Length != expectedBytes.Length ||
                !CryptographicOperations.FixedTimeEquals(presented, expectedBytes))
            {
                return false;
            }
        }

        // The monitor uses a self-signed, per-launch certificate. Trust-on-first-use
        // is acceptable here because the user enters a short-lived code and must
        // approve on the monitor; the fingerprint is shown for manual verification.
        // Discovery responses are not authenticated either, so this check mainly
        // protects against a changed/stale monitor identity, not an active MITM.
        return true;
    }

    private void SetState(SessionState state)
    {
        lock (_stateGate)
        {
            _state = state;
        }

        try
        {
            StateChanged?.Invoke();
        }
        catch
        {
            // UI callbacks must not break the network state machine.
        }
    }

    private static string Truncate(string value, int max) =>
        string.IsNullOrWhiteSpace(value) ? "unknown" : value.Length <= max ? value : value[..max];
}
