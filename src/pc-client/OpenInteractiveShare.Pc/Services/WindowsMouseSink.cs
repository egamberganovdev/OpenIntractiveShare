using System.ComponentModel;
using System.Runtime.InteropServices;
using OpenInteractiveShare.Pc.Core;
using OpenInteractiveShare.Pc.Localization;

namespace OpenInteractiveShare.Pc.Services;

/// <summary>
/// Injects absolute mouse movement and button/wheel events with SendInput.
/// Coordinates are physical desktop pixels (the process is PerMonitorV2 aware).
/// </summary>
public sealed class WindowsMouseSink : IMouseSink
{
    private const uint InputMouse = 0;
    private const uint MouseMove = 0x0001;
    private const uint LeftDown = 0x0002;
    private const uint LeftUp = 0x0004;
    private const uint RightDown = 0x0008;
    private const uint RightUp = 0x0010;
    private const uint MiddleDown = 0x0020;
    private const uint MiddleUp = 0x0040;
    private const uint WheelFlag = 0x0800;
    private const uint HWheelFlag = 0x1000;
    private const uint VirtualDesk = 0x4000;
    private const uint Absolute = 0x8000;

    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    private readonly int _virtualLeft;
    private readonly int _virtualTop;
    private readonly int _virtualWidth;
    private readonly int _virtualHeight;

    public WindowsMouseSink()
    {
        _virtualLeft = GetSystemMetrics(SmXVirtualScreen);
        _virtualTop = GetSystemMetrics(SmYVirtualScreen);
        _virtualWidth = Math.Max(1, GetSystemMetrics(SmCxVirtualScreen));
        _virtualHeight = Math.Max(1, GetSystemMetrics(SmCyVirtualScreen));
    }

    public void MoveTo(int screenX, int screenY)
    {
        SendMove(screenX, screenY);
    }

    public void ButtonDown(MouseButton button)
    {
        SendMouse(button switch
        {
            MouseButton.Left => LeftDown,
            MouseButton.Right => RightDown,
            MouseButton.Middle => MiddleDown,
            _ => throw new ArgumentOutOfRangeException(nameof(button))
        }, 0);
    }

    public void ButtonUp(MouseButton button)
    {
        SendMouse(button switch
        {
            MouseButton.Left => LeftUp,
            MouseButton.Right => RightUp,
            MouseButton.Middle => MiddleUp,
            _ => throw new ArgumentOutOfRangeException(nameof(button))
        }, 0);
    }

    public void Wheel(int deltaX, int deltaY)
    {
        if (deltaY != 0)
        {
            SendMouse(WheelFlag, unchecked((uint)deltaY));
        }

        if (deltaX != 0)
        {
            SendMouse(HWheelFlag, unchecked((uint)deltaX));
        }
    }

    private void SendMove(int screenX, int screenY)
    {
        int relativeX = Math.Clamp(screenX - _virtualLeft, 0, _virtualWidth - 1);
        int relativeY = Math.Clamp(screenY - _virtualTop, 0, _virtualHeight - 1);
        int dx = (int)Math.Round(relativeX * 65535.0 / Math.Max(1, _virtualWidth - 1));
        int dy = (int)Math.Round(relativeY * 65535.0 / Math.Max(1, _virtualHeight - 1));

        INPUT input = new()
        {
            Type = InputMouse,
            Mouse = new MOUSEINPUT
            {
                Dx = dx,
                Dy = dy,
                MouseData = 0,
                Flags = MouseMove | Absolute | VirtualDesk,
                Time = 0,
                ExtraInfo = UIntPtr.Zero
            }
        };

        Send(input);
    }

    private static void SendMouse(uint flags, uint mouseData)
    {
        INPUT input = new()
        {
            Type = InputMouse,
            Mouse = new MOUSEINPUT
            {
                Dx = 0,
                Dy = 0,
                MouseData = mouseData,
                Flags = flags,
                Time = 0,
                ExtraInfo = UIntPtr.Zero
            }
        };

        Send(input);
    }

    private static void Send(INPUT input)
    {
        INPUT[] inputs = [input];
        uint sent = SendInput(1, inputs, Marshal.SizeOf<INPUT>());
        if (sent != 1)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), Strings.Get("SendInputFailed"));
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint numberOfInputs, INPUT[] inputs, int sizeOfInputStructure);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint Type;
        public MOUSEINPUT Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }
}
