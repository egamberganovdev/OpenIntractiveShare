using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using OpenInteractiveShare.Protocol;
using Xunit;

namespace OpenInteractiveShare.Pc.Core.Tests;

public sealed class RemoteInputControllerTests
{
    [Fact]
    public void Click_MapsCoordinates_AndClicksLeft()
    {
        var sink = new RecordingMouseSink();
        var controller = new RemoteInputController(sink, new DisplayRect(100, 50, 1000, 500));

        controller.Handle(Event(InputActions.Click, 0.5, 0.5));

        Assert.Equal(new[] { "move:600,300", "down:Left", "up:Left" }, sink.Calls);
    }

    [Fact]
    public void Drag_ProducesMoveAndRelease()
    {
        var sink = new RecordingMouseSink();
        var controller = new RemoteInputController(sink, new DisplayRect(0, 0, 1920, 1080));

        controller.Handle(Event(InputActions.Down, 0.1, 0.1));
        controller.Handle(Event(InputActions.Move, 0.5, 0.5));
        controller.Handle(Event(InputActions.Up, 0.5, 0.5));

        Assert.Equal(new[] { "move:192,108", "down:Left", "move:960,540", "move:960,540", "up:Left" }, sink.Calls);
        Assert.Empty(controller.HeldButtons);
    }

    [Fact]
    public void DuplicateDown_IsIgnored()
    {
        var sink = new RecordingMouseSink();
        var controller = new RemoteInputController(sink, new DisplayRect(0, 0, 100, 100));
        controller.Handle(Event(InputActions.Down, 0.5, 0.5));
        controller.Handle(Event(InputActions.Down, 0.5, 0.5));
        Assert.Single(sink.Calls, c => c.StartsWith("down", StringComparison.Ordinal));
    }

    [Fact]
    public void RightClick_AndScroll_Work()
    {
        var sink = new RecordingMouseSink();
        var controller = new RemoteInputController(sink, new DisplayRect(0, 0, 1000, 1000));

        controller.Handle(Event(InputActions.RightClick, 0.2, 0.2));
        InputMessage scroll = Event(InputActions.Scroll, 0.2, 0.2);
        scroll.DeltaX = 120;
        scroll.DeltaY = -240;
        controller.Handle(scroll);

        Assert.Contains("down:Right", sink.Calls);
        Assert.Contains("up:Right", sink.Calls);
        Assert.Contains("wheel:120,-240", sink.Calls);
    }

    [Fact]
    public void ReleaseAll_ReleasesHeldButton_AfterDisconnect()
    {
        var sink = new RecordingMouseSink();
        var controller = new RemoteInputController(sink, new DisplayRect(0, 0, 100, 100));
        controller.Handle(Event(InputActions.Down, 0.2, 0.2));

        controller.ReleaseAll();

        Assert.Contains("down:Left", sink.Calls);
        Assert.Contains("up:Left", sink.Calls);
        Assert.Empty(controller.HeldButtons);
    }

    [Fact]
    public void Cancel_ReleasesWithoutClick()
    {
        var sink = new RecordingMouseSink();
        var controller = new RemoteInputController(sink, new DisplayRect(0, 0, 100, 100));
        controller.Handle(Event(InputActions.Down, 0.2, 0.2));
        controller.Handle(Event(InputActions.Cancel, 0.2, 0.2));

        Assert.Equal(1, sink.Calls.Count(c => c == "up:Left"));
        Assert.Empty(controller.HeldButtons);
    }

    private static InputMessage Event(string action, double x, double y) => new()
    {
        SessionId = "s",
        Seq = 1,
        Action = action,
        X = x,
        Y = y
    };
}

internal sealed class RecordingMouseSink : IMouseSink
{
    public List<string> Calls { get; } = new();

    public void MoveTo(int screenX, int screenY) => Calls.Add($"move:{screenX},{screenY}");
    public void ButtonDown(MouseButton button) => Calls.Add($"down:{button}");
    public void ButtonUp(MouseButton button) => Calls.Add($"up:{button}");
    public void Wheel(int deltaX, int deltaY) => Calls.Add($"wheel:{deltaX},{deltaY}");
}

public sealed class DiscoveryClientTests
{
    [Fact]
    public async Task BroadcastDiscovery_FindsLocalResponder()
    {
        using var responder = new LocalDiscoveryResponder(
            "Test Monitor A",
            "TestModel",
            "AABBCCDDEEFF00112233445566778899AABBCCDDEEFF00112233445566778899");
        var client = new DiscoveryClient();

        IReadOnlyList<DiscoveredMonitor> found = await client.DiscoverAsync(TimeSpan.FromSeconds(3));

        DiscoveredMonitor monitor = Assert.Single(found, m => m.Name == "Test Monitor A");
        Assert.Equal(ProtocolConstants.TlsPort, monitor.Port);
        Assert.Equal("TestModel", monitor.Model);
        Assert.Equal(ProtocolConstants.Version, monitor.ProtocolVersion);
        Assert.Equal(
            "AABBCCDDEEFF00112233445566778899AABBCCDDEEFF00112233445566778899",
            monitor.TlsFingerprint);
        Assert.Equal("Tayyor", monitor.Status);
    }
}

internal sealed class LocalDiscoveryResponder : IDisposable
{
    private readonly UdpClient _udp;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;
    private readonly string _name;
    private readonly string _model;
    private readonly string _fingerprint;

    public LocalDiscoveryResponder(string name, string model, string fingerprint)
    {
        _name = name;
        _model = model;
        _fingerprint = fingerprint;
        _udp = new UdpClient();
        _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _udp.Client.Bind(new IPEndPoint(IPAddress.Any, ProtocolConstants.DiscoveryPort));
        _loop = Task.Run(RunAsync);
    }

    private async Task RunAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                UdpReceiveResult packet = await _udp.ReceiveAsync(_cts.Token);
                try
                {
                    DiscoveryRequestMessage request =
                        ProtocolJson.Deserialize<DiscoveryRequestMessage>(packet.Buffer);
                    if (request.Type != MessageTypes.DiscoveryRequest ||
                        request.Version != ProtocolConstants.Version)
                    {
                        continue;
                    }

                    byte[] reply = ProtocolJson.SerializeToUtf8Bytes(new DiscoveryResponseMessage
                    {
                        Version = ProtocolConstants.Version,
                        Name = _name,
                        Model = _model,
                        Port = ProtocolConstants.TlsPort,
                        Nonce = request.Nonce,
                        TlsFingerprint = _fingerprint
                    });
                    await _udp.SendAsync(reply, packet.RemoteEndPoint, _cts.Token);
                }
                catch (ProtocolException)
                {
                    // Ignore malformed probes.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (ObjectDisposedException)
        {
            // Normal shutdown.
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _udp.Dispose();
        try { _loop.Wait(TimeSpan.FromSeconds(2)); } catch { }
        _cts.Dispose();
    }
}

public sealed class LatestFrameQueueTests
{
    [Fact]
    public async Task DropsOldestFrame_WhenFull()
    {
        var queue = new LatestFrameQueue(2);
        queue.Enqueue(Frame(1));
        queue.Enqueue(Frame(2));
        bool noDrop = queue.Enqueue(Frame(3));

        Assert.False(noDrop);
        Assert.Equal(2, queue.Count);
        Assert.Equal(1, queue.DroppedCount);
        JpegFrame first = await queue.DequeueAsync(CancellationToken.None);
        JpegFrame second = await queue.DequeueAsync(CancellationToken.None);
        Assert.Equal(2, first.FrameId);
        Assert.Equal(3, second.FrameId);
    }

    [Fact]
    public async Task ClearThenDequeue_DoesNotThrow_AndWaitsForTheNextFrame()
    {
        // Regression: Clear() used to leave a semaphore permit behind, so the
        // next DequeueAsync returned from the wait and then dequeued an empty
        // Queue<T>, throwing InvalidOperationException("Queue empty") inside the
        // video writer loop and ending the session.
        var queue = new LatestFrameQueue(2);
        queue.Enqueue(Frame(1));
        queue.Clear();

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => queue.DequeueAsync(cts.Token).AsTask());

        queue.Enqueue(Frame(2));
        JpegFrame frame = await queue.DequeueAsync(CancellationToken.None);
        Assert.Equal(2, frame.FrameId);
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public async Task Dequeue_WaitsForFrame()
    {
        var queue = new LatestFrameQueue(2);
        ValueTask<JpegFrame> wait = queue.DequeueAsync(CancellationToken.None);
        Assert.False(wait.IsCompleted);
        queue.Enqueue(Frame(9));
        JpegFrame frame = await wait;
        Assert.Equal(9, frame.FrameId);
    }

    private static JpegFrame Frame(int id) =>
        new(id, 1, 640, 360, 60, new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 });
}

public sealed class AdaptiveQualityTests
{
    [Fact]
    public void SlowFrames_ReduceQuality_FastFrames_Recover()
    {
        var controller = new AdaptiveQualityController(initialQuality: 60, minQuality: 40, maxQuality: 80);
        Assert.Equal(55, controller.Report(150, dropped: false));
        Assert.Equal(55, controller.Report(20, dropped: false));
        for (int i = 0; i < 60; i++)
        {
            controller.Report(10, dropped: false);
        }

        Assert.True(controller.CurrentQuality > 55);
    }

    [Fact]
    public void DroppedFrame_ReducesQuality_AndClamps()
    {
        var controller = new AdaptiveQualityController(initialQuality: 40, minQuality: 40, maxQuality: 80);
        Assert.Equal(40, controller.Report(10, dropped: true));
    }

    [Fact]
    public void ClampsInitialQuality()
    {
        var controller = new AdaptiveQualityController(initialQuality: 200, minQuality: 40, maxQuality: 80);
        Assert.Equal(80, controller.CurrentQuality);
    }
}

public sealed class SecureSessionIntegrationTests
{
    [Fact]
    public async Task AcceptedPairing_PassesVideo_AndInput()
    {
        await using var server = new TestMonitorServer("654321", accept: true);
        await using var session = NewClient(server.Port, "654321");
        var sink = new RecordingMouseSink();
        var controller = new RemoteInputController(sink, new DisplayRect(0, 0, 1000, 500));
        var ended = new TaskCompletionSource<SessionEndedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        var inputReceived = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.SessionEnded += e => { controller.ReleaseAll(); ended.TrySetResult(e); };
        session.InputReceived += m => { controller.Handle(m); inputReceived.TrySetResult(true); };

        PairResultMessage pair = await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(pair.Accepted);
        Assert.Equal("Test Monitor", session.MonitorName);
        Assert.False(string.IsNullOrWhiteSpace(session.CertificateFingerprint));
        Assert.Equal(
            Convert.ToHexString(SHA256.HashData(server.CertificateRawData)),
            session.CertificateFingerprint);
        Assert.False(string.IsNullOrWhiteSpace(session.TlsProtocol));

        await session.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(SessionState.Streaming, session.State);

        Assert.True(session.TryQueueFrame(Frame(1, 0x11)));
        Assert.True(session.TryQueueFrame(Frame(2, 0x22)));
        await server.FirstFrame.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(server.ReceivedFrames.Count >= 1);
        JpegFrame received = server.ReceivedFrames.First();
        Assert.Equal(640, received.Width);
        Assert.Equal(360, received.Height);

        InputMessage input = new()
        {
            SessionId = session.SessionId,
            Seq = 1,
            Action = InputActions.Click,
            X = 0.5,
            Y = 0.5
        };
        await server.SendInputAsync(input);
        await inputReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new[] { "move:500,250", "down:Left", "up:Left" }, sink.Calls);

        await session.DisconnectAsync();
        SessionEndedEventArgs end = await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(end.IsError);
        Assert.Empty(controller.HeldButtons);
    }

    [Fact]
    public async Task RejectedCode_ReturnsReason_AndNoSession()
    {
        await using var server = new TestMonitorServer("111111", accept: true);
        await using var session = NewClient(server.Port, "222222");

        PairResultMessage result = await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(result.Accepted);
        Assert.Equal(PairRejectReasons.InvalidCode, result.Reason);
        Assert.Equal(SessionState.Disconnected, session.State);
    }

    [Fact]
    public async Task MissingApproval_TimesOut()
    {
        await using var server = new TestMonitorServer("333333", respondToPair: false);
        await using var session = NewClient(server.Port, "333333", pairResultTimeout: TimeSpan.FromMilliseconds(400));

        await Assert.ThrowsAsync<TimeoutException>(() =>
            session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(SessionState.Failed, session.State);
    }

    [Fact]
    public async Task DisconnectDuringDrag_ReleasesHeldButton()
    {
        await using var server = new TestMonitorServer("444444", accept: true);
        await using var session = NewClient(server.Port, "444444");
        var sink = new RecordingMouseSink();
        var controller = new RemoteInputController(sink, new DisplayRect(0, 0, 1000, 500));
        var ended = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var downReceived = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.InputReceived += m =>
        {
            controller.Handle(m);
            if (m.Action == InputActions.Down)
            {
                downReceived.TrySetResult(true);
            }
        };
        session.SessionEnded += _ => { controller.ReleaseAll(); ended.TrySetResult(true); };

        await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await session.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await server.SendInputAsync(new InputMessage
        {
            SessionId = session.SessionId, Seq = 1, Action = InputActions.Down, X = 0.5, Y = 0.5
        });
        await downReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(controller.HeldButtons);

        await session.DisconnectAsync();
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(controller.HeldButtons);
        Assert.Contains("up:Left", sink.Calls);
    }

    [Fact]
    public async Task FailingInputApplication_DoesNotEndSession_AndLaterInputStillWorks()
    {
        await using var server = new TestMonitorServer("141414", accept: true);
        await using var session = NewClient(server.Port, "141414");
        var sink = new RecordingMouseSink();
        var controller = new RemoteInputController(sink, new DisplayRect(0, 0, 1000, 500));
        var applyFailed = new TaskCompletionSource<InputMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var delivered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;

        // First input behaves like Windows refusing SendInput; every later input
        // is applied normally, exactly as the production PC pipeline does.
        session.InputReceived += message =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                throw new System.ComponentModel.Win32Exception(5, "SendInput was denied (simulated).");
            }

            controller.Handle(message);
            delivered.TrySetResult(true);
        };
        session.InputApplyFailed += (message, exception) =>
        {
            controller.ReleaseAll();
            applyFailed.TrySetResult(message);
        };

        await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await session.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));

        await server.SendInputAsync(new InputMessage
        {
            SessionId = session.SessionId, Seq = 1, Action = InputActions.Click, X = 0.5, Y = 0.5
        });
        InputMessage failed = await applyFailed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(InputActions.Click, failed.Action);
        Assert.Equal(SessionState.Streaming, session.State);
        Assert.Equal(1, session.InputApplyFailures);
        Assert.Empty(controller.HeldButtons);

        await server.SendInputAsync(new InputMessage
        {
            SessionId = session.SessionId, Seq = 2, Action = InputActions.Click, X = 0.25, Y = 0.25
        });
        await delivered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(SessionState.Streaming, session.State);
        Assert.Equal(1, session.InputApplyFailures);
        Assert.Contains("move:250,125", sink.Calls);
        Assert.Contains("down:Left", sink.Calls);

        // The user can still end the session intentionally.
        await session.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(session.State is SessionState.Disconnected or SessionState.Failed);
    }

    [Fact]
    public async Task AnsweredPings_KeepTheSessionAliveOnAQuietLink()
    {
        await using var server = new TestMonitorServer("171717", accept: true);
        await using var session = NewClient(
            server.Port,
            "171717",
            heartbeatInterval: TimeSpan.FromMilliseconds(150),
            heartbeatTimeout: TimeSpan.FromMilliseconds(400));
        var ended = new TaskCompletionSource<SessionEndedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.SessionEnded += e => ended.TrySetResult(e);

        await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await session.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));

        // No video, no input: only heartbeats keep the link proven.
        await Task.Delay(1500);

        Assert.Equal(SessionState.Streaming, session.State);
        Assert.False(ended.Task.IsCompleted);
        Assert.True(session.LastRoundTripMs >= 0, "heartbeat RTT should be measured");
        await session.DisconnectAsync();
    }

    [Fact]
    public async Task OneWayStall_DoesNotEndTheSessionWhileVideoStillFlows()
    {
        // The monitor answers the pairing but never a ping, while the PC keeps
        // sending video. Previously the first quiet read timeout ended the
        // session; now only a genuine two-way stall (or twice the timeout with no
        // inbound data at all) does.
        await using var server = new TestMonitorServer("181818", accept: true, respondToPing: false);
        await using var session = NewClient(
            server.Port,
            "181818",
            heartbeatInterval: TimeSpan.FromMilliseconds(150),
            heartbeatTimeout: TimeSpan.FromMilliseconds(600));
        var ended = new TaskCompletionSource<SessionEndedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.SessionEnded += e => ended.TrySetResult(e);

        await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await session.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));

        using var pumpCts = new CancellationTokenSource();
        Task pump = Task.Run(async () =>
        {
            int id = 0;
            while (!pumpCts.IsCancellationRequested)
            {
                session.TryQueueFrame(Frame(++id, (byte)id));
                await Task.Delay(50);
            }
        });

        // Past one heartbeat timeout (600 ms) the session must still be alive.
        await Task.Delay(900);
        Assert.Equal(SessionState.Streaming, session.State);

        // Without any inbound data it cannot survive twice the timeout.
        SessionEndedEventArgs end = await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(SessionEndReason.PeerTimeout, end.Reason);
        Assert.True(end.IsError);

        await pumpCts.CancelAsync();
        try
        {
            await pump;
        }
        catch (OperationCanceledException)
        {
            // Normal stop.
        }
    }

    [Fact]
    public async Task ConnectFailure_ReportsTheConnectStage_AndRetriesOnce()
    {
        // Port 1 on loopback is never listening: both attempts must fail, and the
        // diagnostic log must show exactly one retry.
        var messages = new List<string>();
        await using var session = new SecureSessionClient(new SessionOptions
        {
            Host = "127.0.0.1",
            Port = 1,
            PairingCode = "123456",
            PcName = "Test PC",
            PcId = Guid.NewGuid().ToString("N"),
            ConnectTimeout = TimeSpan.FromSeconds(2),
            ConnectRetryTimeout = TimeSpan.FromSeconds(2)
        });
        session.Diagnostics += message =>
        {
            lock (messages)
            {
                messages.Add(message);
            }
        };

        await Assert.ThrowsAnyAsync<Exception>(() => session.PairAsync().WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Equal("connect", session.LastStage);
        lock (messages)
        {
            Assert.Single(messages, m => m.Contains("qayta urinilmoqda", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task InvalidFrame_IsRejectedAtEnqueue_WithoutEndingTheSession()
    {
        await using var server = new TestMonitorServer("191919", accept: true);
        await using var session = NewClient(server.Port, "191919");
        var ended = new TaskCompletionSource<SessionEndedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.SessionEnded += e => ended.TrySetResult(e);

        await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await session.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));

        // A broken capture (zero width) must be dropped locally instead of
        // throwing inside the TLS writer.
        Assert.False(session.TryQueueFrame(new JpegFrame(1, 1, 0, 0, 60, [0xFF, 0xD8, 0xFF, 0xD9])));
        Assert.Equal(1, session.InvalidFrames);

        Assert.True(session.TryQueueFrame(Frame(2, 0x44)));
        await server.FirstFrame.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(SessionState.Streaming, session.State);
        Assert.False(ended.Task.IsCompleted);
        await session.DisconnectAsync();
    }

    [Fact]
    public async Task RejectedInputs_AreCountedButDoNotEndTheSession()
    {
        await using var server = new TestMonitorServer("151515", accept: true);
        await using var session = NewClient(server.Port, "151515");
        var sink = new RecordingMouseSink();
        var controller = new RemoteInputController(sink, new DisplayRect(0, 0, 1000, 500));
        session.InputReceived += controller.Handle;

        await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await session.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));

        var replayed = new InputMessage
        {
            SessionId = session.SessionId, Seq = 7, Action = InputActions.Click, X = 0.5, Y = 0.5
        };
        // The first delivery is accepted (seq 7 > 0); every repeat is rejected.
        for (int i = 0; i < 25; i++)
        {
            await server.SendInputAsync(replayed);
        }

        await WaitForAsync(() => session.RejectedInputs >= 24, "rejected inputs counted");
        Assert.Equal(SessionState.Streaming, session.State);
        Assert.Equal(0, session.ProtocolErrors);
        Assert.Single(sink.Calls, call => call == "down:Left");
    }

    [Fact]
    public async Task MalformedControlFrames_StillEndTheSessionAfterThreshold()
    {
        await using var server = new TestMonitorServer("161616", accept: true);
        await using var session = NewClient(server.Port, "161616");
        var ended = new TaskCompletionSource<SessionEndedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.SessionEnded += e => ended.TrySetResult(e);
        session.InputReceived += _ => { };

        await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await session.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));

        for (int i = 0; i < 20; i++)
        {
            await server.SendJsonAsync(new UnknownControlMessage());
        }

        SessionEndedEventArgs end = await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(end.IsError);
        Assert.True(session.ProtocolErrors >= 20);
    }

    private sealed class UnknownControlMessage
    {
        [System.Text.Json.Serialization.JsonPropertyName("type")]
        public string Type { get; set; } = "harness.unknown";
    }

    private static async Task WaitForAsync(Func<bool> predicate, string description)
    {
        var watch = Stopwatch.StartNew();
        while (!predicate())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(5))
            {
                throw new TimeoutException($"Timed out waiting for: {description}");
            }

            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Reconnection_StartsANewApprovedSession()
    {
        await using var server1 = new TestMonitorServer("121212", accept: true);
        await using (var session1 = NewClient(server1.Port, "121212"))
        {
            Assert.True((await session1.PairAsync().WaitAsync(TimeSpan.FromSeconds(5))).Accepted);
            await session1.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await session1.DisconnectAsync();
        }

        await using var server2 = new TestMonitorServer("343434", accept: true);
        await using var session2 = NewClient(server2.Port, "343434");
        Assert.True((await session2.PairAsync().WaitAsync(TimeSpan.FromSeconds(5))).Accepted);
        await session2.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(SessionState.Streaming, session2.State);
        await session2.DisconnectAsync();
    }

    [Fact]
    public async Task DuplicateInputSequence_IsRejected_AndDoesNotClickTwice()
    {
        await using var server = new TestMonitorServer("565656", accept: true);
        await using var session = NewClient(server.Port, "565656");
        var sink = new RecordingMouseSink();
        var controller = new RemoteInputController(sink, new DisplayRect(0, 0, 1000, 500));
        var count = 0;
        var second = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.InputReceived += m =>
        {
            controller.Handle(m);
            if (Interlocked.Increment(ref count) == 2)
            {
                second.TrySetResult(true);
            }
        };

        await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await session.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));

        var click = new InputMessage
        {
            SessionId = session.SessionId, Seq = 10, Action = InputActions.Click, X = 0.5, Y = 0.5
        };
        await server.SendInputAsync(click);
        await server.SendInputAsync(click); // Replay: must be rejected.
        await Task.Delay(200);

        Assert.Equal(1, count);
        Assert.Single(sink.Calls, c => c == "down:Left");
        Assert.Single(sink.Calls, c => c == "up:Left");
        Assert.True(session.RejectedInputs >= 1);
        // A replayed input is dropped without tearing down the screen stream.
        Assert.Equal(SessionState.Streaming, session.State);
    }

    [Fact]
    public async Task QueuesAreBounded_AndDroppedFramesAreCounted()
    {
        await using var server = new TestMonitorServer("787878", accept: true);
        await using var session = NewClient(server.Port, "787878");
        await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await session.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));

        for (int i = 1; i <= 10; i++)
        {
            session.TryQueueFrame(Frame(i, (byte)i));
        }

        await server.FirstFrame.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(session.DroppedFrames > 0);
        Assert.True(session.QueuedFrames <= 2);
        await session.DisconnectAsync();
    }

    [Fact]
    public async Task MatchingDiscoveryFingerprint_IsAccepted()
    {
        await using var server = new TestMonitorServer("919191", accept: true);
        string fingerprint = Convert.ToHexString(SHA256.HashData(server.CertificateRawData));
        await using var session = NewClient(server.Port, "919191", expectedFingerprint: fingerprint);

        PairResultMessage pair = await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(pair.Accepted);
        Assert.Equal(fingerprint, session.CertificateFingerprint);
    }

    [Fact]
    public async Task WrongDiscoveryFingerprint_IsRejectedBeforePairing()
    {
        await using var server = new TestMonitorServer("929292", accept: true);
        await using var session = NewClient(server.Port, "929292", expectedFingerprint: new string('A', 64));

        await Assert.ThrowsAnyAsync<Exception>(() =>
            session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5)));

        Assert.NotNull(session.CertificateFingerprint);
        Assert.NotEqual(new string('A', 64), session.CertificateFingerprint);
        Assert.False(server.PairRequested.Task.IsCompleted);
    }

    private static SecureSessionClient NewClient(
        int port,
        string code,
        TimeSpan? pairResultTimeout = null,
        string? expectedFingerprint = null,
        TimeSpan? heartbeatInterval = null,
        TimeSpan? heartbeatTimeout = null) => new(new SessionOptions
    {
        Host = "127.0.0.1",
        Port = port,
        PairingCode = code,
        ExpectedTlsFingerprint = expectedFingerprint,
        PcName = "Test PC",
        PcId = Guid.NewGuid().ToString("N"),
        Width = 640,
        Height = 360,
        FpsCap = 30,
        ConnectTimeout = TimeSpan.FromSeconds(3),
        PairResultTimeout = pairResultTimeout ?? TimeSpan.FromSeconds(5),
        HeartbeatInterval = heartbeatInterval ?? TimeSpan.FromSeconds(ProtocolConstants.HeartbeatIntervalSeconds),
        HeartbeatTimeout = heartbeatTimeout ?? TimeSpan.FromSeconds(ProtocolConstants.HeartbeatTimeoutSeconds)
    });

    private static JpegFrame Frame(int id, byte marker) => new(
        id,
        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        640,
        360,
        60,
        new byte[] { 0xFF, 0xD8, marker, marker, 0xFF, 0xD9 });
}
