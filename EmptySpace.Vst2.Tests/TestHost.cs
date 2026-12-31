using System.Reflection;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;
using EmptySpace.Tests;
using Jacobi.Vst.Core;
using Jacobi.Vst.Core.Plugin;
using Jacobi.Vst.Plugin.Framework;
using Jacobi.Vst.Plugin.Framework.Plugin;

namespace EmptySpace.Vst2.Tests;

/// <summary>
/// A host that opens the plugin through <see cref="PluginCommandStub"/>, as VST.NET's native bridge does, plays it by
/// its opcodes and keeps what the plugin tells it about its parameters.
/// </summary>
internal sealed class TestHost : IVstHostCommands20, IPanelHost
{
    public const int Block = 512;

    private readonly PluginCommandStub stub = new();
    private readonly float sampleRate;

    public TestHost(float sampleRate = 48000f)
    {
        this.sampleRate = sampleRate;
        Info = stub.GetPluginInfo(new Proxy(this))!;
        Commands = stub.Commands!;
        Commands.Open();
        Commands.SetSampleRate(sampleRate);
        Commands.SetBlockSize(Block);
        Commands.MainsChanged(true);
    }

    public VstPluginInfo Info { get; }

    public IVstPluginCommands24 Commands { get; }

    /// <summary>The core behind the blocks this host plays.</summary>
    public ReverbCore Core => (ReverbCore)BrokenCore.Read(Processor, "core");

    public IVstPluginAudioProcessor Processor => Plugin.GetInstance<IVstPluginAudioProcessor>()!;

    /// <summary>The values themselves, behind the commands that check what a host sends.</summary>
    public VstParameterCollection Parameters => Plugin.GetInstance<IVstPluginParameters>()!.Parameters;

    private IVstPlugin Plugin => (IVstPlugin)typeof(StdPluginCommandStub).GetProperty("Plugin", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(stub)!;

    /// <summary>What the host answers when the plugin begins an edit. Many answer 0, also those that act on it.</summary>
    public bool AnswersEdits { get; init; } = true;

    /// <summary>What the plugin told the host about its parameters, by VST2 index.</summary>
    public EditLog Log { get; } = new();

    public float this[ParamId id]
    {
        get => Commands.GetParameter((int)id);
        set => Commands.SetParameter((int)id, value);
    }

    bool IPanelHost.Open(nint window) => Commands.EditorOpen(window);

    void IPanelHost.Close() => Commands.EditorClose();

    /// <summary>
    /// Plays one block and returns what the plugin wrote. Its output starts out full of what a host may have left
    /// there; with <paramref name="inPlace"/>, it is the input's own memory, as many hosts have it.
    /// </summary>
    public unsafe (float[] Left, float[] Right) Play(ReadOnlySpan<float> left, ReadOnlySpan<float> right, bool inPlace = false)
    {
        var frames = left.Length;
        var outLeft = new float[frames];
        var outRight = new float[frames];
        if (inPlace)
        {
            left.CopyTo(outLeft);
            right.CopyTo(outRight);
            left = outLeft;
            right = outRight;
        }
        else
        {
            Array.Fill(outLeft, 7f);
            Array.Fill(outRight, 7f);
        }

        fixed (float* inL = left, inR = right, outL = outLeft, outR = outRight)
        {
            Commands.ProcessReplacing(
                [new VstAudioBuffer(inL, frames, canWrite: false), new VstAudioBuffer(inR, frames, canWrite: false)],
                [new VstAudioBuffer(outL, frames, canWrite: true), new VstAudioBuffer(outR, frames, canWrite: true)]);
        }

        return (outLeft, outRight);
    }

    public void SetParameterAutomated(int index, float value) => Log.Perform(index, value);

    public bool BeginEdit(int index)
    {
        Log.Begin(index);

        return AnswersEdits;
    }

    public bool EndEdit(int index)
    {
        Log.End(index);

        return AnswersEdits;
    }

    public VstTimeInfo GetTimeInfo(VstTimeInfoFlags filterFlags) => null!;

    public int GetVersion() => 2400;

    public int GetCurrentPluginID() => 0;

    public void ProcessIdle()
    {
    }

    public bool ProcessEvents(VstEvent[] events) => false;

    public bool IoChanged() => true;

    public bool SizeWindow(int width, int height) => true;

    public float GetSampleRate() => sampleRate;

    public int GetBlockSize() => Block;

    public int GetInputLatency() => 0;

    public int GetOutputLatency() => 0;

    public VstProcessLevels GetProcessLevel() => VstProcessLevels.Unknown;

    public VstAutomationStates GetAutomationState() => VstAutomationStates.Unsupported;

    public string GetVendorString() => "Tests";

    public string GetProductString() => "Tests";

    public int GetVendorVersion() => 1000;

    public VstCanDoResult CanDo(string cando) => VstCanDoResult.No;

    public VstHostLanguage GetLanguage() => VstHostLanguage.English;

    public string GetDirectory() => "";

    public bool UpdateDisplay() => true;

    public bool OpenFileSelector(VstFileSelect fileSelect) => false;

    public bool CloseFileSelector(VstFileSelect fileSelect) => false;

    /// <summary>What the plugin gets first, as in the bridge: an object of its own, which leads to the host's commands.</summary>
    private sealed class Proxy(TestHost host) : IVstHostCommandProxy
    {
        public IVstHostCommands20 Commands => host;

        public bool UpdatePluginInfo(VstPluginInfo pluginInfo) => true;

        public void Dispose()
        {
        }
    }
}
