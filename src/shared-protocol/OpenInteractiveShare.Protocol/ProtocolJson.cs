using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenInteractiveShare.Protocol;

public static class ProtocolJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    public static byte[] SerializeToUtf8Bytes<T>(T value) =>
        JsonSerializer.SerializeToUtf8Bytes(value, Options);

    public static T Deserialize<T>(ReadOnlySpan<byte> utf8Json)
    {
        if (utf8Json.Length == 0 || utf8Json.Length > ProtocolConstants.MaxControlPayloadBytes)
        {
            throw new ProtocolException("Control message size is outside the allowed range.");
        }

        try
        {
            T? value = JsonSerializer.Deserialize<T>(utf8Json, Options);
            return value ?? throw new ProtocolException("Control message was empty JSON.");
        }
        catch (JsonException ex)
        {
            throw new ProtocolException("Malformed JSON control message.", ex);
        }
    }

    public static bool TryGetMessageType(ReadOnlySpan<byte> utf8Json, out string? type)
    {
        type = null;
        if (utf8Json.Length == 0 || utf8Json.Length > ProtocolConstants.MaxControlPayloadBytes)
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(utf8Json.ToArray());
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("type", out JsonElement element) &&
                element.ValueKind == JsonValueKind.String)
            {
                type = element.GetString();
                return !string.IsNullOrWhiteSpace(type);
            }
        }
        catch (JsonException)
        {
            // Reported as false.
        }

        return false;
    }
}

public sealed class ProtocolException : Exception
{
    public ProtocolException(string message) : base(message) { }
    public ProtocolException(string message, Exception inner) : base(message, inner) { }
}
