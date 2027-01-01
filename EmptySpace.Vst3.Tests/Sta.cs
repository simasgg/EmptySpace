using System.ComponentModel;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace EmptySpace.Tests;

/// <summary>
/// A thread like a host's UI thread, on a desktop of its own: nobody sees its windows, and the mouse and the keyboard of
/// whoever works at this machine do not get to them. The VST2's tests use it as well.
/// </summary>
internal static partial class Sta
{
    private const uint AllAccess = 0x10000000;

    // For all tests of this process, and gone with it. 0 where Windows gives none: they run on the desktop that is there.
    private static readonly nint Desktop = CreateDesktop($"EmptySpace tests {Environment.ProcessId}", 0, 0, 0, AllAccess, 0);

    /// <summary>
    /// COM gives the first STA thread of a process a window, and with a window no thread can go to another desktop. So one
    /// thread that does nothing else keeps it.
    /// </summary>
    static Sta()
    {
        var ready = new ManualResetEventSlim();
        var first = new Thread(() =>
        {
            ready.Set();

            // For ever, and COM gets its answers meanwhile.
            Thread.CurrentThread.Join();
        })
        {
            IsBackground = true
        };
        first.SetApartmentState(ApartmentState.STA);
        first.Start();
        ready.Wait();
    }

    public static void Run(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (Desktop != 0 && !SetThreadDesktop(Desktop))
                    throw new Win32Exception();

                // On a desktop without other programs Windows looks for its text input for 2 s each time a window gets active.
                ImmDisableIME(0);
                action();
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }

    [LibraryImport("user32.dll", EntryPoint = "CreateDesktopW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateDesktop(string name, nint device, nint mode, int flags, uint access, nint security);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetThreadDesktop(nint desktop);

    [LibraryImport("imm32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ImmDisableIME(uint thread);
}
