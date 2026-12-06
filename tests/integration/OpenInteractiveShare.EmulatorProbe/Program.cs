using System.Globalization;
using OpenInteractiveShare.Pc.Core;
using OpenInteractiveShare.Protocol;

namespace OpenInteractiveShare.EmulatorProbe;

/// <summary>
/// Android emulator probe: acts as the PC side, sends one synthetic JPEG at a
/// time to the real monitor APK, and prints every touch message it receives.
/// It is a test instrument, not the production PC client.
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        string host = "127.0.0.1";
        int port = ProtocolConstants.TlsPort;
        string code = string.Empty;
        string jpegPath = Path.Combine(AppContext.BaseDirectory, "fixtures", "frame-1280x720.jpg");
        int seconds = 60;
        int fps = 10;
        bool failInput = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--host" when i + 1 < args.Length:
                    host = args[++i];
                    break;
                case "--port" when i + 1 < args.Length:
                    port = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--code" when i + 1 < args.Length:
                    code = args[++i];
                    break;
                case "--jpeg" when i + 1 < args.Length:
                    jpegPath = args[++i];
                    break;
                case "--seconds" when i + 1 < args.Length:
                    seconds = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--fps" when i + 1 < args.Length:
                    fps = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                // Fault injection: every input event is applied through a mouse
                // sink whose SendInput equivalent always fails, exactly like a
                // Windows desktop that denies input injection (UIPI / locked
                // session). Used to verify that a sensor action cannot end the
                // screen-sharing session.
                case "--fail-input":
                    failInput = true;
                    break;
            }
        }

        if (!ProtocolValidator.IsSixDigitCode(code))
        {
            Console.Error.WriteLine("Usage: --code 123456 [--host 127.0.0.1] [--port 47821] [--jpeg path] [--seconds 60]");
            return 64;
        }

        byte[] jpeg = await File.ReadAllBytesAsync(jpegPath);
        (int width, int height) = ReadJpegSize(jpeg);
        Console.WriteLine($"PROBE jpeg={jpegPath} {width}x{height} bytes={jpeg.Length}");
        Console.WriteLine($"PROBE target={host}:{port}");

        var options = new SessionOptions
        {
            Host = host,
            Port = port,
            PairingCode = code,
            PcName = "Emulator Probe",
            PcId = Guid.NewGuid().ToString("N"),
            Width = width,
            Height = height,
            FpsCap = Math.Clamp(fps, 1, 60),
            ConnectTimeout = TimeSpan.FromSeconds(8),
            PairResultTimeout = TimeSpan.FromSeconds(120)
        };

        await using var session = new SecureSessionClient(options);
        var click = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dragUp = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rightClick = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ended = new TaskCompletionSource<SessionEndedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        int inputs = 0;
        int applyFailures = 0;

        // Mirrors the production PC pipeline: validated input is applied through
        // the real RemoteInputController. With --fail-input the sink behaves
        // like SendInput being denied by Windows.
        IMouseSink sink = failInput ? new FailingMouseSink() : new NullProbeSink();
        var controller = new RemoteInputController(sink, new DisplayRect(0, 0, width, height));
        if (failInput)
        {
            Console.WriteLine("PROBE input-fault-injection=on (SendInput denied)");
        }

        session.InputReceived += message =>
        {
            Interlocked.Increment(ref inputs);
            Console.WriteLine(
                $"INPUT type={message.Action} x={message.X:F4} y={message.Y:F4} " +
                $"dx={message.DeltaX} dy={message.DeltaY} seq={message.Seq}");
            switch (message.Action)
            {
                case InputActions.Click:
                    click.TrySetResult(true);
                    break;
                case InputActions.Up:
                    dragUp.TrySetResult(true);
                    break;
                case InputActions.RightClick:
                    rightClick.TrySetResult(true);
                    break;
            }

            try
            {
                controller.Handle(message);
            }
            catch (Exception ex)
            {
                // Before the fix this re-throw ended the whole session, because
                // the session client treated an input-application failure as a
                // fatal session error; the production PC UI did the same.
                Interlocked.Increment(ref applyFailures);
                Console.WriteLine($"INPUT_APPLY_FAILED {ex.GetType().Name}: {ex.Message}");
                throw;
            }
        };

        session.SessionEnded += e =>
        {
            Console.WriteLine(
                $"SESSION_ENDED error={e.IsError} reason={e.DiagnosticCode} detail={e.Detail ?? "-"}");
            ended.TrySetResult(e);
        };
        session.InputApplyFailed += (message, exception) =>
            Console.WriteLine($"INPUT_APPLY_REPORTED type={message.Action} error={exception.GetType().Name} " +
                              "-> session kept alive");

        try
        {
            Console.WriteLine("PAIRING_STARTED");
            PairResultMessage pair = await session.PairAsync().WaitAsync(TimeSpan.FromSeconds(125));
            Console.WriteLine($"PAIR_RESULT accepted={pair.Accepted} reason={pair.Reason ?? "-"} monitor={pair.MonitorName ?? "-"}");
            if (!pair.Accepted)
            {
                return 3;
            }

            await session.StartSessionAsync().WaitAsync(TimeSpan.FromSeconds(20));
            Console.WriteLine($"SESSION_STARTED tls={session.TlsProtocol} cipher={session.CipherSuite}");

            using var cts = new CancellationTokenSource();
            Task pump = PumpFramesAsync(session, jpeg, width, height, fps, cts.Token);
            await Task.Delay(600, cts.Token);
            Console.WriteLine("READY_FOR_TOUCH");

            Task allGestures = Task.WhenAll(click.Task, dragUp.Task, rightClick.Task);
            Task timeout = Task.Delay(TimeSpan.FromSeconds(seconds), cts.Token);
            Task finished = await Task.WhenAny(allGestures, timeout, ended.Task);
            bool all = allGestures.IsCompleted;

            Console.WriteLine(
                $"GESTURES click={click.Task.IsCompleted} dragUp={dragUp.Task.IsCompleted} " +
                $"rightClick={rightClick.Task.IsCompleted} inputs={Volatile.Read(ref inputs)} " +
                $"applyFailures={Volatile.Read(ref applyFailures)} " +
                $"framesSent={session.FramesSent} droppedFrames={session.DroppedFrames} " +
                $"rttMs={session.LastRoundTripMs} rejectedInputs={session.RejectedInputs} " +
                $"sessionState={session.State} ended={ended.Task.IsCompleted}");

            cts.Cancel();
            try
            {
                await pump;
            }
            catch (OperationCanceledException)
            {
                // Normal stop.
            }

            if (!ended.Task.IsCompleted)
            {
                await session.DisconnectAsync();
            }

            return all ? 0 : 4;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"PROBE_ERROR {ex.GetType().Name}: {ex.Message}");
            return 5;
        }
    }

    private static async Task PumpFramesAsync(
        SecureSessionClient session,
        byte[] jpeg,
        int width,
        int height,
        int fps,
        CancellationToken cancellationToken)
    {
        int id = 0;
        int intervalMs = Math.Max(1, 1000 / Math.Clamp(fps, 1, 60));
        while (!cancellationToken.IsCancellationRequested && session.State == SessionState.Streaming)
        {
            id++;
            session.TryQueueFrame(new JpegFrame(
                id,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                width,
                height,
                72,
                jpeg));
            await Task.Delay(intervalMs, cancellationToken);
        }
    }

    /// <summary>Records nothing; used when the probe only observes input.</summary>
    private sealed class NullProbeSink : IMouseSink
    {
        public void MoveTo(int screenX, int screenY)
        {
        }

        public void ButtonDown(MouseButton button)
        {
        }

        public void ButtonUp(MouseButton button)
        {
        }

        public void Wheel(int deltaX, int deltaY)
        {
        }
    }

    /// <summary>
    /// Stands in for WindowsMouseSink on a desktop that refuses input
    /// injection (elevated foreground window / locked session) — SendInput
    /// returns zero there and the production sink throws.
    /// </summary>
    private sealed class FailingMouseSink : IMouseSink
    {
        public void MoveTo(int screenX, int screenY) => Fail();

        public void ButtonDown(MouseButton button) => Fail();

        public void ButtonUp(MouseButton button) => Fail();

        public void Wheel(int deltaX, int deltaY) => Fail();

        private static void Fail() =>
            throw new System.ComponentModel.Win32Exception(5, "SendInput was denied (simulated).");
    }

    private static (int Width, int Height) ReadJpegSize(byte[] data)
    {
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8)
        {
            throw new InvalidDataException("Not a JPEG file.");
        }

        int index = 2;
        while (index + 9 < data.Length)
        {
            if (data[index] != 0xFF)
            {
                index++;
                continue;
            }

            byte marker = data[index + 1];
            if (marker is 0xD8 or 0xD9 or 0x01 || marker is >= 0xD0 and <= 0xD7)
            {
                index += 2;
                continue;
            }

            int length = (data[index + 2] << 8) | data[index + 3];
            if (length < 2)
            {
                break;
            }

            bool isStartOfFrame = marker is >= 0xC0 and <= 0xC3
                or >= 0xC5 and <= 0xC7
                or >= 0xC9 and <= 0xCB
                or >= 0xCD and <= 0xCF;
            if (isStartOfFrame)
            {
                int height = (data[index + 5] << 8) | data[index + 6];
                int width = (data[index + 7] << 8) | data[index + 8];
                return (width, height);
            }

            index += 2 + length;
        }

        throw new InvalidDataException("JPEG dimensions were not found.");
    }
}
