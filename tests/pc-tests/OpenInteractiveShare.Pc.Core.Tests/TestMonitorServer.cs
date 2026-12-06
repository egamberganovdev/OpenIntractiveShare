using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using OpenInteractiveShare.Protocol;

namespace OpenInteractiveShare.Pc.Core.Tests;

/// <summary>
/// In-process TLS monitor used to test the real client networking path without
/// Android or Windows hardware.
/// </summary>
internal sealed class TestMonitorServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly ECDsa _key;
    private readonly X509Certificate2 _certificate;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly Task _serverTask;
    private SslStream? _tls;

    public TestMonitorServer(
        string expectedCode = "123456",
        bool accept = true,
        bool respondToPair = true,
        bool respondToPing = true)
    {
        ExpectedCode = expectedCode;
        Accept = accept;
        RespondToPair = respondToPair;
        RespondToPing = respondToPing;

        _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(
            "CN=Open Interactive Share Test Monitor",
            _key,
            HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        _certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddDays(30));

        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _serverTask = Task.Run(RunAsync);
    }

    public int Port { get; }
    public string ExpectedCode { get; }
    public bool Accept { get; }
    public bool RespondToPair { get; }

    /// <summary>When false the monitor reads frames but never answers a ping.</summary>
    public bool RespondToPing { get; }
    public byte[] CertificateRawData => _certificate.RawData;
    public PairRequestMessage? PairRequest { get; private set; }
    public string? RejectReason { get; set; } = PairRejectReasons.InvalidCode;
    public ConcurrentQueue<JpegFrame> ReceivedFrames { get; } = new();
    public TaskCompletionSource<bool> PairRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource<bool> SessionReady { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource<bool> FirstFrame { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource<bool> ClientDisconnected { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Exception? LastError { get; private set; }

    public async Task SendInputAsync(InputMessage input)
    {
        await SessionReady.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await SendJsonAsync(input);
    }

    public async Task SendJsonAsync<T>(T message)
    {
        SslStream tls = _tls ?? throw new InvalidOperationException("Client is not connected.");
        await _writeGate.WaitAsync();
        try
        {
            await FrameCodec.WriteControlAsync(tls, message, _cts.Token);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task RunAsync()
    {
        try
        {
            using TcpClient client = await _listener.AcceptTcpClientAsync(_cts.Token);
            using var tls = new SslStream(client.GetStream(), false);
            _tls = tls;
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = _certificate,
                EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12 |
                                      System.Security.Authentication.SslProtocols.Tls13
            }, _cts.Token);

            WireFrame? pairFrame = await FrameCodec.ReadAsync(tls, _cts.Token);
            if (pairFrame is null || pairFrame.Type != FrameType.ControlJson)
            {
                throw new InvalidOperationException("Expected pair request.");
            }

            PairRequest = ProtocolJson.Deserialize<PairRequestMessage>(pairFrame.Payload);
            PairRequested.TrySetResult(true);
            if (!RespondToPair)
            {
                await Task.Delay(Timeout.Infinite, _cts.Token);
            }

            bool accepted = Accept && PairRequest.Code == ExpectedCode &&
                            PairRequest.ProtocolVersion == ProtocolConstants.Version;
            if (!accepted)
            {
                await SendJsonAsync(new PairResultMessage
                {
                    Accepted = false,
                    Reason = PairRequest.Code == ExpectedCode ? RejectReason : PairRejectReasons.InvalidCode,
                    ProtocolVersion = ProtocolConstants.Version
                });
                await WaitForCloseAsync(tls);
                return;
            }

            string sessionId = Guid.NewGuid().ToString("N");
            string token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            await SendJsonAsync(new PairResultMessage
            {
                Accepted = true,
                SessionId = sessionId,
                SessionToken = token,
                MonitorName = "Test Monitor",
                ProtocolVersion = ProtocolConstants.Version
            });

            WireFrame? startFrame = await FrameCodec.ReadAsync(tls, _cts.Token);
            if (startFrame is null || startFrame.Type != FrameType.ControlJson)
            {
                throw new InvalidOperationException("Expected session start.");
            }

            SessionStartMessage start = ProtocolJson.Deserialize<SessionStartMessage>(startFrame.Payload);
            if (start.SessionId != sessionId || start.SessionToken != token)
            {
                await SendJsonAsync(new ErrorMessage { Code = "auth", Message = "Invalid session token." });
                return;
            }

            await SendJsonAsync(new SessionReadyMessage { SessionId = sessionId });
            SessionReady.TrySetResult(true);

            while (!_cts.IsCancellationRequested)
            {
                WireFrame? frame = await FrameCodec.ReadAsync(tls, _cts.Token);
                if (frame is null)
                {
                    break;
                }

                if (frame.Type == FrameType.VideoJpeg)
                {
                    ReceivedFrames.Enqueue(VideoFrameCodec.Parse(frame.Payload));
                    FirstFrame.TrySetResult(true);
                    continue;
                }

                if (!ProtocolJson.TryGetMessageType(frame.Payload, out string? type))
                {
                    continue;
                }

                switch (type)
                {
                    case MessageTypes.Ping:
                    {
                        PingMessage ping = ProtocolJson.Deserialize<PingMessage>(frame.Payload);
                        if (RespondToPing)
                        {
                            await SendJsonAsync(new PongMessage { Timestamp = ping.Timestamp });
                        }

                        break;
                    }

                    case MessageTypes.Disconnect:
                        ClientDisconnected.TrySetResult(true);
                        return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected during dispose.
        }
        catch (Exception ex)
        {
            LastError = ex;
        }
        finally
        {
            ClientDisconnected.TrySetResult(true);
        }
    }

    private static async Task WaitForCloseAsync(SslStream tls)
    {
        byte[] buffer = new byte[1];
        try
        {
            // Read one byte only; this is a fence after a rejection, where the
            // client is expected to close without sending any further frames.
            await tls.ReadExactlyAsync(buffer);
        }
        catch (EndOfStreamException)
        {
            // Client closed cleanly.
        }
        catch (IOException)
        {
            // Client closed or the transport was reset.
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener.Stop();
        try { _tls?.Dispose(); } catch { }
        try { await _serverTask.WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
        _certificate.Dispose();
        _key.Dispose();
        _writeGate.Dispose();
        _cts.Dispose();
    }
}
