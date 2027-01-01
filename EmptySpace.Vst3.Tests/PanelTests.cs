using System.Runtime.InteropServices;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Tests;
using EmptySpace.Ui;
using EmptySpace.Ui.Hosting;

namespace EmptySpace.Vst3.Tests;

/// <summary>
/// The panel over a store of values, driven with the messages a mouse makes. A gesture is one edit whatever comes in
/// between: the mouse goes elsewhere, another button is pressed, the host runs its message loop inside a call. The
/// wheel, the keyboard and everything that fails stay where they belong.
/// </summary>
public partial class PanelTests
{
    private const int KeyDown = 0x0100;
    private const int KeyUp = 0x0101;
    private const int Character = 0x0102;
    private const int AltKeyDown = 0x0104;
    private const int AltKeyUp = 0x0105;
    private const int Notch = 120;

    /// <summary>Beside everything that can be clicked or turned.</summary>
    private static readonly Point BlankPanel = new(800, 385);

    private static readonly ParamId[] Knobs = [.. ParameterTable.All.Where(info => info.Kind == ParamKind.Continuous).Select(info => info.Id)];

    /// <summary>What a host, or a user in it, can do while the panel waits for a call to come back.</summary>
    public enum Meanwhile
    {
        LetGo,
        LetGoAndPressAgain,
        LetGoAndDoubleClickAnother,
        MoveOn,
        PressAnotherButton,
        TurnTheWheel,
        TakeTheMouse,
        RunTheTimers,
        CloseTheEditor,
        DestroyTheWindow,
    }

    public enum Gesture
    {
        Drag,
        DoubleClick,
        Wheel,
        Choice,
        PresetArrow,
        PresetRow,
    }

    private static string[] Edit(ParamId id, int performs) => EditLog.Edit((int)id, performs);

    /// <summary>What the panel's timer does once the wheel has rested.</summary>
    private static void Rest(HostWindow window) => window.Panel.Poll(Environment.TickCount64 + 1000);

    [Fact]
    public void Every_Knob_Turns_In_One_Edit_And_By_Its_Own_Parameter_Alone() => StorePanel.Run((store, _, hand) =>
    {
        foreach (var id in Knobs)
        {
            var before = store.Values;
            store.Log.Calls.Clear();
            var up = store[id] < 0.8f;

            hand.On(id).Drag(up ? 30 : -30);

            Assert.Equal(Edit(id, 30), store.Log.Calls);
            Assert.Equal(ParameterTable.Get(id).ToNormalized(before[(int)id]) + (up ? 0.15f : -0.15f), store[id], 1e-5f);
            before[(int)id] = store.Values[(int)id];
            Assert.Equal(before, store.Values);
        }
    });

    [Fact]
    public void A_Drag_Ends_When_The_Mouse_Goes_Elsewhere() => StorePanel.Run((store, _, hand) =>
    {
        hand.On(ParamId.Mix).Press();
        hand.MoveUp(10);
        hand.GoesElsewhere();   // to a message box, for one
        Assert.Equal(Edit(ParamId.Mix, 10), store.Log.Calls);

        hand.MoveUp(10);
        Assert.Equal(12, store.Log.Calls.Count);

        hand.On(ParamId.Mix).Drag(10);
        Assert.Equal([.. Edit(ParamId.Mix, 10), .. Edit(ParamId.Mix, 10)], store.Log.Calls);
        Assert.Equal(0.4f, store[ParamId.Mix], 1e-5f);
    });

    [Fact]
    public void Another_Button_Ends_A_Drag() => StorePanel.Run((store, _, hand) =>
    {
        hand.On(ParamId.Mix).Press();
        hand.MoveUp(10);
        hand.PressRight();
        Assert.Equal(Edit(ParamId.Mix, 10), store.Log.Calls);

        hand.MoveUp(10);
        hand.ReleaseRight();
        hand.MoveUp(10);
        hand.Release();
        Assert.Equal(12, store.Log.Calls.Count);
    });

    /// <summary>A host may look at the messages first and keep the release to itself.</summary>
    [Fact]
    public void A_Move_Without_The_Button_Ends_A_Drag_Whose_Release_Never_Came() => StorePanel.Run((store, _, hand) =>
    {
        hand.On(ParamId.Mix).Press();
        hand.MoveUp(10);
        hand.LosesRelease();
        hand.MoveUp(10);

        Assert.Equal(Edit(ParamId.Mix, 10), store.Log.Calls);
    });

    [Fact]
    public void A_Press_Ends_A_Drag_Whose_Release_Never_Came() => StorePanel.Run((store, _, hand) =>
    {
        hand.On(ParamId.Mix).Press();
        hand.MoveUp(10);
        hand.LosesRelease();
        hand.On(ParamId.Size).Drag(10);

        Assert.Equal([.. Edit(ParamId.Mix, 10), .. Edit(ParamId.Size, 10)], store.Log.Calls);
    });

    /// <summary>The turn of the wheel is still an edit when the press comes, and the button is up again before the host is back from its end.</summary>
    [Fact]
    public void A_Press_That_Is_Over_Before_The_Host_Is_Back_Is_No_Edit() => StorePanel.Run((store, _, hand) =>
    {
        hand.On(ParamId.Mix).Wheel(Notch);
        store.Log.During = _ =>
        {
            store.Log.During = null;
            hand.Release();
        };
        hand.On(ParamId.Size).Press();

        Assert.Equal(Edit(ParamId.Mix, 1), store.Log.Calls);
    });

    [Fact]
    public void The_Wheel_Does_Nothing_While_A_Knob_Is_Held() => StorePanel.Run((store, window, hand) =>
    {
        hand.On(ParamId.PreDelay).Press();
        hand.MoveUp(10);
        hand.Wheel(Notch);
        hand.MoveUp(110);   // over MIX now
        hand.Wheel(Notch);
        hand.Release();

        Assert.Equal(Edit(ParamId.PreDelay, 120), store.Log.Calls);
        Assert.Equal(0.3f, store[ParamId.Mix], 1e-6f);
        Assert.Equal(0, window.WheelTurns);
    });

    [Fact]
    public void A_Turn_Of_The_Wheel_Is_One_Edit() => StorePanel.Run((store, window, hand) =>
    {
        hand.On(ParamId.Mix);
        for (var i = 0; i < 10; i++)
        {
            hand.Wheel(Notch);
            window.Panel.Poll(Environment.TickCount64);
        }

        Assert.Equal(Edit(ParamId.Mix, 10)[..^1], store.Log.Calls);
        Rest(window);
        Assert.Equal(Edit(ParamId.Mix, 10), store.Log.Calls);
        Assert.Equal(0.5f, store[ParamId.Mix], 1e-5f);
    });

    [Fact]
    public void The_Next_Gesture_Ends_A_Turn_Of_The_Wheel() => StorePanel.Run((store, _, hand) =>
    {
        hand.On(ParamId.Mix).Wheel(Notch);
        hand.On(ParamId.Size).Wheel(Notch);
        hand.On(ParamId.Size).Drag(1);
        hand.On(ParamId.Mix).Wheel(Notch);
        hand.On(BlankPanel).Click();

        Assert.Equal([.. Edit(ParamId.Mix, 1), .. Edit(ParamId.Size, 1), .. Edit(ParamId.Size, 1), .. Edit(ParamId.Mix, 1)], store.Log.Calls);
    });

    /// <summary>A notch is 2 %, and half a percent with Shift; a touchpad or a fine wheel sends it in parts.</summary>
    [Theory]
    [InlineData(120, 1, false, 0.02f)]
    [InlineData(-120, 2, false, -0.04f)]
    [InlineData(40, 3, false, 0.02f)]
    [InlineData(30, 8, false, 0.04f)]
    [InlineData(1, 120, false, 0.02f)]
    [InlineData(-60, 4, false, -0.04f)]
    [InlineData(180, 2, false, 0.06f)]
    [InlineData(120, 4, true, 0.02f)]
    [InlineData(30, 8, true, 0.01f)]
    public void The_Wheel_Turns_A_Knob_As_Far_As_It_Went_Itself(int delta, int times, bool shift, float way) => StorePanel.Run((store, window, hand) =>
    {
        hand.Shift = shift;
        hand.On(ParamId.Size);
        for (var i = 0; i < times; i++)
            hand.Wheel(delta);

        Rest(window);
        Assert.Equal(Edit(ParamId.Size, times), store.Log.Calls);
        Assert.Equal(0.5f + way, store[ParamId.Size], 1e-5f);
    });

    /// <summary>Windows offers a turn of the wheel to the window around the panel, too, which scrolls then, unless the panel says that it took it.</summary>
    [Fact]
    public void The_Hosts_Window_Gets_The_Wheel_Only_Where_No_Knob_Takes_It() => StorePanel.Run((store, window, hand) =>
    {
        Assert.False(ReachesHost(hand.On(ParamId.Mix), Notch));
        Assert.False(ReachesHost(hand.On(ParamId.Width), Notch));   // at 100 %, so it stays where it is
        Assert.True(ReachesHost(hand.On(ParamId.Mode, 1), Notch));
        Assert.True(ReachesHost(hand.On(BlankPanel), Notch));

        Assert.False(ReachesHost(hand.On(ParamId.ModRate), Notch));
        store[ParamId.Mode] = 1f;
        Assert.True(ReachesHost(hand.On(ParamId.ModRate), Notch));

        hand.On(window.Panel.PresetBar!.NameBounds).Click();
        Assert.False(ReachesHost(hand.On(ParamId.Mix), Notch));
        Rest(window);
        Assert.Equal([.. Edit(ParamId.Mix, 1), .. Edit(ParamId.ModRate, 1)], store.Log.Calls);

        bool ReachesHost(Hand place, int delta)
        {
            var before = window.WheelTurns;
            place.Wheel(delta);

            return window.WheelTurns > before;
        }
    });

    [Theory]
    [InlineData(ParamId.Mode)]
    [InlineData(ParamId.ModShape)]
    [InlineData(ParamId.Freeze)]
    public void Only_A_Click_On_Another_Choice_Is_An_Edit(ParamId id) => StorePanel.Run((store, window, hand) =>
    {
        var selector = window.Panel.Widgets.OfType<BarSelectorWidget>().Single(widget => widget.Id == id);
        var caption = Point.Round(selector.HitBounds.Location) + new Size(5, 13);
        hand.On(caption).Click();
        hand.On(id, 0).DoubleClick();
        Assert.Empty(store.Log.Calls);

        hand.On(id, 1).DoubleClick();
        hand.On(caption).Click();
        Assert.Equal(Edit(id, 1), store.Log.Calls);
        Assert.Equal(1f, store[id]);

        hand.On(id, 0).DoubleClick();
        Assert.Equal([.. Edit(id, 1), .. Edit(id, 1)], store.Log.Calls);
        Assert.Equal(0f, store[id]);

        // The second click of a double-click may be the first one on the next choice.
        var border = Point.Round(selector.SegmentBounds(1).Location) + new Size(0, 13);
        hand.On(border - new Size(2, 0)).Click();
        hand.On(border + new Size(2, 0)).PressAgain();
        hand.Release();
        Assert.Equal([.. Edit(id, 1), .. Edit(id, 1), .. Edit(id, 1)], store.Log.Calls);
        Assert.Equal(1f, store[id]);
    });

    [VisibleFact]
    public void A_Double_Click_Puts_A_Knob_Back_To_Its_Default() => StorePanel.Run((store, _, hand) =>
    {
        foreach (var id in Knobs)
        {
            store[id] = 0.4f;
            hand.On(id).DoubleClick();
            Assert.Equal(ParameterTable.Get(id).Default, store.Values[(int)id]);
        }
    });

    /// <summary>The panel looks at the values thirty times a second. A gesture may begin in between.</summary>
    [Fact]
    public void A_Gesture_Starts_From_What_The_Host_Has_Set_Last() => StorePanel.Run((store, _, hand) =>
    {
        store[ParamId.Mix] = 0.9f;
        hand.On(ParamId.Mix).Drag(1);
        Assert.Equal(0.905f, store[ParamId.Mix], 1e-5f);

        store[ParamId.Mix] = 0.2f;
        hand.On(ParamId.Mix).Wheel(Notch);
        Assert.Equal(0.22f, store[ParamId.Mix], 1e-5f);

        // Also in the middle of a turn.
        store[ParamId.Mix] = 0.6f;
        hand.Wheel(Notch);
        Assert.Equal(0.62f, store[ParamId.Mix], 1e-5f);

        store[ParamId.Mode] = 1f;
        hand.On(ParamId.Mode, 0).Click();
        Assert.Equal(0f, store[ParamId.Mode]);
    });

    [Fact]
    public void A_Knob_Turns_Back_With_The_First_Pixel() => StorePanel.Run((store, _, hand) =>
    {
        hand.On(ParamId.Size).Press();
        hand.MoveUp(150);
        Assert.Equal(1f, store[ParamId.Size]);
        hand.MoveUp(-1);
        Assert.Equal(0.995f, store[ParamId.Size], 1e-5f);

        hand.MoveUp(-300);
        Assert.Equal(0f, store[ParamId.Size]);
        hand.Shift = true;
        hand.MoveUp(1);
        Assert.Equal(0.00125f, store[ParamId.Size], 1e-5f);
        hand.Release();
    });

    /// <summary>Windows sends such moves, too. A typed 7.5 ms, for one, is not what the knob's place comes to, in the last bit.</summary>
    [Fact]
    public void A_Move_To_The_Same_Place_Changes_Nothing() => StorePanel.Run((store, _, hand) =>
    {
        store.Put(ParamId.PreDelay, 7.5f);
        hand.On(ParamId.PreDelay).Press();
        hand.MoveTo(hand.At);
        hand.Release();

        Assert.Equal(Edit(ParamId.PreDelay, 0), store.Log.Calls);
    });

    [Fact]
    public void A_Knob_That_The_Engine_Takes_Away_Is_Let_Go_And_Looks_It() => StorePanel.Run((store, window, hand) =>
    {
        hand.On(ParamId.ModRate).Press();
        hand.MoveUp(5);
        Assert.NotEqual(0, window.Changes(() =>
        {
            store[ParamId.Mode] = 1f;
            window.Panel.Poll(Environment.TickCount64);
        }));
        Assert.Equal(Edit(ParamId.ModRate, 5), store.Log.Calls);

        hand.MoveUp(5);
        hand.Release();
        store[ParamId.Mode] = 0f;
        hand.On(ParamId.ModRate).Wheel(Notch);
        store[ParamId.Mode] = 1f;
        window.Panel.Poll(Environment.TickCount64);
        Assert.Equal([.. Edit(ParamId.ModRate, 5), .. Edit(ParamId.ModRate, 1)], store.Log.Calls);

        // Also when the hand is faster than the panel looks.
        store[ParamId.Mode] = 0f;
        hand.On(ParamId.ModRate).Press();
        hand.MoveUp(5);
        store[ParamId.Mode] = 1f;
        hand.MoveUp(5);
        Assert.Equal([.. Edit(ParamId.ModRate, 5), .. Edit(ParamId.ModRate, 1), .. Edit(ParamId.ModRate, 5)], store.Log.Calls);
        hand.Release();
    });

    [Fact]
    public void A_Knob_Looks_Held_Only_While_It_Is() => StorePanel.Run((_, window, hand) =>
    {
        var before = window.Picture();
        Assert.NotEqual(0, window.Changes(hand.On(ParamId.Mix).Press));
        Assert.NotEqual(0, window.Changes(hand.GoesElsewhere));
        Assert.Equal(before, window.Picture());

        Assert.NotEqual(0, window.Changes(hand.On(ParamId.Mix).Press));
        Assert.NotEqual(0, window.Changes(hand.PressRight));
        Assert.Equal(before, window.Picture());
        hand.ReleaseRight();
        hand.Release();
    });

    /// <summary>
    /// A host may run its message loop inside any call the panel makes, show a box there, or close the editor. What comes in then must
    /// neither break the panel nor the order of the edits, and the panel works as ever afterwards.
    /// </summary>
    [Theory]
    [InlineData(Gesture.Drag)]
    [InlineData(Gesture.DoubleClick)]
    [InlineData(Gesture.Wheel)]
    [InlineData(Gesture.Choice)]
    [InlineData(Gesture.PresetArrow)]
    [InlineData(Gesture.PresetRow)]
    public void Whatever_Comes_In_While_The_Host_Is_Inside_A_Call_The_Edits_Stay_In_Order(Gesture gesture)
    {
        foreach (var call in new[] { "begin", "perform", "end", "start group", "finish group" })
            foreach (var meanwhile in Enum.GetValues<Meanwhile>())
                HostWindow.Run(window =>
                {
                    var inGroup = gesture is Gesture.PresetArrow or Gesture.PresetRow;
                    if (call.EndsWith("group") && !inGroup)
                        return;

                    var store = new PanelStore();
                    var host = new StorePanel(store);
                    Assert.True(host.Open(window.Handle));
                    var hand = new Hand(window);
                    var acted = false;
                    store.Log.During = heard =>
                    {
                        if (acted || heard != call)
                            return;

                        acted = true;
                        Act(meanwhile, hand, window, host);
                    };

                    Make(gesture, hand, window);

                    Assert.True(acted);
                    Assert.Empty(store.Log.Faults);
                    if (window.PanelHandle != 0)
                    {
                        Rest(window);
                        Assert.True(store.Log.IsClosed, $"{call}, {meanwhile}: {string.Join(", ", store.Log.Calls)}");

                        store.Log.Calls.Clear();
                        store[ParamId.Size] = 0.5f;
                        hand.On(ParamId.Size).Drag(5);
                        Assert.Equal(Edit(ParamId.Size, 5), store.Log.Calls);
                        host.Close();
                    }

                    Assert.True(store.Log.IsClosed, $"{call}, {meanwhile}: {string.Join(", ", store.Log.Calls)}");
                    Assert.Empty(store.Log.Faults);

                    // A preset that was picked is there as a whole, whatever happened meanwhile.
                    if (inGroup)
                        Assert.Equal(1, store.Log.Calls.Count(heard => heard == "finish group") + (store.Log.Calls.Contains("start group") ? 0 : 1));
                });
    }

    private static void Make(Gesture gesture, Hand hand, HostWindow window)
    {
        switch (gesture)
        {
            case Gesture.Drag:
                hand.On(ParamId.Mix).Press();
                hand.MoveUp(5);
                hand.Release();
                break;
            case Gesture.DoubleClick:
                hand.On(ParamId.Mix).Click();
                hand.MoveUp(1);
                hand.PressAgain();
                hand.MoveUp(1);
                hand.Release();
                break;
            case Gesture.Wheel:
                hand.On(ParamId.Mix).Wheel(Notch);
                hand.Wheel(Notch);
                if (window.PanelHandle != 0)
                    Rest(window);

                break;
            case Gesture.Choice:
                hand.On(ParamId.Mode, 1).Click();
                break;
            case Gesture.PresetArrow:
                hand.On(window.Panel.PresetBar!.NextBounds).Click();
                break;
            case Gesture.PresetRow:
                hand.On(window.Panel.PresetBar!.NameBounds).Click();
                hand.On(window.Panel.PresetBar!.RowBounds(2)).Click();
                break;
        }
    }

    private static void Act(Meanwhile meanwhile, Hand hand, HostWindow window, StorePanel host)
    {
        switch (meanwhile)
        {
            case Meanwhile.LetGo:
                hand.Release();
                break;
            case Meanwhile.LetGoAndPressAgain:
                hand.Release();
                hand.PressAgain();
                hand.MoveUp(3);
                break;
            case Meanwhile.LetGoAndDoubleClickAnother:
                hand.Release();
                hand.On(ParamId.PreDelay).DoubleClick();
                break;
            case Meanwhile.MoveOn:
                hand.MoveUp(3);
                break;
            case Meanwhile.PressAnotherButton:
                hand.PressRight();
                hand.ReleaseRight();
                break;
            case Meanwhile.TurnTheWheel:
                hand.Wheel(Notch);
                break;
            case Meanwhile.TakeTheMouse:
                hand.GoesElsewhere();
                break;
            case Meanwhile.RunTheTimers:
                Rest(window);
                Application.DoEvents();
                break;
            case Meanwhile.CloseTheEditor:
                host.Close();
                break;
            case Meanwhile.DestroyTheWindow:
                DestroyWindow(window.PanelHandle);
                break;
        }
    }

    [Fact]
    public void A_Click_Leaves_The_Keyboard_With_The_Host() => StorePanel.Run((_, window, hand) =>
    {
        Assert.Equal(HostKeyboard.WheelNeedsFocus, window.Panel.TakesFocus);
        window.Panel.TakesFocus = false;
        SetFocus(window.Handle);

        hand.On(ParamId.Mix).Drag(5);
        hand.On(ParamId.Mode, 1).Click();
        hand.On(window.Panel.PresetBar!.NameBounds).Click();
        hand.On(BlankPanel).Click();
        hand.PressRight();
        hand.ReleaseRight();

        Assert.Equal(window.Handle, GetFocus());
        Assert.False(window.Panel.TabStop);   // nor does the Tab key of a dialog
    });

    /// <summary>With "scroll inactive windows" switched off, Windows sends the wheel to the window that has the keyboard. Its keys are still the host's.</summary>
    [VisibleFact]
    public void Where_The_Panel_Has_To_Take_The_Keyboard_It_Passes_The_Keys_On() => StorePanel.Run((_, window, hand) =>
    {
        window.Panel.TakesFocus = true;
        hand.On(ParamId.Mix).Click();
        Assert.Equal(window.PanelHandle, GetFocus());

        List<int> expected = [];
        foreach (var key in new[] { Keys.Space, Keys.Enter, Keys.Escape, Keys.Tab, Keys.Left, Keys.Up, Keys.Home, Keys.PageDown, Keys.F5, Keys.A, Keys.Z, Keys.D1, Keys.NumPad0, Keys.Add, Keys.OemPeriod, Keys.Delete })
        {
            SendMessage(window.PanelHandle, KeyDown, (nint)key, 0);
            SendMessage(window.PanelHandle, Character, 'x', 0);   // the host's message loop makes its own of what it is given
            SendMessage(window.PanelHandle, KeyUp, (nint)key, 0);
            SendMessage(window.PanelHandle, AltKeyDown, (nint)key, 0);
            SendMessage(window.PanelHandle, AltKeyUp, (nint)key, 0);
            expected.AddRange([KeyDown, KeyUp, AltKeyDown, AltKeyUp]);
        }

        Assert.Equal(expected, window.TakeKeys());
    });

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial nint SendMessage(nint window, int message, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial nint SetFocus(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint GetFocus();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint window);
}
