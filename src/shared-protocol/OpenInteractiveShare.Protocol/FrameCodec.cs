using System.Buffers.Binary;

namespace OpenInteractiveShare.Protocol;

public enum FrameType : byte
{
    VideoJpeg = 1,
    ControlJson = 2
}

/// <summary>
/// Length-prefixed framing: [uint32 big-endian length][uint8 type][payload].
/// The length covers the type byte and the payload.
/// </summary>
public static class FrameCodec
{
    public static async ValueTask WriteAsync(
        Stream stream,
        FrameType type,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default)
    {
        int maximum = type == FrameType.VideoJpeg
            ? ProtocolConstants.MaxVideoPayloadBytes
            : ProtocolConstants.MaxControlPayloadBytes;

        if (payload.Length <= 0 || payload.Length > maximum)
        {
            throw new ProtocolException($"Invalid {type} payload length: {payload.Length}.");
        }

        byte[] header = new byte[5];
        BinaryPrimitives.WriteInt32BigEndian(header, payload.Length + 1);
        header[4] = (byte)type;
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async ValueTask<WireFrame?> ReadAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        byte[] lengthBuffer = new byte[4];
        int read = await ReadAtLeastAsync(stream, lengthBuffer, allowCleanEof: true, cancellationToken)
            .ConfigureAwait(false);
        if (read == 0)
        {
            return null;
        }

        if (read != 4)
        {
            throw new EndOfStreamException("Connection closed in the middle of a frame length.");
        }

        int totalLength = BinaryPrimitives.ReadInt32BigEndian(lengthBuffer);
        if (totalLength < 2 || totalLength > ProtocolConstants.MaxVideoPayloadBytes + 1)
        {
            throw new ProtocolException($"Invalid frame length: {totalLength}.");
        }

        byte[] typeBuffer = new byte[1];
        await ReadExactlyAsync(stream, typeBuffer, cancellationToken).ConfigureAwait(false);
        if (!Enum.IsDefined(typeof(FrameType), typeBuffer[0]))
        {
            throw new ProtocolException($"Unknown frame type: {typeBuffer[0]}.");
        }

        FrameType type = (FrameType)typeBuffer[0];
        int payloadLength = totalLength - 1;
        int maximum = type == FrameType.VideoJpeg
            ? ProtocolConstants.MaxVideoPayloadBytes
            : ProtocolConstants.MaxControlPayloadBytes;
        if (payloadLength <= 0 || payloadLength > maximum)
        {
            throw new ProtocolException($"Payload length {payloadLength} is invalid for {type}.");
        }

        byte[] payload = new byte[payloadLength];
        await ReadExactlyAsync(stream, payload, cancellationToken).ConfigureAwait(false);
        return new WireFrame(type, payload);
    }

    public static async ValueTask WriteControlAsync<T>(
        Stream stream,
        T message,
        CancellationToken cancellationToken = default)
    {
        byte[] payload = ProtocolJson.SerializeToUtf8Bytes(message);
        await WriteAsync(stream, FrameType.ControlJson, payload, cancellationToken).ConfigureAwait(false);
    }

    private static async ValueTask ReadExactlyAsync(
        Stream stream,
        Memory<byte> buffer,
        CancellationToken cancellationToken)
    {
        int read = await ReadAtLeastAsync(stream, buffer, allowCleanEof: false, cancellationToken)
            .ConfigureAwait(false);
        if (read != buffer.Length)
        {
            throw new EndOfStreamException("Connection closed in the middle of a frame.");
        }
    }

    private static async ValueTask<int> ReadAtLeastAsync(
        Stream stream,
        Memory<byte> buffer,
        bool allowCleanEof,
        CancellationToken cancellationToken)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer[total..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                if (total == 0 && allowCleanEof)
                {
                    return 0;
                }

                return total;
            }

            total += read;
        }

        return total;
    }
}

public sealed record WireFrame(FrameType Type, byte[] Payload);
