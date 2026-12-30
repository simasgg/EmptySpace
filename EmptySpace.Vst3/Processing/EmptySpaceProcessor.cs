using System.Runtime;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;
using EmptySpace.Vst3.Parameters;
using NPlug;
using NPlug.IO;

namespace EmptySpace.Vst3.Processing;

/// <summary>
/// The VST3 component of one plugin instance: what the host processes and asks for state. Each block
/// first hands the renderer every value the model holds (the host's latest, or a restored state),
/// then every parameter point of the block with its sample offset — the renderer cuts the block at
/// those offsets — and keeps the model on each queue's last point, which is what the next block and
/// <see cref="SaveState"/> read. A block without audio (the host flushing parameters) applies them at
/// once. <see cref="Process"/> is overridden whole, so NPlug's built-in parameter and bypass handling
/// never run: bypass is the core's soft bypass, with the engines still running. The output bus's
/// silence flags follow what was actually rendered. A point that is no number is left out, and an
/// exception costs its block the reverb and no more: the dry input goes out, and the next block starts
/// with an empty core.
///
/// The tail follows the settings (<see cref="ReverbTail"/>), and has no end while FREEZE holds it. NPlug
/// fixes it at construction, so the interface member is implemented once more. State is
/// <see cref="PluginState"/>.
/// </summary>
internal sealed class EmptySpaceProcessor : AudioProcessor<EmptySpaceModel>, IAudioProcessor
{
    public EmptySpaceProcessor()
        : base(AudioSampleSizeSupport.Float32)
    {
        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
    }

    public BlockRenderer Renderer { get; } = new();

    public override Guid ControllerClassId => PluginIdentity.ControllerClassId;

    /// <summary>
    /// Read from the model: a host asks as soon as a project is loaded, and the core gets its values with the first block.
    /// The largest number is VST3's endless tail.
    /// </summary>
    uint IAudioProcessor.TailSamples
    {
        get
        {
            var parameters = Model.TableParameters;
            Span<float> values = stackalloc float[ParameterTable.Count];
            for (var i = 0; i < values.Length; i++)
                values[i] = ParameterTable.All[i].FromNormalized((float)parameters[i].NormalizedValue);

            return (uint)Math.Min(uint.MaxValue, Math.Ceiling(ReverbTail.Seconds(values) * Renderer.SampleRate));
        }
    }

    protected override bool Initialize(AudioHostApplication host)
    {
        AddAudioInput("Input", SpeakerArrangement.SpeakerStereo);
        AddAudioOutput("Output", SpeakerArrangement.SpeakerStereo);

        return true;
    }

    protected override void OnSetupProcessing(in AudioProcessSetupData processSetupData) => Renderer.Prepare(processSetupData.SampleRate, processSetupData.MaxSamplesPerBlock);

    /// <summary>The host starts the plugin. Some stop and start it only to get rid of what still sounds.</summary>
    protected override void OnActivate(bool isActive)
    {
        if (isActive)
            Renderer.Reset();
    }

    protected override void SaveState(PortableBinaryWriter writer) => writer.Stream.Write(PluginState.Save(Model));

    protected override void RestoreState(PortableBinaryReader reader) => PluginState.Load(reader.Stream, Model);

    protected override void Process(in AudioProcessData data)
    {
        try
        {
            ProcessBlock(data);
        }
        catch (Exception)
        {
            // NPlug would only tell the host that the block failed, with whatever was in the output left as it is.
            Renderer.Reset();
            PassInput(data);
        }
    }

    private void ProcessBlock(in AudioProcessData data)
    {
        var renderer = Renderer;
        var model = Model;
        var parameters = model.TableParameters;
        for (var i = 0; i < parameters.Count; i++)
            renderer.Set((ParamId)i, parameters[i].NormalizedValue);

        renderer.SetBypass(model.Bypass.Value);

        var changes = data.Input.ParameterChanges;
        var changeCount = changes.Count;
        for (var i = 0; i < changeCount; i++)
        {
            var queue = changes.GetParameterData(i);
            var points = queue.PointCount;
            var id = queue.ParameterId;
            var last = double.NaN;
            for (var p = 0; p < points; p++)
            {
                var value = queue.GetPoint(p, out var offset);
                if (!double.IsFinite(value))
                    continue;

                renderer.AddParameter(offset, id.Value, value);
                last = value;
            }

            if (double.IsFinite(last) && model.TryGetParameterById(id, out var parameter))
                parameter.NormalizedValue = last;
        }

        var frames = data.SampleCount;
        if (frames <= 0 || data.Output.BusCount == 0 || data.Output[0].ChannelCount == 0)
        {
            renderer.Flush();
            return;
        }

        ref readonly var setup = ref ProcessSetupData;
        ref var output = ref data.Output[0];
        var left = output.GetChannelSpanAsFloat32(setup, data, 0);
        var right = output.ChannelCount > 1 ? output.GetChannelSpanAsFloat32(setup, data, 1) : Span<float>.Empty;
        scoped ReadOnlySpan<float> inLeft = default;
        scoped ReadOnlySpan<float> inRight = default;
        if (data.Input.BusCount > 0 && data.Input[0].ChannelCount > 0)
        {
            ref var input = ref data.Input[0];
            inLeft = input.GetChannelSpanAsFloat32(setup, data, 0);
            inRight = input.ChannelCount > 1 ? input.GetChannelSpanAsFloat32(setup, data, 1) : inLeft;
        }

        renderer.Render(inLeft, inRight, left, right, frames);
        output.SilenceFlags = 0;
        output.SetChannelSilence(0, BlockRenderer.IsSilent(left));
        if (output.ChannelCount > 1)
            output.SetChannelSilence(1, BlockRenderer.IsSilent(right));
    }

    private void PassInput(in AudioProcessData data)
    {
        if (data.SampleCount <= 0 || data.Output.BusCount == 0)
            return;

        ref readonly var setup = ref ProcessSetupData;
        ref var output = ref data.Output[0];
        output.SilenceFlags = 0;
        var inputs = data.Input.BusCount > 0 ? data.Input[0].ChannelCount : 0;
        for (var channel = 0; channel < output.ChannelCount; channel++)
            ReverbCore.PassInput(channel < inputs ? data.Input[0].GetChannelSpanAsFloat32(setup, data, channel) : default, output.GetChannelSpanAsFloat32(setup, data, channel));
    }
}
