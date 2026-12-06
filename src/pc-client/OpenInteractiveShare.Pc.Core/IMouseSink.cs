namespace OpenInteractiveShare.Pc.Core;

public enum MouseButton
{
    Left,
    Right,
    Middle
}

public interface IMouseSink
{
    void MoveTo(int screenX, int screenY);
    void ButtonDown(MouseButton button);
    void ButtonUp(MouseButton button);
    void Wheel(int deltaX, int deltaY);
}
