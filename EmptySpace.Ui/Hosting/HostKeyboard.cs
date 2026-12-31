using System.Runtime.InteropServices;

namespace EmptySpace.Ui.Hosting;

/// <summary>
/// The keyboard in a host's window is the host's: its transport, its shortcuts, its typing keyboard. So a
/// click on the panel takes no focus. A host may still give it one, and the panel has to take it where
/// Windows sends the wheel only to the window that has it; every key that arrives then goes on to the
/// window around the panel. The character messages are dropped: the host's message loop makes its own
/// from the keys it is given.
/// </summary>
internal static partial class HostKeyboard
{
    private const int KeyDown = 0x0100;
    private const int KeyUp = 0x0101;
    private const int Character = 0x0102;
    private const int DeadCharacter = 0x0103;
    private const int SystemKeyDown = 0x0104;
    private const int SystemKeyUp = 0x0105;
    private const int SystemCharacter = 0x0106;
    private const int SystemDeadCharacter = 0x0107;
    private const int GetWheelRouting = 0x201C;
    private const int WheelToThePointer = 2;

    /// <summary>Whether Windows' "scroll inactive windows when hovering over them", which is on by default, is off.</summary>
    public static bool WheelNeedsFocus => SystemParametersInfo(GetWheelRouting, 0, out var routing, 0) && routing != WheelToThePointer;

    public static bool IsPressOf(Keys key, in Message m) => m.Msg == KeyDown && (Keys)m.WParam == key;

    /// <summary>True when the message was a key's and has been dealt with.</summary>
    public static bool PassOn(in Message m)
    {
        switch (m.Msg)
        {
            case KeyDown or KeyUp or SystemKeyDown or SystemKeyUp:
                if (GetParent(m.HWnd) is var parent and not 0)
                    PostMessage(parent, m.Msg, m.WParam, m.LParam);

                return true;
            case Character or DeadCharacter or SystemCharacter or SystemDeadCharacter:
                return true;
            default:
                return false;
        }
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetParent(nint window);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(nint window, int message, nint wParam, nint lParam);

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(int action, int parameter, out int value, int change);
}
