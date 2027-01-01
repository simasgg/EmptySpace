using System.Drawing.Imaging;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using EmptySpace.Ui;

namespace EmptySpace.Tests;

/// <summary>
/// A window of the host's with room for the panel, and a thread like a host's UI thread to run a test on (<see cref="Sta"/>).
/// It stands far outside the desktop and takes no focus: where the tests have no desktop of their own, somebody may be at
/// work. The VST2's tests use it as well.
/// </summary>
internal sealed partial class HostWindow : Form
{
    private const int Child = 5;
    private const int FirstKeyMessage = 0x0100;
    private const int LastKeyMessage = 0x0108;
    private const int WheelMessage = 0x020A;
    private const int Attempts = 20;

    private const int Columns = 28;
    private const int Rows = 40;

    /// <summary>
    /// Windows Forms raises a double-click only in the window that is on top where it happens. Tests run side by side, so each
    /// window has a place of its own, in a row that another run on this machine hardly ever has as well.
    /// </summary>
    private static readonly bool[] TakenColumns = new bool[Columns];

    private int column = TakeColumn();

    public HostWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(-4000 - column * 1000, -4000 - Environment.ProcessId / 4 % Rows * 500);
        ClientSize = new Size(ReverbEditorControl.EditorWidth, ReverbEditorControl.EditorHeight);
    }

    protected override bool ShowWithoutActivation => true;

    private static int TakeColumn()
    {
        lock (TakenColumns)
        {
            var first = Environment.ProcessId / 4 / Rows % Columns;
            var free = Enumerable.Range(first, Columns).Select(i => i % Columns).First(i => !TakenColumns[i]);
            TakenColumns[free] = true;

            return free;
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        lock (TakenColumns)
        {
            if (column >= 0)
                TakenColumns[column] = false;

            column = -1;
        }
    }

    /// <summary>The window the plugin put into this one, or 0.</summary>
    public nint PanelHandle => GetWindow(Handle, Child);

    public ReverbEditorControl Panel => Assert.IsType<ReverbEditorControl>(FromHandle(PanelHandle));

    /// <summary>How often the wheel has turned this window.</summary>
    public int WheelTurns { get; private set; }

    /// <summary>
    /// Whether somebody clicked or pressed Shift at this machine meanwhile: what the test found then says nothing. It cannot
    /// happen on a desktop of the tests' own.
    /// </summary>
    public bool WasDisturbed { get; private set; }

    public void Disturb() => WasDisturbed = true;

    /// <summary>
    /// Runs a test on a thread of its own, with the window on the screen; once more if somebody disturbed it. An exception that
    /// gets out of the panel fails the test: in a host it would open .NET's own error window.
    /// </summary>
    /// <param name="dpiMode">How the window deals with the scale of a display, by Windows' own number; 0 is as the process does.</param>
    public static void Run(Action<HostWindow> test, nint dpiMode = 0)
    {
        var disturbed = true;
        for (var i = 0; i < Attempts && disturbed; i++)
        {
            var failure = RunOnce(test, dpiMode, out disturbed);
            if (!disturbed)
                failure?.Throw();
        }

        Assert.False(disturbed, "Somebody at this machine was faster every time.");
    }

    private static ExceptionDispatchInfo? RunOnce(Action<HostWindow> test, nint dpiMode, out bool disturbed)
    {
        ExceptionDispatchInfo? failure = null;
        var wasDisturbed = false;
        Sta.Run(() =>
        {
            Application.ThreadException += (_, e) => failure ??= ExceptionDispatchInfo.Capture(e.Exception);
            if (dpiMode != 0)
                SetThreadDpiAwarenessContext(dpiMode);

            using var window = new HostWindow();
            try
            {
                window.Show();
                test(window);
            }
            catch (Exception ex)
            {
                failure ??= ExceptionDispatchInfo.Capture(ex);
            }

            wasDisturbed = window.WasDisturbed;
        });
        disturbed = wasDisturbed;

        return failure;
    }

    /// <summary>What the panel looks like if all of it is painted now.</summary>
    public int[] Picture()
    {
        using var bitmap = new Bitmap(Panel.Width, Panel.Height);
        Panel.DrawToBitmap(bitmap, Panel.ClientRectangle);
        var data = bitmap.LockBits(Panel.ClientRectangle, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        var pixels = new int[data.Width * data.Height];
        Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        bitmap.UnlockBits(data);
        Assert.True(pixels.Distinct().Count() > 100, "There is nothing to see in the picture.");

        return pixels;
    }

    /// <summary>
    /// The pixels that <paramref name="action"/> changes. The panel has Windows paint again only what it takes for changed: a
    /// pixel elsewhere would stay on the screen as it was.
    /// </summary>
    public int Changes(Action action)
    {
        var panel = Panel;
        var before = Picture();
        using var painted = new Region(Rectangle.Empty);
        InvalidateEventHandler note = (_, e) => painted.Union(e.InvalidRect);
        panel.Invalidated += note;
        action();
        panel.Invalidated -= note;
        if (!panel.IsHandleCreated)
            return 0;   // it has gone, and its picture with it

        var after = Picture();
        var changed = Enumerable.Range(0, before.Length).Where(i => before[i] != after[i]).Select(i => new Point(i % panel.Width, i / panel.Width)).ToList();
        Assert.All(changed.Where(point => !painted.IsVisible(point)).Take(1), point => Assert.Fail($"The panel still shows at {point} what was there before."));

        return changed.Count;
    }

    /// <summary>The key messages that wait for this window. Its message loop does not get to see them, and makes no characters of them.</summary>
    public List<int> TakeKeys()
    {
        List<int> keys = [];
        while (PeekMessage(out var message, Handle, FirstKeyMessage, LastKeyMessage, 1))
            keys.Add((int)message.Message);

        return keys;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WheelMessage)
            WheelTurns++;

        base.WndProc(ref m);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct WaitingMessage(nint Window, uint Message, nint WParam, nint LParam, uint Time, int X, int Y, uint Private);

    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PeekMessage(out WaitingMessage message, nint window, uint first, uint last, uint remove);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint window, int which);

    [LibraryImport("user32.dll")]
    private static partial nint SetThreadDpiAwarenessContext(nint context);
}
