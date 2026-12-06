namespace OpenInteractiveShare.Protocol;

public static class ProtocolValidator
{
    public static bool IsSixDigitCode(string? code)
    {
        if (code is null || code.Length != 6)
        {
            return false;
        }

        foreach (char c in code)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    public static bool ValidatePairRequest(PairRequestMessage request, out string error)
    {
        if (request.ProtocolVersion != ProtocolConstants.Version)
        {
            error = $"Protocol version {request.ProtocolVersion} is not supported (expected {ProtocolConstants.Version}).";
            return false;
        }

        if (!IsSixDigitCode(request.Code))
        {
            error = "Pairing code must contain exactly six digits.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.PcName) || request.PcName.Length > 64)
        {
            error = "PC name length is invalid.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.PcId) || request.PcId.Length > 128)
        {
            error = "PC id length is invalid.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.ClientNonce) || request.ClientNonce.Length > 128)
        {
            error = "Client nonce length is invalid.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    public static bool ValidateSessionStart(SessionStartMessage start, out string error)
    {
        if (string.IsNullOrWhiteSpace(start.SessionId) || start.SessionId.Length > 128)
        {
            error = "Session id is invalid.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(start.SessionToken) || start.SessionToken.Length > 512)
        {
            error = "Session token is invalid.";
            return false;
        }

        if (start.Width is < 64 or > ProtocolConstants.MaxFrameDimension ||
            start.Height is < 64 or > ProtocolConstants.MaxFrameDimension)
        {
            error = $"Stream dimensions {start.Width}x{start.Height} are invalid.";
            return false;
        }

        if (start.FpsCap is < 1 or > 60)
        {
            error = "FPS cap must be between 1 and 60.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}
