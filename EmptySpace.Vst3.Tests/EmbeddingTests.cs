using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Tests;
using EmptySpace.Ui;

namespace EmptySpace.Vst3.Tests;

/// <summary>
/// The panel in a host's window: with any two DPI modes, when the host destroys the window under it, and when what is
/// behind the panel fails. A panel that cannot open is an answer and not an exception, and one that is open goes on.
/// </summary>
public partial class EmbeddingTests
{
    private const int BeforeParentChangesScale = 0x02E2;
    private const int AfterParentChangesScale = 0x02E3;

    /// <summary>How a thread and the windows it makes deal with the scale of a display, by Windows' own numbers.</summary>
    public enum DpiMode
    {
        Unaware = -1,
        System = -2,
        PerMonitor = -3,
        PerMonitorV2 = -4,
    }

    /// <summary>Windows lets no window into one of another DPI mode, and a host need not call from a thread like its window.</summary>
    [Theory]
    [CombinatorialModes]
    public void The_Panel_Opens_Whatever_The_Dpi_Modes_Of_Window_And_Thread(DpiMode ofWindow, DpiMode ofThread) => HostWindow.Run(window =>
    {
        SetThreadDpiAwarenessContext((nint)ofThread);
        var before = GetThreadDpiAwarenessContext();
        var store = new PanelStore();
        var host = new StorePanel(store);

        Assert.True(host.Open(window.Handle));
        Assert.True(AreDpiAwarenessContextsEqual(before, GetThreadDpiAwarenessContext()));
        Assert.True(AreDpiAwarenessContextsEqual((nint)ofWindow, GetWindowDpiAwarenessContext(window.PanelHandle)));

        var hand = new Hand(window);
        hand.On(ParamId.Mix).Drag(10);
        Assert.Equal(EditLog.Edit((int)ParamId.Mix, 10), store.Log.Calls);

        // The window moves to a display of another scale. The panel does not scale, and says so in the host's words.
        SendMessage(window.PanelHandle, BeforeParentChangesScale, 0, 0);
        SendMessage(window.PanelHandle, AfterParentChangesScale, 0, 0);
        Assert.Equal(StorePanel.PanelSize, window.Panel.Size);

        host.Close();
        Assert.Equal(0, window.PanelHandle);
    }, (nint)ofWindow);

    /// <summary>Not every host closes the editor before it destroys the window.</summary>
    [Fact]
    public void Nothing_Goes_On_Behind_A_Window_That_The_Host_Has_Destroyed() => HostWindow.Run(window =>
    {
        var store = new PanelStore();
        var panel = OpenAndDestroy(store, window);
        Assert.Equal(EditLog.Edit((int)ParamId.Mix, 5), store.Log.Calls);

        var reads = store.Reads;
        Pump(100);
        Assert.Equal(reads, store.Reads);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(panel.IsAlive);
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference OpenAndDestroy(PanelStore store, HostWindow window)
    {
        Assert.True(new StorePanel(store).Open(window.Handle));
        var hand = new Hand(window);
        hand.On(ParamId.Mix).Press();   // in the middle of a drag
        hand.MoveUp(5);
        var panel = new WeakReference(window.Panel);
        DestroyWindow(window.PanelHandle);
        Assert.Equal(0, window.PanelHandle);

        return panel;
    }

    [Fact]
    public void A_Host_That_Has_Destroyed_The_Window_May_Still_Close_The_Editor_And_Open_It_Again() => HostWindow.Run(window =>
    {
        var store = new PanelStore();
        var host = new StorePanel(store);
        Assert.True(host.Open(window.Handle));
        DestroyWindow(window.PanelHandle);
        host.Close();
        Assert.True(host.Open(window.Handle));
        new Hand(window).On(ParamId.Mix).Drag(5);
        Assert.Equal(EditLog.Edit((int)ParamId.Mix, 5), store.Log.Calls);
        host.Close();
    });

    [Fact]
    public void A_Panel_Whose_Values_Fail_Does_Not_Open() => HostWindow.Run(window =>
    {
        var store = new PanelStore { OnRead = Fail };
        var host = new StorePanel(store);
        Assert.False(host.Open(window.Handle));
        Assert.Equal(0, window.PanelHandle);

        // Wherever in the opening it happens. In the end there are more good reads than the opening takes.
        var opened = false;
        for (var good = 1; !opened; good++)
        {
            var left = good;
            store.OnRead = () =>
            {
                if (left-- <= 0)
                    Fail();
            };
            opened = host.Open(window.Handle);
            Assert.Equal(left >= 0, opened);
            Assert.Equal(opened, window.PanelHandle != 0);
        }

        host.Close();
        Assert.Equal(0, window.PanelHandle);
    });

    /// <summary>A window that is about to go takes no other in. The panel that was made for it must not live on somewhere.</summary>
    [Fact]
    public void A_Panel_That_Does_Not_Get_Into_The_Window_Leaves_Nothing_Behind() => HostWindow.Run(_ =>
    {
        var store = new PanelStore();
        bool? opened = null;
        var dying = new DyingWindow(handle => opened = new StorePanel(store).Open(handle));
        dying.CreateHandle(new CreateParams());
        dying.DestroyHandle();
        Assert.Equal(false, opened);
        Assert.NotEqual(0, store.Reads);

        var reads = store.Reads;
        Pump(100);
        Assert.Equal(reads, store.Reads);
    });

    /// <summary>A host's window that opens the editor when it is too late.</summary>
    private sealed class DyingWindow(Action<nint> open) : NativeWindow
    {
        private const int LastMessage = 0x0082;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == LastMessage)
                open(m.HWnd);

            base.WndProc(ref m);
        }
    }

    private static void Fail() => throw new InvalidOperationException("The values are gone.");

    /// <summary>A failure in a paint, a poll or a click: no window of .NET's own over the host, no red cross instead of the panel, and an end for every edit.</summary>
    [Fact]
    public void An_Open_Panel_Lives_Through_Failures_And_Says_So() => HostWindow.Run(window =>
    {
        var store = new PanelStore();
        var host = new StorePanel(store);
        Assert.True(host.Open(window.Handle));
        var hand = new Hand(window);
        var before = window.Picture();
        Assert.Null(hand.Fault);

        store.OnRead = Fail;
        Assert.Equal(1, Paints());
        Assert.Equal(0, Paints());   // or it would paint without end
        Pump(100);
        hand.On(ParamId.Mix).Drag(5);
        hand.On(ParamId.Mix).Wheel(120);
        hand.On(window.Panel.PresetBar!.NextBounds).Click();
        Assert.Equal("The values are gone.", hand.Fault);
        Assert.True(store.Log.IsClosed);
        Assert.Empty(store.Log.Faults);

        store.OnRead = null;
        store.Log.Calls.Clear();
        Assert.NotEqual(before, window.Picture());   // it says what happened
        hand.On(ParamId.Mix).Drag(5);
        Assert.Equal(EditLog.Edit((int)ParamId.Mix, 5), store.Log.Calls);
        host.Close();

        // How many more a paint asks for.
        int Paints()
        {
            var asked = 0;
            InvalidateEventHandler count = (_, _) => asked++;
            window.Panel.Invalidated += count;
            window.Picture();
            window.Panel.Invalidated -= count;

            return asked;
        }
    });

    /// <summary>A drag that has failed is over at once, or every further move would fail as well.</summary>
    [Fact]
    public void A_Drag_That_Fails_Does_Not_Wait_For_The_Button_To_End() => HostWindow.Run(window =>
    {
        var store = new PanelStore();
        var host = new StorePanel(store);
        Assert.True(host.Open(window.Handle));
        var hand = new Hand(window);
        store.Log.During = call =>
        {
            if (call == "perform")
                Fail();
        };

        hand.On(ParamId.Mix).Press();
        hand.MoveUp(5);
        Assert.Equal(EditLog.Edit((int)ParamId.Mix), store.Log.Calls);
        hand.Release();
        Assert.Equal(EditLog.Edit((int)ParamId.Mix), store.Log.Calls);
        host.Close();
    });

    [Theory]
    [InlineData("begin")]
    [InlineData("perform")]
    [InlineData("end")]
    [InlineData("start group")]
    [InlineData("finish group")]
    public void A_Host_That_Fails_Inside_A_Call_Gets_An_End_For_Every_Edit(string failing) => HostWindow.Run(window =>
    {
        var store = new PanelStore();
        var host = new StorePanel(store);
        Assert.True(host.Open(window.Handle));
        var hand = new Hand(window);
        store.Log.During = call =>
        {
            if (call == failing)
                Fail();
        };

        hand.On(ParamId.Mix).Drag(5);
        hand.On(ParamId.Mix).DoubleClick();
        hand.On(ParamId.Mode, 1).Click();
        hand.On(ParamId.Size).Wheel(120);
        window.Panel.Poll(Environment.TickCount64 + 1000);
        hand.On(window.Panel.PresetBar!.NextBounds).Click();
        Assert.True(store.Log.IsClosed);
        Assert.Empty(store.Log.Faults);
        Assert.Equal("The values are gone.", hand.Fault);

        store.Log.During = null;
        store.Log.Calls.Clear();
        store[ParamId.Mix] = 0.5f;
        hand.On(ParamId.Mix).Drag(5);
        Assert.Equal(EditLog.Edit((int)ParamId.Mix, 5), store.Log.Calls);

        // Also in the last call of all.
        store.Log.During = _ => Fail();
        hand.On(ParamId.Mix).Press();
        host.Close();
        Assert.True(store.Log.IsClosed);
    });

    /// <summary>What automation moves is to look smooth: Windows' timers go in steps of 15.6 ms, and one more step would be 21 pictures a second.</summary>
    [Fact]
    public void The_Panel_Looks_At_The_Values_Thirty_Times_A_Second() => HostWindow.Run(window =>
    {
        var store = new PanelStore();
        var host = new StorePanel(store);
        Assert.True(host.Open(window.Handle));
        var before = store.Reads;
        window.Panel.Poll(Environment.TickCount64);
        var readsPerPoll = store.Reads - before;

        // A machine that is busy with other things gets a second and a third try.
        var most = 0.0;
        for (var i = 0; i < 5 && most < 28; i++)
        {
            before = store.Reads;
            var start = Environment.TickCount64;
            Pump(500);
            most = Math.Max(most, (store.Reads - before) * 1000.0 / readsPerPoll / (Environment.TickCount64 - start));
        }

        Assert.InRange(most, 28, 36);
        host.Close();
    });

    private static void Pump(int milliseconds)
    {
        for (var end = Environment.TickCount64 + milliseconds; Environment.TickCount64 < end; Thread.Sleep(1))
            Application.DoEvents();
    }

    /// <summary>Every DPI mode with every other.</summary>
    private sealed class CombinatorialModesAttribute : Xunit.Sdk.DataAttribute
    {
        public override IEnumerable<object[]> GetData(System.Reflection.MethodInfo testMethod) =>
            from window in Enum.GetValues<DpiMode>()
            from thread in Enum.GetValues<DpiMode>()
            select new object[] { window, thread };
    }

    [LibraryImport("user32.dll")]
    private static partial nint SetThreadDpiAwarenessContext(nint context);

    [LibraryImport("user32.dll")]
    private static partial nint GetThreadDpiAwarenessContext();

    [LibraryImport("user32.dll")]
    private static partial nint GetWindowDpiAwarenessContext(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AreDpiAwarenessContextsEqual(nint one, nint other);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial nint SendMessage(nint window, int message, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint window);
}
