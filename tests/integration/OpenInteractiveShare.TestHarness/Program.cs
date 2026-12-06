using System.Diagnostics;
using System.Security.Cryptography;
using OpenInteractiveShare.Pc.Core;
using OpenInteractiveShare.Pc.Core.Tests;
using OpenInteractiveShare.Protocol;

namespace OpenInteractiveShare.TestHarness;

/// <summary>
/// Loopback end-to-end harness. It exercises the real PC TLS client against an
/// in-process monitor over TCP 127.0.0.1, with synthetic JPEG frames. It does
/// NOT exercise Windows GDI capture, SendInput, Android, or real LAN discovery.
/// </summary>
internal static class Program
{
    private static int _failures;

    private static async Task<int> Main()
    {
        Console.WriteLine("Open Interactive Share — loopback integration harness");
        Console.WriteLine($"Runtime: {Environment.Version}, OS: {Environment.OSVersion}");
        Console.WriteLine("Scope: TLS pairing, session start, synthetic video, touch input, heartbeat, disconnect, reconnection.");
        Console.WriteLine("Not covered: Windows screen capture/SendInput, Android UI, physical LAN discovery, physical monitor touch.");
        Console.WriteLine();

        await RunScenarioAsync("Qabul qilingan pairing + video + sensorli kirish", AcceptedPairingScenarioAsync);
        await RunScenarioAsync("Noto'g'ri kod rad etiladi", RejectedCodeScenarioAsync);
        await RunScenarioAsync("TLS barmoq izi mos emasligi rad etiladi", FingerprintMismatchScenarioAsync);
        await RunScenarioAsync("Uzilishda bosilgan tugma bo'shatiladi", DisconnectReleaseScenarioAsync);
        await RunScenarioAsync("Sensor amali qo'llanmasa ham sessiya davom etadi", SensorFailureScenarioAsync);
        await RunScenarioAsync("Qayta ulanish yangi sessiya ochadi", ReconnectionScenarioAsync);

        Console.WriteLine();
        if (_failures == 0)
        {
            Console.WriteLine("NATIJA: PASSED — barcha loopback stsenariylari muvaffaqiyatli.");
            return 0;
        }

        Console.WriteLine($"NATIJA: FAILED — {_failures} ta tekshiruv muvaffaqiyatsiz.");
        return 1;
    }

    private static async Task RunScenarioAsync(string name, Func<Task> scenario)
    {
        Console.WriteLine($"== {name} ==");
        try
        {
            await scenario();
            Console.WriteLine("   PASSED");
        }
        catch (Exception ex)
        {
            _failures++;
            Console.WriteLine($"   FAILED: {ex.GetType().Name}: {ex.Message}");
        }
        Console.WriteLine();
    }

    private static async Task AcceptedPairingScenarioAsync()
    {
        await using var server = new TestMonitorServer("135790", accept: true);
        string expectedFingerprint = Convert.ToHexString(SHA256.HashData(server.CertificateRawData));
        await using var session = NewClient(server.Port, "135790", expectedFingerprint);

        var sink = new RecordingMouseSink();
        var controller = new RemoteInputController(sink, new DisplayRect(0, 0, 1920, 1080));
        var ended = new TaskCompletionSource<SessionEndedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        int received = 0;
        session.InputReceived += message =>
        {
            controller.Handle(message);
            Interlocked.Increment(ref received);
        };
        session.SessionEnded += args =>
        {
            controller.ReleaseAll();
            ended.TrySetResult(args);
        };

        PairResultMessage pair = await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Check(pair.Accepted, "pairing accepted");
        Check(pair.MonitorName == "Test Monitor", "monitor name received");
        Check(session.TlsProtocol is not null, "TLS protocol negotiated");
        Check(!string.IsNullOrWhiteSpace(session.CipherSuite), "TLS cipher negotiated");
        Check(session.CertificateFingerprint == expectedFingerprint, "certificate fingerprint matches discovery value");

        await session.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Check(session.State == SessionState.Streaming, "session streaming after approval");

        Check(session.TryQueueFrame(Frame(1, 0x11)), "first synthetic frame queued");
        Check(session.TryQueueFrame(Frame(2, 0x22)), "second synthetic frame queued");
        await server.FirstFrame.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(server.ReceivedFrames.Count >= 1, "monitor received a video frame");
        JpegFrame receivedFrame = server.ReceivedFrames.First();
        Check(receivedFrame.Width == 1920 && receivedFrame.Height == 1080, "video header dimensions preserved");

        long sequence = 1;
        await server.SendInputAsync(Input(session.SessionId, sequence++, InputActions.Click, 0.5, 0.5));
        await WaitForAsync(() => Volatile.Read(ref received) >= 1, "click received");
        Check(sink.Calls.SequenceEqual(new[] { "move:960,540", "down:Left", "up:Left" }), "tap maps to left click at center");

        await server.SendInputAsync(Input(session.SessionId, sequence++, InputActions.Down, 0.1, 0.2));
        await server.SendInputAsync(Input(session.SessionId, sequence++, InputActions.Move, 0.8, 0.9));
        await server.SendInputAsync(Input(session.SessionId, sequence++, InputActions.Up, 0.8, 0.9));
        await WaitForAsync(() => Volatile.Read(ref received) >= 4, "drag received");
        Check(sink.Calls.Contains("move:192,216"), "drag down maps to display coordinates");
        Check(sink.Calls.Contains("move:1535,971"), "drag move maps to display coordinates");
        Check(sink.Calls.Last() == "up:Left", "drag ends with button release");

        InputMessage scroll = Input(session.SessionId, sequence++, InputActions.Scroll, 0.5, 0.5);
        scroll.DeltaX = 0;
        scroll.DeltaY = -240;
        await server.SendInputAsync(scroll);
        await WaitForAsync(() => Volatile.Read(ref received) >= 5, "scroll received");
        Check(sink.Calls.Contains("wheel:0,-240"), "two-finger scroll maps to mouse wheel");

        await server.SendInputAsync(Input(session.SessionId, sequence++, InputActions.RightClick, 0.25, 0.25));
        await WaitForAsync(() => Volatile.Read(ref received) >= 6, "right click received");
        Check(sink.Calls.Contains("down:Right") && sink.Calls.Contains("up:Right"), "long-press action maps to right click");

        await WaitForAsync(() => session.LastRoundTripMs >= 0, "heartbeat RTT measured", TimeSpan.FromSeconds(8));
        Check(session.LastRoundTripMs >= 0, "heartbeat ping/pong measured RTT");

        await session.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(5));
        SessionEndedEventArgs end = await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!end.IsError, "clean user disconnect is not an error");
        Check(controller.HeldButtons.Count == 0, "no mouse button held after disconnect");
    }

    private static async Task RejectedCodeScenarioAsync()
    {
        await using var server = new TestMonitorServer("111111", accept: true);
        await using var session = NewClient(server.Port, "222222");

        PairResultMessage result = await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Check(!result.Accepted, "wrong code is not accepted");
        Check(result.Reason == PairRejectReasons.InvalidCode, "wrong code reason is invalid_code");
        Check(session.State == SessionState.Disconnected, "client state is disconnected after rejection");
    }

    private static async Task FingerprintMismatchScenarioAsync()
    {
        await using var server = new TestMonitorServer("333333", accept: true);
        await using var session = NewClient(server.Port, "333333", new string('A', 64));

        try
        {
            await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Check(false, "pairing must fail when certificate fingerprint differs");
        }
        catch (Exception)
        {
            Check(true, "pairing fails when certificate fingerprint differs");
        }

        Check(server.PairRequested.Task.IsCompleted == false, "pair request never reaches the monitor");
        Check(session.CertificateFingerprint is not null, "presented fingerprint is available for diagnostics");
    }

    private static async Task DisconnectReleaseScenarioAsync()
    {
        await using var server = new TestMonitorServer("444444", accept: true);
        await using var session = NewClient(server.Port, "444444");
        var sink = new RecordingMouseSink();
        var controller = new RemoteInputController(sink, new DisplayRect(0, 0, 800, 600));
        var released = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.InputReceived += controller.Handle;
        session.SessionEnded += _ =>
        {
            controller.ReleaseAll();
            released.TrySetResult(true);
        };

        await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await session.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await server.SendInputAsync(Input(session.SessionId, 1, InputActions.Down, 0.5, 0.5));
        await WaitForAsync(() => controller.HeldButtons.Count > 0, "held button recorded");

        await session.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await released.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Check(controller.HeldButtons.Count == 0, "held button released on disconnect");
        Check(sink.Calls.Contains("up:Left"), "an explicit left-up event was injected");
    }

    /// <summary>
    /// Regression: a monitor sensor action whose local injection fails (SendInput
    /// denied by Windows) must not end the screen-sharing session. Before the fix
    /// the first failed sensor action closed the session.
    /// </summary>
    private static async Task SensorFailureScenarioAsync()
    {
        await using var server = new TestMonitorServer("777777", accept: true);
        await using var session = NewClient(server.Port, "777777");
        var sink = new RecordingMouseSink();
        var controller = new RemoteInputController(sink, new DisplayRect(0, 0, 1920, 1080));
        var failureReported = new TaskCompletionSource<InputMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var laterInputApplied = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;

        session.InputReceived += message =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                throw new System.ComponentModel.Win32Exception(5, "SendInput was denied (simulated).");
            }

            controller.Handle(message);
            laterInputApplied.TrySetResult(true);
        };
        session.InputApplyFailed += (message, _) =>
        {
            controller.ReleaseAll();
            failureReported.TrySetResult(message);
        };

        PairResultMessage pair = await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Check(pair.Accepted, "pairing accepted before the sensor action");
        await session.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Check(session.TryQueueFrame(Frame(1, 0x33)), "video frame queued before the sensor action");

        await server.SendInputAsync(Input(session.SessionId, 1, InputActions.Click, 0.5, 0.5));
        InputMessage failed = await failureReported.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(failed.Action == InputActions.Click, "failed sensor action was reported");
        Check(session.State == SessionState.Streaming, "session is still streaming after the failure");
        Check(session.InputApplyFailures == 1, "input apply failure is counted");
        Check(controller.HeldButtons.Count == 0, "no mouse button is held after the failure");

        await server.SendInputAsync(Input(session.SessionId, 2, InputActions.Click, 0.25, 0.25));
        await laterInputApplied.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(session.State == SessionState.Streaming, "session survived a repeated sensor action");
        Check(sink.Calls.Contains("up:Left"), "the later sensor action reached the mouse sink");

        await session.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static async Task ReconnectionScenarioAsync()
    {
        await using (var firstServer = new TestMonitorServer("555555", accept: true))
        {
            await using var first = NewClient(firstServer.Port, "555555");
            Check((await first.PairAsync().WaitAsync(TimeSpan.FromSeconds(5))).Accepted, "first session paired");
            await first.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await first.DisconnectAsync();
        }

        await using var secondServer = new TestMonitorServer("666666", accept: true);
        await using var second = NewClient(secondServer.Port, "666666");
        Check((await second.PairAsync().WaitAsync(TimeSpan.FromSeconds(5))).Accepted, "second session paired");
        await second.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Check(second.State == SessionState.Streaming, "second session streaming");
        await second.DisconnectAsync();
    }

    private static SecureSessionClient NewClient(
        int port,
        string code,
        string? expectedFingerprint = null)
    {
        return new SecureSessionClient(new SessionOptions
        {
            Host = "127.0.0.1",
            Port = port,
            PairingCode = code,
            ExpectedTlsFingerprint = expectedFingerprint,
            PcName = "Loopback Harness",
            PcId = Guid.NewGuid().ToString("N"),
            Width = 1920,
            Height = 1080,
            FpsCap = 30,
            ConnectTimeout = TimeSpan.FromSeconds(3),
            PairResultTimeout = TimeSpan.FromSeconds(5)
        });
    }

    private static InputMessage Input(string sessionId, long sequence, string action, double x, double y) => new()
    {
        SessionId = sessionId,
        Seq = sequence,
        Action = action,
        X = x,
        Y = y
    };

    private static JpegFrame Frame(int id, byte marker) => new(
        id,
        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        1920,
        1080,
        70,
        new byte[] { 0xFF, 0xD8, marker, marker, 0xFF, 0xD9 });

    private static async Task WaitForAsync(
        Func<bool> predicate,
        string description,
        TimeSpan? timeout = null)
    {
        TimeSpan limit = timeout ?? TimeSpan.FromSeconds(5);
        Stopwatch watch = Stopwatch.StartNew();
        while (!predicate())
        {
            if (watch.Elapsed > limit)
            {
                throw new TimeoutException($"Timed out waiting for: {description}");
            }

            await Task.Delay(20);
        }
    }

    private static void Check(bool condition, string description)
    {
        if (condition)
        {
            Console.WriteLine($"   PASS  {description}");
            return;
        }

        Console.WriteLine($"   FAIL  {description}");
        throw new InvalidOperationException(description);
    }
}

internal sealed class RecordingMouseSink : IMouseSink
{
    private readonly object _gate = new();
    private readonly List<string> _calls = [];

    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_gate)
            {
                return _calls.ToArray();
            }
        }
    }

    public void MoveTo(int screenX, int screenY) => Add($"move:{screenX},{screenY}");

    public void ButtonDown(MouseButton button) => Add($"down:{button}");

    public void ButtonUp(MouseButton button) => Add($"up:{button}");

    public void Wheel(int deltaX, int deltaY) => Add($"wheel:{deltaX},{deltaY}");

    private void Add(string call)
    {
        lock (_gate)
        {
            _calls.Add(call);
        }
    }
}
