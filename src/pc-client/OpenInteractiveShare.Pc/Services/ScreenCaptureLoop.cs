using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using OpenInteractiveShare.Pc.Core;
using OpenInteractiveShare.Protocol;

namespace OpenInteractiveShare.Pc.Services;

/// <summary>
/// Captures one display with GDI (CopyFromScreen), scales only when needed and
/// encodes JPEG in memory. No frame is ever written to disk.
/// </summary>
public sealed class ScreenCaptureLoop : IDisposable
{
    private readonly DisplayInfo _display;
    private readonly QualityOption _quality;
    private readonly int _fpsCap;
    private readonly Func<JpegFrame, bool> _enqueue;
    private CancellationTokenSource? _cts;
    private Task? _task;
    private int _outputWidth;
    private int _outputHeight;
    private int _measuredFps;

    public ScreenCaptureLoop(
        DisplayInfo display,
        QualityOption quality,
        int fpsCap,
        Func<JpegFrame, bool> enqueue)
    {
        _display = display;
        _quality = quality;
        _fpsCap = fpsCap;
        _enqueue = enqueue;
    }

    public event Action<int>? FpsChanged;
    public event Action<Exception>? Failed;

    public int OutputWidth => Volatile.Read(ref _outputWidth);
    public int OutputHeight => Volatile.Read(ref _outputHeight);
    public int MeasuredFps => Volatile.Read(ref _measuredFps);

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
        try
        {
            using GdiScreenCapture capture = new(_display.Bounds, _quality.MaxDimension);
            AdaptiveQualityController quality = new(
                _quality.InitialQuality,
                _quality.MinQuality,
                _quality.MaxQuality);
            TimeSpan frameInterval = TimeSpan.FromMilliseconds(1000.0 / Math.Max(1, _fpsCap));
            Stopwatch fpsWatch = Stopwatch.StartNew();
            int framesInWindow = 0;
            int frameId = 0;

            while (!cancellationToken.IsCancellationRequested)
            {
                long started = Stopwatch.GetTimestamp();
                JpegFrame frame = capture.CaptureJpeg(quality.CurrentQuality, ++frameId);
                bool queued = _enqueue(frame);
                int elapsedMs = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                quality.Report(elapsedMs, dropped: !queued);

                Volatile.Write(ref _outputWidth, frame.Width);
                Volatile.Write(ref _outputHeight, frame.Height);
                framesInWindow++;

                if (fpsWatch.ElapsedMilliseconds >= 1000)
                {
                    int fps = (int)Math.Round(framesInWindow * 1000.0 / Math.Max(1, fpsWatch.ElapsedMilliseconds));
                    Volatile.Write(ref _measuredFps, fps);
                    FpsChanged?.Invoke(fps);
                    framesInWindow = 0;
                    fpsWatch.Restart();
                }

                TimeSpan remaining = frameInterval - Stopwatch.GetElapsedTime(started);
                if (remaining > TimeSpan.Zero)
                {
                    await Task.Delay(remaining, cancellationToken).ConfigureAwait(false);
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

internal sealed class GdiScreenCapture : IDisposable
{
    private readonly DisplayRect _bounds;
    private readonly Bitmap _raw;
    private readonly Graphics _rawGraphics;
    private readonly Bitmap? _scaled;
    private readonly Graphics? _scaledGraphics;
    private readonly MemoryStream _buffer = new(1024 * 1024);
    private readonly ImageCodecInfo _jpegCodec;
    private readonly EncoderParameters _encoderParameters;

    public GdiScreenCapture(DisplayRect bounds, int maxDimension)
    {
        if (!bounds.IsValid)
        {
            throw new ArgumentException("Display bounds are invalid.", nameof(bounds));
        }

        _bounds = bounds;
        _raw = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);
        _rawGraphics = Graphics.FromImage(_raw);

        double scale = Math.Min(1.0, (double)maxDimension / Math.Max(bounds.Width, bounds.Height));
        if (scale < 0.999)
        {
            int width = Math.Max(2, (int)Math.Round(bounds.Width * scale));
            int height = Math.Max(2, (int)Math.Round(bounds.Height * scale));
            _scaled = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            _scaledGraphics = Graphics.FromImage(_scaled);
            _scaledGraphics.InterpolationMode = InterpolationMode.Bilinear;
            _scaledGraphics.CompositingQuality = CompositingQuality.HighSpeed;
            _scaledGraphics.PixelOffsetMode = PixelOffsetMode.HighSpeed;
        }

        _jpegCodec = ImageCodecInfo.GetImageEncoders().First(codec => codec.MimeType == "image/jpeg");
        _encoderParameters = new EncoderParameters(1);
        _encoderParameters.Param[0] = new EncoderParameter(Encoder.Quality, 65L);
    }

    public JpegFrame CaptureJpeg(int quality, int frameId)
    {
        _rawGraphics.CopyFromScreen(
            _bounds.Left,
            _bounds.Top,
            0,
            0,
            _raw.Size,
            CopyPixelOperation.SourceCopy);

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

        _buffer.SetLength(0);
        _encoderParameters.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
        target.Save(_buffer, _jpegCodec, _encoderParameters);
        byte[] jpeg = _buffer.ToArray();
        return new JpegFrame(
            frameId,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            target.Width,
            target.Height,
            quality,
            jpeg);
    }

    public void Dispose()
    {
        _buffer.Dispose();
        _encoderParameters.Dispose();
        _scaledGraphics?.Dispose();
        _scaled?.Dispose();
        _rawGraphics.Dispose();
        _raw.Dispose();
    }
}
