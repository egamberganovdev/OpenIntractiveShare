using System.Buffers.Binary;

namespace OpenInteractiveShare.Protocol;

public sealed record JpegFrame(
    int FrameId,
    long TimestampMs,
    int Width,
    int Height,
    int Quality,
    byte[] Jpeg);

/// <summary>
/// Video payload: frameId(4) timestampMs(8) width(2) height(2) quality(1) JPEG bytes.
/// </summary>
public static class VideoFrameCodec
{
    public const int HeaderSize = 17;

    public static byte[] CreatePayload(JpegFrame frame)
    {
        Validate(frame.Width, frame.Height, frame.Quality, frame.Jpeg.Length);
        byte[] payload = new byte[HeaderSize + frame.Jpeg.Length];
        Span<byte> span = payload;
        BinaryPrimitives.WriteInt32BigEndian(span, frame.FrameId);
        BinaryPrimitives.WriteInt64BigEndian(span[4..], frame.TimestampMs);
        BinaryPrimitives.WriteUInt16BigEndian(span[12..], (ushort)frame.Width);
        BinaryPrimitives.WriteUInt16BigEndian(span[14..], (ushort)frame.Height);
        span[16] = (byte)frame.Quality;
        frame.Jpeg.CopyTo(span[HeaderSize..]);
        return payload;
    }

    public static async ValueTask WriteAsync(
        Stream stream,
        JpegFrame frame,
        CancellationToken cancellationToken = default)
    {
        Validate(frame.Width, frame.Height, frame.Quality, frame.Jpeg.Length);
        if (frame.FrameId <= 0)
        {
            throw new ProtocolException("Video frame id must be positive.");
        }

        int totalFrameBytes = 5 + HeaderSize + frame.Jpeg.Length;
        byte[] packet = System.Buffers.ArrayPool<byte>.Shared.Rent(totalFrameBytes);
        try
        {
            Span<byte> span = packet.AsSpan(0, totalFrameBytes);
            BinaryPrimitives.WriteInt32BigEndian(span, 1 + HeaderSize + frame.Jpeg.Length);
            span[4] = (byte)FrameType.VideoJpeg;
            Span<byte> header = span[5..];
            BinaryPrimitives.WriteInt32BigEndian(header, frame.FrameId);
            BinaryPrimitives.WriteInt64BigEndian(header[4..], frame.TimestampMs);
            BinaryPrimitives.WriteUInt16BigEndian(header[12..], (ushort)frame.Width);
            BinaryPrimitives.WriteUInt16BigEndian(header[14..], (ushort)frame.Height);
            header[16] = (byte)frame.Quality;
            frame.Jpeg.CopyTo(span[(5 + HeaderSize)..]);

            await stream.WriteAsync(packet.AsMemory(0, totalFrameBytes), cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(packet);
        }
    }

    public static JpegFrame Parse(ReadOnlySpan<byte> payload)
    {
        if (payload.Length <= HeaderSize)
        {
            throw new ProtocolException("Video payload is too short.");
        }

        int frameId = BinaryPrimitives.ReadInt32BigEndian(payload);
        long timestamp = BinaryPrimitives.ReadInt64BigEndian(payload[4..]);
        int width = BinaryPrimitives.ReadUInt16BigEndian(payload[12..]);
        int height = BinaryPrimitives.ReadUInt16BigEndian(payload[14..]);
        int quality = payload[16];
        byte[] jpeg = payload[HeaderSize..].ToArray();
        Validate(width, height, quality, jpeg.Length);
        return new JpegFrame(frameId, timestamp, width, height, quality, jpeg);
    }

    /// <summary>
    /// Non-throwing validation. The PC captures frames in a background loop, so a
    /// malformed frame must be rejected where it is produced instead of throwing
    /// inside the network writer.
    /// </summary>
    public static bool IsValid(JpegFrame frame) =>
        IsValid(frame.Width, frame.Height, frame.Quality, frame.Jpeg.Length);

    public static bool IsValid(int width, int height, int quality, int jpegLength) =>
        width is > 0 and <= ProtocolConstants.MaxFrameDimension &&
        height is > 0 and <= ProtocolConstants.MaxFrameDimension &&
        quality is >= 1 and <= 100 &&
        jpegLength > 0 &&
        jpegLength <= ProtocolConstants.MaxVideoPayloadBytes - HeaderSize;

    private static void Validate(int width, int height, int quality, int jpegLength)
    {
        if (width is <= 0 or > ProtocolConstants.MaxFrameDimension ||
            height is <= 0 or > ProtocolConstants.MaxFrameDimension)
        {
            throw new ProtocolException($"Invalid video dimensions: {width}x{height}.");
        }

        if (quality is < 1 or > 100)
        {
            throw new ProtocolException($"Invalid JPEG quality: {quality}.");
        }

        if (jpegLength <= 0 || jpegLength > ProtocolConstants.MaxVideoPayloadBytes - HeaderSize)
        {
            throw new ProtocolException($"Invalid JPEG payload length: {jpegLength}.");
        }
    }
}
