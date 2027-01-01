using System.Runtime.InteropServices;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;
using EmptySpace.Tests;

namespace EmptySpace.Vst2.Tests;

/// <summary>
/// The panel in a VST2 host's window, opened by the editor opcodes and driven with the mouse messages a hand makes.
/// </summary>
public partial class PanelTests
{
    private static readonly Size PanelSize = new(954, 430);

    /// <summary>Opens the plugin's panel in a window of the host's and closes it after the test.</summary>
    private static void OnPanel(Action<TestHost, HostWindow, Hand> test, bool answersEdits = true) => HostWindow.Run(window =>
    {
        var host = new TestHost { AnswersEdits = answersEdits };
        Assert.True(host.Commands.EditorOpen(window.Handle));
        var hand = new Hand(window);

        test(host, window, hand);
        host.Commands.EditorClose();

        Assert.Null(hand.Fault);
        Assert.Empty(host.Log.Faults);
        Assert.True(host.Log.IsClosed);
    });

    [Fact]
    public void The_Panel_Opens_In_The_Hosts_Window_As_Often_As_Asked() => HostWindow.Run(window =>
    {
        var host = new TestHost();
        Assert.True(host.Commands.EditorGetRect(out var bounds));
        Assert.Equal(new Rectangle(Point.Empty, PanelSize), bounds);

        for (var i = 0; i < 3; i++)
        {
            Assert.True(host.Commands.EditorOpen(window.Handle));
            Assert.NotEqual(0, window.PanelHandle);
            Assert.True(GetWindowRect(window.PanelHandle, out var area));
            Assert.Equal(window.RectangleToScreen(bounds), Rectangle.FromLTRB(area.Left, area.Top, area.Right, area.Bottom));

            host.Commands.EditorClose();
            Assert.Equal(0, window.PanelHandle);
        }
    });

    // 200 pixels are a dial's whole range.
    [Theory]
    [InlineData(ParamId.Size, true)]
    [InlineData(ParamId.Size, false)]
    [InlineData(ParamId.PreDelay, true)]
    [InlineData(ParamId.PreDelay, false)]
    public void A_Drag_Moves_Its_Own_Parameter_In_One_Touch(ParamId id, bool hostAnswersEdits) => OnPanel((host, _, hand) =>
    {
        var before = Values(host);

        hand.On(id).Drag(50);

        // The host hears every step as it keeps the parameter, from 0 to 1, and an end, whatever it said to the begin.
        Assert.Equal(EditLog.Edit((int)id, 50), host.Log.Calls);
        for (var i = 0; i < 50; i++)
            Assert.Equal(before[(int)id] + (i + 1) / 200f, host.Log.Performed[i].Value, 1e-4);

        before[(int)id] = (float)host.Log.Performed[^1].Value;
        Assert.Equal(before, Values(host));
    }, hostAnswersEdits);

    [Fact]
    public void A_Drag_Past_The_End_Of_The_Range_Sends_Nothing_More() => OnPanel((host, _, hand) =>
    {
        hand.On(ParamId.Size).Drag(130);

        Assert.Equal(EditLog.Edit((int)ParamId.Size, 100), host.Log.Calls);
        Assert.Equal(1.0, host.Log.Performed[^1].Value);
    });

    [Theory]
    [InlineData(ParamId.Size)]
    [InlineData(ParamId.PreDelay)]
    public void Shift_Changes_The_Speed_Of_A_Drag_And_Not_The_Way_It_Has_Come(ParamId id) => OnPanel((host, _, hand) =>
    {
        var value = host[id];

        hand.On(id).Press();
        hand.MoveUp(60);
        hand.Shift = true;
        hand.MoveUp(20);
        hand.Shift = false;
        hand.MoveUp(10);
        hand.Release();

        // Half a percent for each pixel, a quarter of that with Shift.
        float[] steps = [.. Enumerable.Repeat(1 / 200f, 60), .. Enumerable.Repeat(1 / 800f, 20), .. Enumerable.Repeat(1 / 200f, 10)];
        Assert.Equal(steps.Length, host.Log.Performed.Count);
        for (var i = 0; i < steps.Length; i++)
        {
            value += steps[i];
            Assert.Equal(value, host.Log.Performed[i].Value, 1e-5);
        }
    });

    [Fact]
    public void Every_Drag_Starts_Afresh() => OnPanel((host, _, hand) =>
    {
        hand.On(ParamId.Size).Press();
        hand.MoveUp(20);
        hand.Shift = true;
        hand.MoveUp(20);
        hand.Release();
        Assert.Equal(0.625f, host[ParamId.Size], 1e-5f);

        hand.Shift = false;
        hand.Drag(-20);
        Assert.Equal(0.525f, host[ParamId.Size], 1e-5f);

        hand.Shift = true;
        hand.Drag(-20);
        Assert.Equal(0.5f, host[ParamId.Size], 1e-5f);
    });

    [Theory]
    [InlineData(5, 5)]
    [InlineData(5, 0)]
    [InlineData(0, 5)]
    [InlineData(1, 2)]
    public void Two_Quick_Drags_Are_No_Double_Click(int first, int second) => OnPanel((host, _, hand) =>
    {
        hand.On(ParamId.Size).DragTwice(first, second);

        Assert.Equal(0.5f + (first + second) / 200f, host[ParamId.Size], 1e-4f);
    });

    [Fact]
    public void A_Quick_Drag_That_Ends_On_Another_Knob_Leaves_That_One_Alone() => OnPanel((host, _, hand) =>
    {
        host[ParamId.PreDelay] = 0.9f;

        hand.On(ParamId.Mix).DragTwice(0, hand.PlaceOf(ParamId.Mix).Y - hand.PlaceOf(ParamId.PreDelay).Y);

        Assert.Equal(0f, host[ParamId.Mix], 1e-4f);
        Assert.Equal(0.9f, host[ParamId.PreDelay]);
        Assert.DoesNotContain($"begin {(int)ParamId.PreDelay}", host.Log.Calls);
    });

    [VisibleFact]
    public void A_Double_Click_That_Slips_Onto_The_Next_Knob_Resets_The_One_Pressed() => OnPanel((host, _, hand) =>
    {
        host[ParamId.Damping] = 0.9f;
        host[ParamId.Diffusion] = 0.9f;

        hand.On(ParamId.Damping).Click();
        hand.PressAgain();
        hand.MoveRight(hand.PlaceOf(ParamId.Diffusion).X - hand.PlaceOf(ParamId.Damping).X);
        hand.Release();

        Assert.Equal(0.5f, host[ParamId.Damping]);
        Assert.Equal(0.9f, host[ParamId.Diffusion]);
        Assert.DoesNotContain($"begin {(int)ParamId.Diffusion}", host.Log.Calls);
    });

    [VisibleTheory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(1, -1)]
    public void A_Double_Click_Resets_Also_From_A_Shaky_Hand(int first, int second) => OnPanel((host, _, hand) =>
    {
        const int size = (int)ParamId.Size;
        host[ParamId.Size] = 0.9f;

        hand.On(ParamId.Size).DragTwice(first, second);

        Assert.Equal(0.5f, host[ParamId.Size]);
        Assert.Equal(2, host.Log.Calls.Count(call => call == $"begin {size}"));
        Assert.Equal(2, host.Log.Calls.Count(call => call == $"end {size}"));
    });

    [Fact]
    public void A_Value_That_Is_No_Number_Shows_As_The_Default() => HostWindow.Run(window =>
    {
        const int size = (int)ParamId.Size;
        var host = new TestHost();
        host.Parameters[size].Value = float.NaN;   // the commands let none through
        Assert.True(host.Commands.EditorOpen(window.Handle));

        new Hand(window).On(ParamId.Size).Drag(50);
        host.Commands.EditorClose();

        Assert.Equal(0.75f, host.Commands.GetParameter(size), 4);
    });

    /// <summary>VST2 has no word for a group of edits. The panel remembers the preset while it is closed.</summary>
    [Fact]
    public void A_Preset_Is_An_Edit_For_Each_Value_That_Changes() => OnPanel((host, window, hand) =>
    {
        var hall = ReverbPresets.All[2];
        hand.On(window.Panel.PresetBar!.NameBounds).Click();
        hand.On(window.Panel.PresetBar!.RowBounds(2)).Click();

        var changes = ParameterTable.All.Where(info => hall.ValueOf(info.Id) != info.Default);
        Assert.Equal(changes.SelectMany(info => EditLog.Edit((int)info.Id)), host.Log.Calls);
        foreach (var info in ParameterTable.All)
            Assert.Equal(info.ToNormalized(hall.ValueOf(info.Id)), host[info.Id], 1e-6f);

        hand.On(ParamId.Mix).Drag(20);
        host.Commands.EditorClose();
        Assert.True(host.Commands.EditorOpen(window.Handle));
        new Hand(window).On(window.Panel.PresetBar!.NextBounds).Click();
        Assert.Equal(ReverbPresets.All[3].Name, window.Panel.PresetBar!.Label);
    });

    /// <summary>The gestures of a hand that does everything, in a host that does everything (<see cref="RandomHand"/>).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Whatever_Hand_And_Host_Do_The_Edits_Are_In_Order(bool answersEdits)
    {
        for (var seed = 0; seed < 10; seed++)
            RandomHand.Run(seed, 300, () => new TestHost { AnswersEdits = answersEdits });
    }

    private static float[] Values(TestHost host) => [.. Enumerable.Range(0, host.Info.ParameterCount).Select(host.Commands.GetParameter)];

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Edges(int Left, int Top, int Right, int Bottom);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out Edges edges);
}
