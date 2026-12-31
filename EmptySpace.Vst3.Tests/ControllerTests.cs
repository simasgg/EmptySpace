using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;
using EmptySpace.Tests;
using EmptySpace.Ui;
using EmptySpace.Vst3.Editor;
using EmptySpace.Vst3.Processing;
using NPlug;

namespace EmptySpace.Vst3.Tests;

/// <summary>
/// The controller as a host sees it: it shows the defaults, a panel gesture reaches the host as one
/// touch (begin, performs, end), a one-off change is a complete edit of its own, a preset picked on
/// the panel is one group, values the host set are never sent back, the processor's state becomes the
/// values the host displays, and the editor opens inside a host window.
/// </summary>
public class ControllerTests
{
    private static (EmptySpaceController Controller, RecordingHandler Handler) Open()
    {
        var controller = new EmptySpaceController();
        var handler = new RecordingHandler();
        ((IAudioController)controller).SetControllerHandler(handler);

        return (controller, handler);
    }

    private static int Id(ParamId id) => PluginIdentity.ToVst3Id(id);

    [Fact]
    public void A_Fresh_Controller_Shows_The_Defaults()
    {
        IAudioController controller = new EmptySpaceController();

        foreach (var info in ParameterTable.All)
            Assert.Equal(info.ToNormalized(info.Default), controller.GetParameterNormalized(Id(info.Id)), 6);

        Assert.Equal(0.0, controller.GetParameterNormalized(PluginIdentity.BypassId));
    }

    [Fact]
    public void A_Panel_Gesture_Is_One_Touch()
    {
        var (controller, handler) = Open();
        var parameters = new EditorParameters(controller);
        var id = Id(ParamId.Size);

        parameters.BeginEdit(ParamId.Size);
        parameters.Set(ParamId.Size, 0.6f);
        parameters.Set(ParamId.Size, 0.7f);
        parameters.Set(ParamId.Size, 0.8f);
        parameters.EndEdit(ParamId.Size);

        Assert.Equal([$"begin {id}", $"perform {id}", $"perform {id}", $"perform {id}", $"end {id}"], handler.Calls);
        Assert.Equal(0.8, handler.Performed[^1].Value, 6);
        Assert.Equal(0.8f, parameters.Get(ParamId.Size), 6);
    }

    [Fact]
    public void A_One_Off_Change_Is_A_Complete_Edit()
    {
        var (controller, handler) = Open();
        var parameters = new EditorParameters(controller);
        var id = Id(ParamId.PreDelay);

        parameters.Set(ParamId.PreDelay, 50f);

        Assert.Equal([$"begin {id}", $"perform {id}", $"end {id}"], handler.Calls);
        Assert.Equal(0.25, handler.Performed[0].Value, 6);
        Assert.Equal(50f, parameters.Get(ParamId.PreDelay), 3);
    }

    /// <summary>From the mouse to the functions of a host's handler. What does not change is not sent.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_Preset_Picked_On_The_Panel_Is_One_Group_To_A_Host_That_Knows_Groups(bool knowsGroups) => HostWindow.Run(window =>
    {
        using var host = new NativeHandler(knowsGroups);
        using var controller = new NativeController();
        controller.SetHandler(host);
        using var view = controller.CreateView();
        Assert.Equal(NativeInstance.Ok, view.Attached(window.Handle, "HWND"));
        var hand = new Hand(window);
        var bar = window.Panel.PresetBar!;
        hand.On(bar.NameBounds).Click();
        hand.On(bar.RowBounds(1)).Click();

        var cathedral = ReverbPresets.All[1];
        List<string> expected = [];
        foreach (var info in ParameterTable.All.Where(info => cathedral.ValueOf(info.Id) != info.Default))
        {
            var value = (double)info.ToNormalized(cathedral.ValueOf(info.Id));
            expected.AddRange([$"begin {Id(info.Id)}", FormattableString.Invariant($"perform {Id(info.Id)} {value}"), $"end {Id(info.Id)}"]);
            Assert.Equal(value, controller[Id(info.Id)]);
        }

        if (knowsGroups)
            expected = ["start group", .. expected, "finish group"];

        Assert.Equal(expected, host.Calls);
        Assert.Equal(NativeInstance.Ok, view.Removed());
        controller.SetHandler(null);
    });

    /// <summary>A host asks for a new view each time it opens the editor.</summary>
    [Fact]
    public void The_Next_View_Goes_On_From_The_Same_Preset() => HostWindow.Run(window =>
    {
        using var controller = new NativeController();
        OnView((panel, hand) =>
        {
            hand.On(panel.PresetBar!.NameBounds).Click();
            hand.On(panel.PresetBar!.RowBounds(2)).Click();
            hand.On(ParamId.Mix).Drag(20);
        });
        OnView((panel, hand) =>
        {
            Assert.Equal("Custom", panel.PresetBar!.Label);
            hand.On(panel.PresetBar!.NextBounds).Click();
            Assert.Equal(ReverbPresets.All[3].Name, panel.PresetBar!.Label);
        });

        void OnView(Action<ReverbEditorControl, Hand> test)
        {
            using var view = controller.CreateView();
            Assert.Equal(NativeInstance.Ok, view.Attached(window.Handle, "HWND"));
            test(window.Panel, new Hand(window));
            Assert.Equal(NativeInstance.Ok, view.Removed());
        }
    });

    [Fact]
    public void Values_The_Host_Set_Are_Not_Sent_Back()
    {
        var (controller, handler) = Open();

        ((IAudioController)controller).SetParameterNormalized(Id(ParamId.Mix), 0.7);

        Assert.Empty(handler.Calls);
        Assert.Equal(0.7f, new EditorParameters(controller).Get(ParamId.Mix), 6);
    }

    [Fact]
    public void A_Value_That_Is_No_Number_Shows_As_The_Default()
    {
        var (controller, _) = Open();
        var parameters = new EditorParameters(controller);
        foreach (var info in ParameterTable.All)
        {
            ((IAudioController)controller).SetParameterNormalized(Id(info.Id), double.NaN);

            Assert.Equal(info.Default, parameters.Get(info.Id));
        }
    }

    [Fact]
    public void The_Processors_State_Becomes_The_Displayed_Values()
    {
        var processor = new EmptySpaceProcessor();
        processor.Model.TableParameters[(int)ParamId.HighCut].NormalizedValue = 0.4;
        processor.Model.TableParameters[(int)ParamId.ModShape].NormalizedValue = 1.0;
        using var state = new MemoryStream();
        ((IAudioProcessor)processor).GetState(state);

        var (controller, handler) = Open();
        state.Position = 0;
        ((IAudioController)controller).SetComponentState(state);

        Assert.Equal(0.4, ((IAudioController)controller).GetParameterNormalized(Id(ParamId.HighCut)), 6);
        Assert.Equal(1.0, ((IAudioController)controller).GetParameterNormalized(Id(ParamId.ModShape)));
        Assert.Empty(handler.Calls);
    }

    [Fact]
    public void A_State_That_Arrives_While_A_Knob_Is_Held_Is_No_Edit()
    {
        var (controller, handler) = Open();
        var parameters = new EditorParameters(controller);
        var id = Id(ParamId.Size);
        parameters.BeginEdit(ParamId.Size);
        parameters.Set(ParamId.Size, 0.6f);

        // The host takes a step back, or loads a preset.
        ((IAudioController)controller).SetComponentState(new MemoryStream("""{"parameters":{"Size":0.1}}"""u8.ToArray()));
        Assert.Equal(0.1f, parameters.Get(ParamId.Size), 6);
        Assert.Throws<ArgumentException>(() => ((IAudioController)controller).SetComponentState(new MemoryStream()));

        parameters.Set(ParamId.Size, 0.7f);
        parameters.EndEdit(ParamId.Size);

        Assert.Equal([$"begin {id}", $"perform {id}", $"perform {id}", $"end {id}"], handler.Calls);
        Assert.Equal(0.7, handler.Performed[^1].Value, 6);
    }

    [Fact]
    public void The_Editor_Opens_Inside_A_Host_Window()
    {
        Sta.Run(() =>
        {
            var (controller, _) = Open();
            var view = Assert.IsType<EmptySpaceView>(((IAudioController)controller).CreateView());
            using var window = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ClientSize = new Size(view.Size.Right, view.Size.Bottom) };
            window.Show();

            Assert.True(view.IsPlatformTypeSupported(AudioPluginViewPlatform.Hwnd));
            Assert.False(view.CanResize());
            view.Attached(window.Handle, AudioPluginViewPlatform.Hwnd);
            Application.DoEvents();

            Assert.NotNull(view.Control);
            Assert.Equal(new Size(954, 430), view.Control!.Size);
            Assert.True(view.Control.IsHandleCreated);

            view.Removed();
            Assert.Null(view.Control);
        });
    }
}
