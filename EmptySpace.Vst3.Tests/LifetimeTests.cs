using System.Runtime.InteropServices;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Tests;
using EmptySpace.Ui;
using EmptySpace.Vst3.Editor;

namespace EmptySpace.Vst3.Tests;

/// <summary>
/// What the plugin holds of its host, and for how long. The panel opens in a window of the host or not at all, and the
/// host is told which; it goes with the view. The host's component handler stays alive for as long as the controller may
/// call it.
/// </summary>
public partial class LifetimeTests
{
    private const nint MessageOnly = -3;
    private const uint ParentOnly = 1;

    /// <summary>How a thread and the windows it makes deal with the scale of a display, by Windows' own numbers.</summary>
    public enum DpiMode
    {
        AsItIs = 0,
        Unaware = -1,
        System = -2,
        PerMonitor = -4,
    }

    [Theory]
    [InlineData("HWND", true)]
    [InlineData("X11EmbedWindowID", false)]
    [InlineData("HIView", false)]
    [InlineData("NSView", false)]
    [InlineData("UIView", false)]
    [InlineData("WaylandSurfaceID", false)]
    [InlineData("anything", false)]
    public void The_Panel_Opens_In_The_One_Kind_Of_Window_It_Says_It_Can(string type, bool opens) => InWindow(window =>
    {
        using var controller = new NativeController();
        using var view = controller.CreateView();

        Assert.Equal(opens, view.Supports(type));
        Assert.Equal(opens, Attach(view, window.Handle, type));
    });

    /// <summary>A window's handle has 32 bits, and Windows ignores the rest: a host that hands one from a process to another may fill it up in its own way.</summary>
    [Fact]
    public void The_Upper_Half_Of_A_Handle_Does_Not_Count() => InWindow(window =>
    {
        using var controller = new NativeController();
        using var view = controller.CreateView();

        Assert.True(Attach(view, window.Handle | unchecked((nint)0xFFFFFFFF00000000)));
    });

    [Fact]
    public void Without_A_Window_No_Panel_Is_Left_On_The_Desktop() => InWindow(window =>
    {
        using var gone = new Form();
        var former = gone.Handle;
        gone.Dispose();
        using var controller = new NativeController();
        using var view = controller.CreateView();
        foreach (var parent in new[] { 0, former, 0x7FFFFFF0 })
            Assert.False(Attach(view, parent));

        Assert.True(Attach(view, window.Handle));
        Assert.Equal(NativeInstance.Ok, view.Removed());
        Assert.Equal(0, Panels());
    });

    /// <summary>Windows lets no window into one of another DPI mode. The user would see an empty plugin window, and the host would know nothing.</summary>
    [Theory]
    [InlineData(DpiMode.PerMonitor, DpiMode.Unaware)]
    [InlineData(DpiMode.PerMonitor, DpiMode.System)]
    [InlineData(DpiMode.System, DpiMode.Unaware)]
    [InlineData(DpiMode.Unaware, DpiMode.PerMonitor)]
    [InlineData(DpiMode.PerMonitor, DpiMode.PerMonitor)]
    public void The_Host_Is_Told_Whether_The_Panel_Is_In_Its_Window(DpiMode windowMode, DpiMode threadMode) => InWindow(window =>
    {
        using var controller = new NativeController();
        using var view = controller.CreateView();
        SetThreadDpiAwarenessContext((nint)threadMode);

        var opened = Attach(view, window.Handle);

        Assert.True(opened || windowMode != threadMode);
    }, windowMode);

    [Fact]
    public void A_View_That_Is_Let_Go_While_It_Is_Open_Takes_The_Panel_Along() => InWindow(window =>
    {
        using var controller = new NativeController();
        var view = controller.CreateView();
        Assert.True(Attach(view, window.Handle));

        Assert.Equal(0u, view.Release());

        Assert.Equal(0, Panels());
    });

    [Fact]
    public void A_Second_View_Opens_After_The_First_And_Each_Knows_Only_Its_Own_Panel() => InWindow(window =>
    {
        using var controller = new NativeController();
        using NativeView first = controller.CreateView(), second = controller.CreateView();
        Assert.True(Attach(first, window.Handle));
        Assert.True(Attach(second, window.Handle));
        Assert.Equal(2, PanelsIn(window.Handle));

        first.Removed();
        Assert.Equal(1, PanelsIn(window.Handle));
        second.Removed();
        Assert.Equal(0, Panels());
    });

    [Fact]
    public void The_Hosts_Handler_Is_Held_For_As_Long_As_It_May_Be_Called()
    {
        using NativeHandler first = new(), second = new();
        var controller = new NativeController();
        Assert.Equal((0, 0), References());

        controller.SetHandler(first);
        Assert.Equal((1, 0), References());
        controller.SetHandler(first);
        Assert.Equal((1, 0), References());
        controller.SetHandler(second);
        Assert.Equal((0, 1), References());
        controller.SetHandler(null);
        Assert.Equal((0, 0), References());

        controller.SetHandler(first);
        Assert.Equal(NativeInstance.Ok, controller.Terminate());
        Assert.Equal((0, 0), References());

        // Not every host terminates what it lets go.
        controller.SetHandler(second);
        Assert.Equal(0u, controller.Release());
        Assert.Equal((0, 0), References());

        (int, int) References() => (first.References, second.References);
    }

    [Fact]
    public void An_Edit_Reaches_The_Hosts_Handler_And_None_Comes_After_The_End()
    {
        using var host = new NativeHandler();
        var controller = new EmptySpaceController();
        using var native = new NativeController(controller);
        var parameters = new EditorParameters(controller);
        var id = PluginIdentity.ToVst3Id(ParamId.Mix);

        native.SetHandler(host);
        parameters.Set(ParamId.Mix, 0.25f);
        Assert.Equal([$"begin {id}", $"perform {id} 0.25", $"end {id}"], host.Calls);

        native.Terminate();
        parameters.Set(ParamId.Mix, 0.5f);
        Assert.Equal(3, host.Calls.Count);
    }

    /// <summary>Opens the panel. The answer has to be true to what is there, and a panel that did not open must not be anywhere.</summary>
    private static bool Attach(NativeView view, nint parent, string type = "HWND")
    {
        int inside = PanelsIn(parent), all = Panels();
        var opened = view.Attached(parent, type) == NativeInstance.Ok;

        Assert.Equal(opened ? inside + 1 : inside, PanelsIn(parent));
        Assert.Equal(opened ? all + 1 : all, Panels());

        return opened;
    }

    private static void InWindow(Action<Form> test, DpiMode mode = DpiMode.AsItIs) => Sta.Run(() =>
    {
        if (mode != DpiMode.AsItIs)
            SetThreadDpiAwarenessContext((nint)mode);

        using var window = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ClientSize = new Size(954, 430) };
        window.Show();
        test(window);
    });

    /// <summary>The panels of this thread, wherever they are: in a window, on the desktop, or where Windows Forms keeps controls without a parent.</summary>
    private static int Panels() => Below(0).Concat(Below(MessageOnly)).Count(IsPanel);

    private static int PanelsIn(nint window) => window == 0 ? 0 : Below(window).Count(child => IsPanel(child) && (int)GetAncestor(child, ParentOnly) == (int)window);

    private static bool IsPanel(nint window) => Control.FromHandle(window) is ReverbEditorControl;

    private static IEnumerable<nint> Below(nint parent)
    {
        for (var window = FindWindowEx(parent, 0, null, null); window != 0; window = FindWindowEx(parent, window, null, null))
        {
            if (GetWindowThreadProcessId(window, out _) != GetCurrentThreadId())
                continue;

            yield return window;
            foreach (var child in Below(window))
                yield return child;
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowEx(nint parent, nint after, string? className, string? title);

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint window, uint which);

    [LibraryImport("user32.dll")]
    private static partial nint SetThreadDpiAwarenessContext(nint context);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint process);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();
}
