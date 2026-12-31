using EmptySpace.Dsp.Parameters;
using EmptySpace.Tests;
using EmptySpace.Vst3.Editor;
using NPlug;

namespace EmptySpace.Vst3.Tests;

/// <summary>The random hand on the panel: over a store of values, and over the VST3's controller as a host drives it.</summary>
public class RandomGestureTests
{
    private const int Runs = 20;
    private const int Steps = 300;

    [Fact]
    public void Whatever_Hand_And_Host_Do_The_Edits_Are_In_Order() => Many(() => new StorePanel(new PanelStore()));

    [Fact]
    public void And_The_Same_For_A_Vst3_Host() => Many(() => new Vst3Panel());

    /// <summary>A pixel that changes and is not painted again stays on the screen.</summary>
    [Fact]
    public void Whatever_Hand_And_Host_Do_The_Screen_Is_Right()
    {
        for (var seed = 0; seed < 3; seed++)
            RandomHand.Run(seed, 80, () => new StorePanel(new PanelStore()), looks: true);
    }

    private static void Many(Func<IPanelHost> create)
    {
        for (var seed = 0; seed < Runs; seed++)
            RandomHand.Run(seed, Steps, create);
    }

    /// <summary>The controller with a host's handler. The host asks for a new view each time it opens the editor.</summary>
    private sealed class Vst3Panel : IPanelHost
    {
        private readonly EmptySpaceController controller = new();
        private readonly RecordingHandler handler = new();
        private EmptySpaceView? view;

        public Vst3Panel() => ((IAudioController)controller).SetControllerHandler(handler);

        public EditLog Log => handler.Log;

        public float this[ParamId id]
        {
            get => (float)((IAudioController)controller).GetParameterNormalized(PluginIdentity.ToVst3Id(id));
            set => ((IAudioController)controller).SetParameterNormalized(PluginIdentity.ToVst3Id(id), value);
        }

        public bool Open(nint window)
        {
            view = (EmptySpaceView)((IAudioController)controller).CreateView()!;
            view.Attached(window, AudioPluginViewPlatform.Hwnd);

            return true;
        }

        public void Close()
        {
            view?.Removed();
            view?.Dispose();
            view = null;
        }
    }
}
