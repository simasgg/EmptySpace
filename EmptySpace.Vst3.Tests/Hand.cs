using System.Runtime.InteropServices;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Ui;

namespace EmptySpace.Tests;

/// <summary>
/// A hand on the mouse, and on Shift, over the panel in a host's window. A message goes to the panel only when Windows
/// would send it there, to the window that has the mouse or else to the one under the pointer, and every message tells
/// what is held at that moment. The VST2's tests use it as well.
/// </summary>
internal sealed partial class Hand
{
    private const int KeyDown = 0x0100;
    private const int MouseMove = 0x0200;
    private const int LeftDown = 0x0201;
    private const int LeftUp = 0x0202;
    private const int LeftDownAgain = 0x0203;
    private const int RightDown = 0x0204;
    private const int RightUp = 0x0205;
    private const int MouseWheel = 0x020A;
    private const int MouseLeave = 0x02A3;
    private const int LeftButton = 1;
    private const int RightButton = 2;
    private const int ShiftKey = 0x10;

    // Every mouse button (3 is Ctrl+Break), and Shift.
    private static readonly int[] WatchedKeys = [LeftButton, RightButton, 4, 5, 6, ShiftKey];

    private readonly HostWindow window;
    private readonly nint panel;
    private readonly ReverbEditorControl control;

    /// <param name="window">With the panel open in it.</param>
    public Hand(HostWindow window)
    {
        this.window = window;
        control = window.Panel;
        panel = window.PanelHandle;

        // The panel measures its selectors when it is painted, which Windows does not ask for out here.
        window.Picture();
    }

    /// <summary>Where the pointer is, in the panel.</summary>
    public Point At { get; set; }

    public bool HoldsLeft { get; private set; }

    public bool HoldsRight { get; private set; }

    public bool Shift
    {
        get;
        set
        {
            field = value;
            SetKeyboardState(KeyState());
        }
    }

    /// <summary>Whether Windows would send the panel what the mouse does now.</summary>
    public bool ReachesPanel => GetCapture() is var owner and not 0 ? owner == panel : control.IsHandleCreated && control.ClientRectangle.Contains(At);

    /// <summary>What the panel says went wrong in it, also after it has been closed.</summary>
    public string? Fault => control.Fault;

    public static Point MiddleOf(RectangleF place) => Point.Round(new PointF(place.Left + place.Width / 2f, place.Top + place.Height / 2f));

    /// <summary>The middle of a dial, or a choice of a selector.</summary>
    public Point PlaceOf(ParamId id, int? choice = null)
    {
        var widget = control.Widgets.Single(widget => widget.Id == id);

        return MiddleOf(choice is { } index ? ((BarSelectorWidget)widget).SegmentBounds(index) : widget.HitBounds);
    }

    /// <summary>Goes there without a message.</summary>
    public Hand On(ParamId id, int? choice = null) => On(PlaceOf(id, choice));

    public Hand On(RectangleF place) => On(MiddleOf(place));

    public Hand On(Point place)
    {
        At = place;

        return this;
    }

    public void Press()
    {
        HoldsLeft = true;
        Send(LeftDown);
    }

    /// <summary>The second press of a double-click: Windows sends another message for it.</summary>
    public void PressAgain()
    {
        HoldsLeft = true;
        Send(LeftDownAgain);
    }

    public void Release()
    {
        HoldsLeft = false;
        Send(LeftUp);
    }

    public void PressRight()
    {
        HoldsRight = true;
        Send(RightDown);
    }

    public void ReleaseRight()
    {
        HoldsRight = false;
        Send(RightUp);
    }

    public void Click()
    {
        Press();
        Release();
    }

    public void DoubleClick()
    {
        Click();
        PressAgain();
        Release();
    }

    public void MoveTo(Point place)
    {
        At = place;
        Send(MouseMove);
    }

    /// <summary>Pixel by pixel; a negative way goes down.</summary>
    public void MoveUp(int pixels)
    {
        for (var i = 0; i < Math.Abs(pixels); i++)
            MoveTo(new Point(At.X, At.Y - Math.Sign(pixels)));
    }

    public void MoveRight(int pixels)
    {
        for (var i = 0; i < pixels; i++)
            MoveTo(new Point(At.X + 1, At.Y));
    }

    public void Drag(int pixelsUp)
    {
        Press();
        MoveUp(pixelsUp);
        Release();
    }

    /// <summary>Two presses so close together in time and place that Windows calls it a double-click.</summary>
    public void DragTwice(int pixelsUp, int thenPixelsUp)
    {
        var place = At;
        Drag(pixelsUp);
        At = place;
        PressAgain();
        MoveUp(thenPixelsUp);
        Release();
    }

    /// <summary>The button goes down in another window. The panel gets no message.</summary>
    public void PressesElsewhere()
    {
        HoldsLeft = true;
        SetKeyboardState(KeyState());
    }

    /// <summary>Another window takes the mouse, and the buttons come up over there.</summary>
    public void GoesElsewhere()
    {
        ReleaseCapture();
        LosesRelease();
    }

    /// <summary>The buttons come up, and the panel never hears of it.</summary>
    public void LosesRelease()
    {
        HoldsLeft = false;
        HoldsRight = false;
        SetKeyboardState(KeyState());
    }

    /// <summary>The pointer has left the panel's window.</summary>
    public void Leave() => SendMessage(panel, MouseLeave, 0, 0);

    /// <summary>120 is a notch; touchpads and fine wheels send less.</summary>
    public void Wheel(int delta)
    {
        if (!ReachesPanel)
            return;

        var place = control.PointToScreen(At);
        Send(MouseWheel, (nint)(short)delta << 16, Pack(place.X, place.Y));
    }

    public void Key(Keys key) => SendMessage(panel, KeyDown, (nint)key, 0);

    private void Send(int message) => Send(message, HoldsLeft ? LeftButton : 0, Pack(At.X, At.Y));

    private void Send(int message, nint wParam, nint lParam)
    {
        // Windows Forms takes the held buttons and keys from the thread's keyboard state, not from the message. What is
        // really pressed or let go at this machine gets into that state too: hence it is set before every message, and
        // looked at again after it. It is the hand's wherever the pointer is, also when it moved on inside a message.
        SetKeyboardState(KeyState());
        if (!ReachesPanel)
            return;

        SendMessage(panel, message, wParam, lParam);
        var keys = KeyState();
        if (WatchedKeys.Any(key => GetKeyState(key) < 0 != keys[key] >= 0x80))
            window.Disturb();
    }

    private byte[] KeyState()
    {
        var keys = new byte[256];
        keys[LeftButton] = (byte)(HoldsLeft ? 0x80 : 0);
        keys[RightButton] = (byte)(HoldsRight ? 0x80 : 0);
        keys[ShiftKey] = (byte)(Shift ? 0x80 : 0);

        return keys;
    }

    private static nint Pack(int x, int y) => y << 16 | x & 0xFFFF;

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial nint SendMessage(nint window, int message, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetKeyboardState(byte[] keys);

    [LibraryImport("user32.dll")]
    private static partial short GetKeyState(int key);

    [LibraryImport("user32.dll")]
    private static partial nint GetCapture();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReleaseCapture();
}
