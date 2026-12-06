using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using OpenInteractiveShare.Pc.Core;
using OpenInteractiveShare.Protocol;

namespace OpenInteractiveShare.Pc.Services;

/// <summary>
/// Captures a display (CopyFromScreen) or open window (PrintWindow + fallback) in native 32bpp,
/// skips unchanged frames via SIMD pixel comparison to eliminate Wi-Fi flooding,
/// sends crisp high-bitrate JPEG during motion and a 100%-lossless PNG refinement frame
/// once motion settles, and supports hot-swapping capture sources mid-session.
/// </summary>
public sealed class ScreenCaptureLoop : IDisposable
{
    private readonly QualityOption _quality;
    private readonly int _fpsCap;
    private readonly Func<JpegFrame, bool> _enqueue;
    private readonly Func<int>? _getQueuedCount;
    private readonly Func<int>? _getLastNetworkMs;
    private readonly object _targetGate = new();
    private CaptureSourceOption _target;
    private volatile bool _targetDirty;
    private CancellationTokenSource? _cts;
    private Task? _task;
    private int _outputWidth;
    private int _outputHeight;
    private int _measuredFps;
    private long _lastPreviewAtMs;

    public ScreenCaptureLoop(
        DisplayInfo display,
        QualityOption quality,
        int fpsCap,
        Func<JpegFrame, bool> enqueue)
        : this(
            new CaptureSourceOption(
                Id: $"display:{display.Index}",
                Kind: CaptureSourceKind.Display,
                Title: display.Label,
                Subtitle: $"{display.Bounds.Width}×{display.Bounds.Height}",
                Bounds: display.Bounds,
                Hwnd: IntPtr.Zero,
                IsPrimary: display.Primary,
                ProcessName: "Desktop"),
            quality,
            fpsCap,
            enqueue)
    {
    }

    public ScreenCaptureLoop(
        CaptureSourceOption target,
        QualityOption quality,
        int fpsCap,
        Func<JpegFrame, bool> enqueue,
        Func<int>? getQueuedCount = null,
        Func<int>? getLastNetworkMs = null)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _quality = quality ?? throw new ArgumentNullException(nameof(quality));
        _fpsCap = Math.Clamp(fpsCap, 1, 60);
        _enqueue = enqueue ?? throw new ArgumentNullException(nameof(enqueue));
        _getQueuedCount = getQueuedCount;
        _getLastNetworkMs = getLastNetworkMs;
    }

    public event Action<int>? FpsChanged;
    public event Action<Exception>? Failed;
    public event Action<DisplayRect>? BoundsChanged;
    public event Action<byte[]>? PreviewFrameReady;

    public int OutputWidth => Volatile.Read(ref _outputWidth);
    public int OutputHeight => Volatile.Read(ref _outputHeight);
    public int MeasuredFps => Volatile.Read(ref _measuredFps);

    public CaptureSourceOption CurrentTarget
    {
        get { lock (_targetGate) { return _target; } }
    }

    public void UpdateTarget(CaptureSourceOption target)
    {
        ArgumentNullException.ThrowIfNull(target);
        lock (_targetGate)
        {
            _target = target;
            _targetDirty = true;
        }
    }

    public void Start()
    {
        if (_cts is not null)
        {
            throw new InvalidOperationException("Capture loop is already running.");
        }

        _cts = new CancellationTokenSource();
        _task = Task.Run(() => RunAsync(_cts.Token));
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        GdiSourceCapture? capture = null;
        try
        {
            CaptureSourceOption activeTarget = CurrentTarget;
            capture = new GdiSourceCapture(activeTarget, _quality.MaxDimension);
            AdaptiveQualityController quality = new(
                _quality.InitialQuality,
                _quality.MinQuality,
                _quality.MaxQuality);

            TimeSpan frameInterval = TimeSpan.FromMilliseconds(1000.0 / Math.Max(1, _fpsCap));
            Stopwatch fpsWatch = Stopwatch.StartNew();
            int framesInWindow = 0;
            int frameId = 0;
            DisplayRect lastReportedBounds = activeTarget.GetLiveBounds();

            while (!cancellationToken.IsCancellationRequested)
            {
                if (_targetDirty)
                {
                    _targetDirty = false;
                    activeTarget = CurrentTarget;
                    capture.Dispose();
                    capture = new GdiSourceCapture(activeTarget, _quality.MaxDimension);
                    DisplayRect fresh = activeTarget.GetLiveBounds();
                    lastReportedBounds = fresh;
                    BoundsChanged?.Invoke(fresh);
                }

                // Back off briefly if the TLS writer queue already holds 2 unsent frames,
                // preventing artificial frame drops that collapse JPEG quality.
                if (_getQueuedCount?.Invoke() >= 2)
                {
                    await Task.Delay(5, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                long started = Stopwatch.GetTimestamp();
                JpegFrame? frame = capture.CaptureNextFrame(
                    quality.CurrentQuality,
                    ref frameId,
                    out DisplayRect liveBounds);

                if (liveBounds.IsValid && liveBounds != lastReportedBounds)
                {
                    lastReportedBounds = liveBounds;
                    BoundsChanged?.Invoke(liveBounds);
                }

                if (frame is not null)
                {
                    bool queued = _enqueue(frame);
                    int captureMs = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    int netMs = _getLastNetworkMs?.Invoke() ?? 0;
                    if (frame.Quality < 100)
                    {
                        quality.Report(Math.Max(captureMs, netMs), dropped: !queued);
                    }

                    Volatile.Write(ref _outputWidth, frame.Width);
                    Volatile.Write(ref _outputHeight, frame.Height);
                    framesInWindow++;

                    long nowMs = Environment.TickCount64;
                    if (PreviewFrameReady is not null && nowMs - Interlocked.Read(ref _lastPreviewAtMs) >= 90)
                    {
                        Interlocked.Exchange(ref _lastPreviewAtMs, nowMs);
                        PreviewFrameReady.Invoke(frame.Jpeg);
                    }
                }

                if (fpsWatch.ElapsedMilliseconds >= 1000)
                {
                    int fps = (int)Math.Round(framesInWindow * 1000.0 / Math.Max(1, fpsWatch.ElapsedMilliseconds));
                    Volatile.Write(ref _measuredFps, fps);
                    FpsChanged?.Invoke(fps);
                    framesInWindow = 0;
                    fpsWatch.Restart();
                }

                TimeSpan remaining = frameInterval - Stopwatch.GetElapsedTime(started);
                if (remaining > TimeSpan.FromMilliseconds(2.5))
                {
                    await Task.Delay(remaining - TimeSpan.FromMilliseconds(1.5), cancellationToken).ConfigureAwait(false);
                }

                while (!cancellationToken.IsCancellationRequested &&
                       Stopwatch.GetElapsedTime(started) < frameInterval)
                {
                    Thread.SpinWait(80);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            Failed?.Invoke(ex);
        }
        finally
        {
            capture?.Dispose();
        }
    }

    public void Dispose()
    {
        try
        {
            _cts?.Cancel();
            _task?.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Shutdown is best effort.
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            _task = null;
        }
    }
}

internal sealed class GdiSourceCapture : IDisposable
{
    private const uint PwRenderFullContent = 2;
    private const int MaxLosslessPngBytes = 4 * 1024 * 1024;
    private const long IdleRefineDelayMs = 140;

    private readonly CaptureSourceOption _target;
    private readonly int _maxDimension;
    private DisplayRect _currentBounds;
    private Bitmap _raw;
    private Graphics _rawGraphics;
    private Bitmap? _scaled;
    private Graphics? _scaledGraphics;
    private readonly MemoryStream _buffer = new(2 * 1024 * 1024);
    private readonly ImageCodecInfo _jpegCodec;
    private readonly EncoderParameters _encoderParameters;

    private byte[] _currPixels = Array.Empty<byte>();
    private byte[] _prevPixels = Array.Empty<byte>();
    private int _prevPixelLength;
    private long _lastChangeTickMs;
    private bool _pngRefinedForCurrentFrame;

    public GdiSourceCapture(CaptureSourceOption target, int maxDimension)
    {
        _target = target;
        _maxDimension = maxDimension;
        DisplayRect initial = target.GetLiveBounds();
        if (!initial.IsValid)
        {
            throw new ArgumentException("Capture target bounds are invalid.", nameof(target));
        }

        _currentBounds = initial;
        (_raw, _rawGraphics, _scaled, _scaledGraphics) = CreateSurfaces(initial, maxDimension);

        _jpegCodec = ImageCodecInfo.GetImageEncoders().First(codec => codec.MimeType == "image/jpeg");
        _encoderParameters = new EncoderParameters(1);
        _encoderParameters.Param[0] = new EncoderParameter(Encoder.Quality, 92L);
    }

    public JpegFrame? CaptureNextFrame(int quality, ref int frameId, out DisplayRect liveBounds)
    {
        liveBounds = _target.GetLiveBounds();
        if (!liveBounds.IsValid)
        {
            liveBounds = _currentBounds;
            return null;
        }

        if (liveBounds.Width != _currentBounds.Width || liveBounds.Height != _currentBounds.Height)
        {
            DisposeSurfaces();
            _currentBounds = liveBounds;
            (_raw, _rawGraphics, _scaled, _scaledGraphics) = CreateSurfaces(liveBounds, _maxDimension);
            _prevPixelLength = 0;
            _pngRefinedForCurrentFrame = false;
        }
        else
        {
            _currentBounds = liveBounds;
        }

        bool capturedWindow = false;
        if (_target.Hwnd != IntPtr.Zero && !IsIconic(_target.Hwnd))
        {
            IntPtr hdc = _rawGraphics.GetHdc();
            try
            {
                capturedWindow = PrintWindow(_target.Hwnd, hdc, PwRenderFullContent);
            }
            finally
            {
                _rawGraphics.ReleaseHdc(hdc);
            }
        }

        if (!capturedWindow)
        {
            _rawGraphics.CopyFromScreen(
                _currentBounds.Left,
                _currentBounds.Top,
                0,
                0,
                _raw.Size,
                CopyPixelOperation.SourceCopy);
        }

        Bitmap target = _raw;
        if (_scaled is not null && _scaledGraphics is not null)
        {
            _scaledGraphics.DrawImage(
                _raw,
                new Rectangle(0, 0, _scaled.Width, _scaled.Height),
                0,
                0,
                _raw.Width,
                _raw.Height,
                GraphicsUnit.Pixel);
            target = _scaled;
        }

        bool changed = HasSurfaceChanged(target);
        long nowMs = Environment.TickCount64;

        if (changed)
        {
            _lastChangeTickMs = nowMs;
            _pngRefinedForCurrentFrame = false;
            return EncodeJpeg(target, quality, ++frameId);
        }

        // Once motion stops for ~140ms, push a single lossless PNG frame for razor-sharp
        // typography and color fidelity, then remain quiet until the next pixel change.
        if (!_pngRefinedForCurrentFrame && nowMs - _lastChangeTickMs >= IdleRefineDelayMs)
        {
            _pngRefinedForCurrentFrame = true;
            return EncodeCrispIdleFrame(target, ++frameId);
        }

        return null;
    }

    private bool HasSurfaceChanged(Bitmap surface)
    {
        var rect = new Rectangle(0, 0, surface.Width, surface.Height);
        BitmapData data = surface.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            int stride = Math.Abs(data.Stride);
            int totalBytes = stride * surface.Height;
            if (_currPixels.Length < totalBytes)
            {
                _currPixels = new byte[totalBytes];
            }

            if (data.Stride > 0)
            {
                Marshal.Copy(data.Scan0, _currPixels, 0, totalBytes);
            }
            else
            {
                IntPtr rowPtr = data.Scan0;
                for (int y = 0; y < surface.Height; y++)
                {
                    Marshal.Copy(rowPtr, _currPixels, y * stride, stride);
                    rowPtr = IntPtr.Add(rowPtr, data.Stride);
                }
            }

            if (_prevPixelLength == totalBytes &&
                _currPixels.AsSpan(0, totalBytes).SequenceEqual(_prevPixels.AsSpan(0, totalBytes)))
            {
                return false;
            }

            if (_prevPixels.Length < totalBytes)
            {
                _prevPixels = new byte[totalBytes];
            }

            Buffer.BlockCopy(_currPixels, 0, _prevPixels, 0, totalBytes);
            _prevPixelLength = totalBytes;
            return true;
        }
        finally
        {
            surface.UnlockBits(data);
        }
    }

    private JpegFrame EncodeJpeg(Bitmap target, int quality, int frameId)
    {
        _buffer.SetLength(0);
        _encoderParameters.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
        target.Save(_buffer, _jpegCodec, _encoderParameters);
        byte[] payload = _buffer.ToArray();
        return new JpegFrame(
            frameId,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            target.Width,
            target.Height,
            quality,
            payload);
    }

    private JpegFrame EncodeCrispIdleFrame(Bitmap target, int frameId)
    {
        _buffer.SetLength(0);
        target.Save(_buffer, ImageFormat.Png);
        if (_buffer.Length <= MaxLosslessPngBytes)
        {
            return new JpegFrame(
                frameId,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                target.Width,
                target.Height,
                100,
                _buffer.ToArray());
        }

        return EncodeJpeg(target, 97, frameId);
    }

    private static (Bitmap Raw, Graphics RawGraphics, Bitmap? Scaled, Graphics? ScaledGraphics) CreateSurfaces(
        DisplayRect bounds,
        int maxDimension)
    {
        // Native 32bpp matches the Windows desktop framebuffer and avoids slow GDI 32->24bpp conversion.
        var raw = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppRgb);
        var rawGraphics = Graphics.FromImage(raw);
        rawGraphics.CompositingMode = CompositingMode.SourceCopy;
        rawGraphics.CompositingQuality = CompositingQuality.HighQuality;
        rawGraphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        rawGraphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

        Bitmap? scaled = null;
        Graphics? scaledGraphics = null;
        double scale = Math.Min(1.0, (double)maxDimension / Math.Max(bounds.Width, bounds.Height));
        if (scale < 0.999)
        {
            int width = Math.Max(2, (int)Math.Round(bounds.Width * scale));
            int height = Math.Max(2, (int)Math.Round(bounds.Height * scale));
            scaled = new Bitmap(width, height, PixelFormat.Format32bppRgb);
            scaledGraphics = Graphics.FromImage(scaled);
            scaledGraphics.CompositingMode = CompositingMode.SourceCopy;
            scaledGraphics.CompositingQuality = CompositingQuality.HighQuality;
            scaledGraphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            scaledGraphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            scaledGraphics.SmoothingMode = SmoothingMode.HighQuality;
        }

        return (raw, rawGraphics, scaled, scaledGraphics);
    }

    private void DisposeSurfaces()
    {
        _scaledGraphics?.Dispose();
        _scaled?.Dispose();
        _rawGraphics.Dispose();
        _raw.Dispose();
    }

    public void Dispose()
    {
        _buffer.Dispose();
        _encoderParameters.Dispose();
        DisposeSurfaces();
    }

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);
}
