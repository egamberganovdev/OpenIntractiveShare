namespace OpenInteractiveShare.Protocol;

public enum InputDisposition
{
    Accepted,
    RateLimited,
    Rejected
}

public readonly record struct InputPolicyResult(InputDisposition Disposition, string? Reason)
{
    public bool IsAccepted => Disposition == InputDisposition.Accepted;

    public static InputPolicyResult Accepted { get; } = new(InputDisposition.Accepted, null);
}

/// <summary>
/// Server-side validation of every input message. Rejects replayed sequences,
/// invalid coordinates/actions and floods. Button-up/cancel are never rate limited
/// so a flood cannot prevent the PC from releasing a held mouse button.
/// </summary>
public sealed class InputPolicy
{
    private readonly TokenBucket _bucket;
    private long _lastSequence;

    public InputPolicy(
        double ratePerSecond = ProtocolConstants.InputEventsPerSecond,
        double burst = ProtocolConstants.InputBurst)
    {
        _bucket = new TokenBucket(ratePerSecond, burst);
    }

    public InputPolicyResult Evaluate(InputMessage message, string expectedSessionId, long nowMs)
    {
        if (message is null)
        {
            return new InputPolicyResult(InputDisposition.Rejected, "Input message is null.");
        }

        if (!string.Equals(message.SessionId, expectedSessionId, StringComparison.Ordinal))
        {
            return new InputPolicyResult(InputDisposition.Rejected, "Input session id does not match.");
        }

        if (!InputActions.All.Contains(message.Action))
        {
            return new InputPolicyResult(InputDisposition.Rejected, $"Unknown input action '{message.Action}'.");
        }

        if (!double.IsFinite(message.X) || !double.IsFinite(message.Y) ||
            message.X is < 0.0 or > 1.0 || message.Y is < 0.0 or > 1.0)
        {
            return new InputPolicyResult(InputDisposition.Rejected, "Normalized coordinates are outside [0,1].");
        }

        if (message.Action == InputActions.Scroll)
        {
            const int limit = ProtocolConstants.MouseWheelNotch * 10;
            if (message.DeltaX is < -limit or > limit || message.DeltaY is < -limit or > limit)
            {
                return new InputPolicyResult(InputDisposition.Rejected, "Scroll delta is outside the allowed range.");
            }
        }

        if (message.Seq <= 0 || message.Seq <= _lastSequence)
        {
            return new InputPolicyResult(InputDisposition.Rejected, "Duplicated or replayed input sequence.");
        }

        _lastSequence = message.Seq;

        bool mustDeliver = message.Action is InputActions.Up or InputActions.Cancel;
        if (!mustDeliver && !_bucket.TryTake(nowMs))
        {
            return new InputPolicyResult(InputDisposition.RateLimited, "Input rate limit exceeded.");
        }

        return InputPolicyResult.Accepted;
    }

    public void Reset()
    {
        _lastSequence = 0;
    }
}
