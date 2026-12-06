using OpenInteractiveShare.Protocol;

namespace OpenInteractiveShare.Pc.Core;

/// <summary>
/// Converts validated monitor touch messages into mouse events and guarantees
/// that buttons are released when a session ends.
/// </summary>
public sealed class RemoteInputController
{
    private readonly IMouseSink _sink;
    private DisplayRect _display;
    private readonly HashSet<MouseButton> _held = [];
    private readonly object _gate = new();

    public RemoteInputController(IMouseSink sink, DisplayRect display)
    {
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        if (!display.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(display));
        }

        _display = display;
    }

    public IReadOnlyCollection<MouseButton> HeldButtons
    {
        get
        {
            lock (_gate)
            {
                return _held.ToArray();
            }
        }
    }

    public (int X, int Y) LastScreenPoint { get; private set; }

    public void UpdateBounds(DisplayRect bounds)
    {
        if (!bounds.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(bounds));
        }

        lock (_gate)
        {
            _display = bounds;
        }
    }

    public void Handle(InputMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        DisplayRect display;
        lock (_gate)
        {
            display = _display;
        }
        (int x, int y) = CoordinateMapper.NormalizedToScreen(message.X, message.Y, display);
        LastScreenPoint = (x, y);

        switch (message.Action)
        {
            case InputActions.Click:
                _sink.MoveTo(x, y);
                Press(MouseButton.Left);
                Release(MouseButton.Left);
                break;

            case InputActions.Down:
                _sink.MoveTo(x, y);
                Press(MouseButton.Left);
                break;

            case InputActions.Move:
                _sink.MoveTo(x, y);
                break;

            case InputActions.Up:
                _sink.MoveTo(x, y);
                Release(MouseButton.Left);
                break;

            case InputActions.RightClick:
                _sink.MoveTo(x, y);
                Press(MouseButton.Right);
                Release(MouseButton.Right);
                break;

            case InputActions.Scroll:
                _sink.MoveTo(x, y);
                _sink.Wheel(message.DeltaX, message.DeltaY);
                break;

            case InputActions.Cancel:
                ReleaseAll();
                break;

            default:
                throw new ProtocolException($"Unsupported input action: {message.Action}");
        }
    }

    public void ReleaseAll()
    {
        MouseButton[] buttons;
        lock (_gate)
        {
            buttons = _held.ToArray();
            _held.Clear();
        }

        foreach (MouseButton button in buttons)
        {
            try
            {
                _sink.ButtonUp(button);
            }
            catch
            {
                // Never let one failing release prevent the remaining buttons
                // from being released.
            }
        }
    }

    private void Press(MouseButton button)
    {
        lock (_gate)
        {
            if (!_held.Add(button))
            {
                return;
            }
        }

        try
        {
            _sink.ButtonDown(button);
        }
        catch
        {
            lock (_gate)
            {
                _held.Remove(button);
            }

            throw;
        }
    }

    private void Release(MouseButton button)
    {
        lock (_gate)
        {
            if (!_held.Remove(button))
            {
                return;
            }
        }

        _sink.ButtonUp(button);
    }
}
