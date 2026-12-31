using System.Runtime.InteropServices;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;
using EmptySpace.Tests;
using EmptySpace.Ui;

namespace EmptySpace.Vst3.Tests;

/// <summary>
/// The PRESET item over a store of values. A pick is one group with what changes and nothing else, the name says what is
/// set, the arrows go on from the last preset, and the list behaves like a menu.
/// </summary>
public partial class PresetTests
{
    private const int KeyDown = 0x0100;

    private static IEnumerable<ParamInfo> Knobs => ParameterTable.All.Where(info => info.Kind == ParamKind.Continuous);

    private static float[] ValuesOf(ReverbPreset preset) => [.. ParameterTable.All.Select(info => preset.ValueOf(info.Id))];

    private static void Pick(HostWindow window, Hand hand, int row)
    {
        hand.On(window.Panel.PresetBar!.NameBounds).Click();
        hand.On(window.Panel.PresetBar!.RowBounds(row)).Click();
    }

    /// <summary>The host sets a preset's values, and the panel has not looked yet.</summary>
    private static void Load(PanelStore store, ReverbPreset preset)
    {
        foreach (var info in ParameterTable.All)
            store[info.Id] = info.ToNormalized(preset.ValueOf(info.Id));
    }

    private static void Load(PanelStore store, HostWindow window, ReverbPreset preset)
    {
        Load(store, preset);
        window.Panel.Poll(Environment.TickCount64);
        Assert.Equal(preset.Name, window.Panel.PresetBar!.Label);
    }

    [Fact]
    public void A_Pick_Is_One_Group_Of_What_Changes() => StorePanel.Run((store, window, hand) =>
    {
        foreach (var row in new[] { 1, 2, 5, 0, 4, 3, 1, 0 })
        {
            var preset = ReverbPresets.All[row];
            var before = store.Values;
            store.Log.Calls.Clear();

            Pick(window, hand, row);

            var changes = ParameterTable.All.Where(info => before[(int)info.Id] != preset.ValueOf(info.Id));
            Assert.Equal(["start group", .. changes.SelectMany(info => EditLog.Edit((int)info.Id)), "finish group"], store.Log.Calls);
            Assert.Equal(ValuesOf(preset), store.Values);
            Assert.Equal(preset.Name, window.Panel.PresetBar!.Label);
            Assert.False(window.Panel.PresetBar!.OverlayOpen);
        }
    });

    [Fact]
    public void A_Preset_That_Is_Set_Already_Sends_Nothing() => StorePanel.Run((store, window, hand) =>
    {
        for (var row = 0; row < ReverbPresets.All.Count; row++)
        {
            Load(store, window, ReverbPresets.All[row]);
            Pick(window, hand, row);
        }

        Assert.Empty(store.Log.Calls);
    });

    /// <summary>A host may keep a value in fewer digits than the panel has given it.</summary>
    [Fact]
    public void One_Pixel_Of_A_Knob_Makes_A_Preset_Custom_And_A_Hosts_Rounding_Does_Not() => StorePanel.Run((store, window, hand) =>
    {
        var bar = window.Panel.PresetBar!;
        foreach (var preset in ReverbPresets.All)
            foreach (var info in Knobs)
                foreach (var shift in new[] { false, true })
                {
                    Load(store, window, preset);
                    hand.Shift = shift;
                    hand.On(info.Id).Drag(store[info.Id] < 0.5f ? 1 : -1);
                    window.Panel.Poll(Environment.TickCount64);
                    Assert.True(bar.Label == "Custom", $"{preset.Name}, {info.Id}, {store[info.Id]}: {bar.Label}");
                }

        foreach (var preset in ReverbPresets.All)
        {
            Load(store, window, preset);
            foreach (var info in ParameterTable.All)
                store[info.Id] = MathF.Round(store[info.Id] * 0.9999f, 4);

            window.Panel.Poll(Environment.TickCount64);
            Assert.Equal(preset.Name, bar.Label);
        }
    });

    [Fact]
    public void The_Arrows_Step_Through_The_Presets_And_Around() => StorePanel.Run((store, window, hand) =>
    {
        var bar = window.Panel.PresetBar!;
        var count = ReverbPresets.All.Count;
        for (var i = 1; i <= count + 1; i++)
        {
            hand.On(bar.NextBounds).Click();
            Assert.Equal(ValuesOf(ReverbPresets.All[i % count]), store.Values);
        }

        for (var i = count; i >= -1; i--)
        {
            hand.On(bar.PreviousBounds).Click();
            Assert.Equal(ValuesOf(ReverbPresets.All[(i + count) % count]), store.Values);
        }

        // Two quick clicks are two steps, not a step and a reset.
        hand.On(bar.NextBounds).DoubleClick();
        Assert.Equal(ReverbPresets.All[1].Name, bar.Label);
    });

    public enum Origin
    {
        PickedOnThePanel,
        LoadedWhileThePanelIsOpen,
        ThereWhenThePanelOpens,
    }

    [Theory]
    [InlineData(Origin.PickedOnThePanel)]
    [InlineData(Origin.LoadedWhileThePanelIsOpen)]
    [InlineData(Origin.ThereWhenThePanelOpens)]
    public void From_Custom_The_Arrows_Go_On_From_The_Last_Preset(Origin origin) => HostWindow.Run(window =>
    {
        var store = new PanelStore();
        if (origin == Origin.ThereWhenThePanelOpens)
            Load(store, ReverbPresets.All[2]);

        var host = new StorePanel(store);
        Assert.True(host.Open(window.Handle));
        var hand = new Hand(window);
        if (origin == Origin.PickedOnThePanel)
            Pick(window, hand, 2);
        else if (origin == Origin.LoadedWhileThePanelIsOpen)
            Load(store, window, ReverbPresets.All[2]);

        hand.On(ParamId.Mix).Drag(10);
        window.Panel.Poll(Environment.TickCount64);
        Assert.Equal("Custom", window.Panel.PresetBar!.Label);
        hand.On(window.Panel.PresetBar!.NextBounds).Click();
        Assert.Equal(ReverbPresets.All[3].Name, window.Panel.PresetBar!.Label);

        hand.On(ParamId.Mix).Drag(10);
        host.Close();
        Assert.True(host.Open(window.Handle));
        hand = new Hand(window);
        Assert.Equal("Custom", window.Panel.PresetBar!.Label);
        hand.On(window.Panel.PresetBar!.PreviousBounds).Click();
        Assert.Equal(ReverbPresets.All[2].Name, window.Panel.PresetBar!.Label);

        // The host has moved a value, or loaded another preset, and the panel has not looked yet.
        store[ParamId.Mix] = 0.77f;
        hand.On(window.Panel.PresetBar!.PreviousBounds).Click();
        Assert.Equal(ReverbPresets.All[1].Name, window.Panel.PresetBar!.Label);
        Load(store, ReverbPresets.All[4]);
        hand.On(window.Panel.PresetBar!.NextBounds).Click();
        Assert.Equal(ReverbPresets.All[5].Name, window.Panel.PresetBar!.Label);
        host.Close();
        Assert.True(store.Log.IsClosed);
    });

    [Fact]
    public void A_Row_Is_Chosen_Where_The_Button_Is_Let_Go() => StorePanel.Run((store, window, hand) =>
    {
        var bar = window.Panel.PresetBar!;

        // Pressed on one row, let go on another.
        hand.On(bar.NameBounds).Click();
        hand.On(bar.RowBounds(1)).Press();
        hand.MoveTo(Hand.MiddleOf(bar.RowBounds(3)));
        Assert.Empty(store.Log.Calls);
        hand.Release();
        Assert.Equal(ReverbPresets.All[3].Name, bar.Label);

        // Pressed on the name and let go on a row, in one move.
        hand.On(bar.NameBounds).Press();
        hand.MoveTo(Hand.MiddleOf(bar.RowBounds(4)));
        hand.Release();
        Assert.Equal(ReverbPresets.All[4].Name, bar.Label);

        // Let go beside the list: nothing is chosen, and the list is still there.
        store.Log.Calls.Clear();
        hand.On(bar.NameBounds).Click();
        hand.On(bar.RowBounds(1)).Press();
        hand.MoveTo(new Point((int)bar.ListBounds.Right + 40, (int)bar.ListBounds.Bottom + 40));
        hand.Release();
        Assert.Empty(store.Log.Calls);
        Assert.True(bar.OverlayOpen);

        // The mouse is taken away over a row.
        hand.On(bar.RowBounds(1)).Press();
        hand.GoesElsewhere();
        hand.Release();
        Assert.Empty(store.Log.Calls);
    });

    /// <summary>The list covers knobs. What is clicked on it, or to be rid of it, must not turn or reset one.</summary>
    [Fact]
    public void A_Click_That_Is_The_Lists_Goes_No_Further() => StorePanel.Run((store, window, hand) =>
    {
        var bar = window.Panel.PresetBar!;
        Load(store, window, ReverbPresets.All[1]);
        var covered = window.Panel.Widgets.Where(widget => widget.HitBounds.IntersectsWith(bar.ListBounds)).ToList();
        Assert.NotEmpty(covered);
        for (var row = 0; row < ReverbPresets.All.Count; row++)
        {
            hand.On(bar.NameBounds).Click();
            hand.On(bar.RowBounds(row)).DoubleClick();
            Assert.Equal(ValuesOf(ReverbPresets.All[row]), store.Values);
        }

        store.Log.Calls.Clear();
        foreach (var id in new[] { ParamId.Mix, ParamId.Size, ParamId.Mode })
        {
            hand.On(bar.NameBounds).Click();
            hand.On(id, id == ParamId.Mode ? 1 : null).DoubleClick();
            Assert.False(bar.OverlayOpen);
        }

        hand.On(bar.NameBounds).Click();
        hand.On(ParamId.Mix).PressRight();
        hand.ReleaseRight();
        Assert.False(bar.OverlayOpen);
        Assert.Empty(store.Log.Calls);
    });

    [Fact]
    public void A_Double_Click_On_The_Name_Leaves_The_List_Open() => StorePanel.Run((_, window, hand) =>
    {
        var bar = window.Panel.PresetBar!;
        hand.On(bar.NameBounds).DoubleClick();
        Assert.True(bar.OverlayOpen);

        // A click later on closes it.
        hand.Click();
        Assert.False(bar.OverlayOpen);
    });

    /// <summary>The word PRESET belongs to the name; the empty place between the two does not.</summary>
    [Fact]
    public void The_List_Opens_From_The_Name_And_From_The_Word_Before_It() => StorePanel.Run((_, window, hand) =>
    {
        var bar = window.Panel.PresetBar!;
        var top = (int)bar.NameBounds.Top + 13;
        var opens = Enumerable.Range(0, (int)bar.NameBounds.Right + 1).Where(x =>
        {
            hand.On(new Point(x, top)).Press();
            var open = bar.OverlayOpen;
            bar.CloseList();
            hand.Release();

            return open;
        }).ToList();

        // Two stretches with a gap between them, and nothing in front.
        var gaps = opens.Zip(opens.Skip(1)).Where(pair => pair.Second != pair.First + 1).ToList();
        var gap = Assert.Single(gaps);
        Assert.InRange(gap.Second - gap.First, 10, 80);
        Assert.InRange(opens[0], (int)bar.NameBounds.Left - 101, (int)bar.NameBounds.Left - 40);
    });

    [Fact]
    public void Esc_Closes_The_List_And_Is_The_Hosts_Otherwise() => StorePanel.Run((_, window, hand) =>
    {
        hand.On(window.Panel.PresetBar!.NameBounds).Click();
        hand.Key(Keys.Escape);
        Assert.False(window.Panel.PresetBar!.OverlayOpen);
        Assert.Empty(window.TakeKeys());

        hand.Key(Keys.Escape);
        Assert.Equal([KeyDown], window.TakeKeys());
    });

    [Fact]
    public void The_List_Closes_When_The_User_Is_Elsewhere() => StorePanel.Run((_, window, hand) =>
    {
        var bar = window.Panel.PresetBar!;

        // A press somewhere else in the host: the panel sees a button that did not go down here.
        hand.On(bar.NameBounds).Click();
        window.Panel.Poll(Environment.TickCount64);
        Assert.True(bar.OverlayOpen);
        hand.PressesElsewhere();
        window.Panel.Poll(Environment.TickCount64);
        Assert.False(bar.OverlayOpen);
        hand.LosesRelease();

        // While a button is held on the list it stays.
        hand.On(bar.NameBounds).Click();
        hand.On(bar.RowBounds(2)).Press();
        window.Panel.Poll(Environment.TickCount64);
        Assert.True(bar.OverlayOpen);
        hand.GoesElsewhere();
        bar.CloseList();

        // Another program: the host has no active window any more. The one it has here goes, and there is none to take its place.
        using var active = new HostWindow();
        active.Show();
        SetActiveWindow(active.Handle);
        window.Hide();
        hand.On(bar.NameBounds).Click();
        window.Panel.Poll(Environment.TickCount64);
        Assert.True(bar.OverlayOpen);
        active.Dispose();
        Assert.Equal(0, GetActiveWindow());
        window.Panel.Poll(Environment.TickCount64);
        Assert.False(bar.OverlayOpen);
    });

    [Fact]
    public void What_Changes_On_The_List_Is_Painted_Again() => StorePanel.Run((store, window, hand) =>
    {
        var bar = window.Panel.PresetBar!;
        Assert.NotEqual(0, window.Changes(hand.On(bar.NameBounds).Click));
        Assert.NotEqual(0, window.Changes(() => hand.MoveTo(Hand.MiddleOf(bar.RowBounds(1)))));
        Assert.NotEqual(0, window.Changes(() => hand.MoveTo(Hand.MiddleOf(bar.RowBounds(2)))));
        Assert.NotEqual(0, window.Changes(() =>
        {
            hand.At = new Point(-20, 200);
            hand.Leave();
        }));

        // The host changes the preset while the list is open: the name and the mark in the list.
        Assert.NotEqual(0, window.Changes(() => Load(store, window, ReverbPresets.All[2])));
        Assert.NotEqual(0, window.Changes(hand.On(bar.RowBounds(5)).Click));
        Assert.NotEqual(0, window.Changes(hand.On(bar.NextBounds).Click));
        Assert.NotEqual(0, window.Changes(() =>
        {
            store[ParamId.Mix] = 0.9f;
            window.Panel.Poll(Environment.TickCount64);
        }));

        hand.On(bar.NameBounds).Click();
        Assert.NotEqual(0, window.Changes(hand.On(ParamId.Mix).Click));
        hand.On(bar.NameBounds).Click();
        Assert.NotEqual(0, window.Changes(() => hand.Key(Keys.Escape)));
        hand.On(bar.NameBounds).Click();
        Assert.NotEqual(0, window.Changes(hand.On(ParamId.Mix).PressRight));
        hand.ReleaseRight();
        hand.On(bar.NameBounds).Click();
        Assert.NotEqual(0, window.Changes(() =>
        {
            hand.PressesElsewhere();
            window.Panel.Poll(Environment.TickCount64);
        }));
        hand.LosesRelease();
    });

    [LibraryImport("user32.dll")]
    private static partial nint SetActiveWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint GetActiveWindow();
}
