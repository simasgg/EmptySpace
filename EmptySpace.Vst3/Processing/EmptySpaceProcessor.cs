using System.Runtime.CompilerServices;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;
using EmptySpace.Vst3.Parameters;
using NPlug;
using NPlug.IO;

namespace EmptySpace.Vst3.Processing;

/// <summary>
/// The VST3 component of one plugin instance: what the host processes and asks for state. Each block
/// first hands the renderer every value the model holds (the host's latest, or a restored state),
/// then every parameter point of the block with its sample offset — the renderer plays the curve
/// through them — and keeps the model on each queue's last point, which is what the next block and
/// <see cref="SaveState"/> read. A block without audio (the host flushing parameters) applies them at
/// once. <see cref="Process"/> is overridden whole, so NPlug's built-in parameter and bypass handling
/// never run: bypass is the core's soft bypass, with the engines still running. The output bus's
/// silence flags follow what was actually rendered. A point that is no number is left out, and an
/// exception costs its block the reverb and no more: the dry input goes out, and the next block starts
/// with an empty core.
///
/// There is one bus each way, mono or stereo as the host arranges it. A mono input feeds both sides, a
/// mono output is the mean of both. What the host switched off or gives no memory for is silence on the
/// way in, and nothing to write to on the way out.
///
/// The tail follows the settings (<see cref="ReverbTail"/>), and has no end while FREEZE holds it. NPlug
/// fixes it at construction, so the interface member is implemented once more. State is
/// <see cref="PluginState"/>.
/// </summary>
internal sealed class EmptySpaceProcessor : AudioProcessor<EmptySpaceModel>, IAudioProcessor, IAudioProcessorUnitData
{
    private const int ChannelListOffset = 16;   // in VST3's AudioBusBuffers, behind the channel count and the silence flags

    // On until the host switches them off: not every host says what is on from the start.
    private volatile bool inputActive = true;
    private volatile bool outputActive = true;

    public EmptySpaceProcessor()
        : base(AudioSampleSizeSupport.Float32)
    {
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

    /// <summary>
    /// NPlug would give a host the raw numbers of a unit, by position, and take any: a second way past <see cref="PluginState"/>.
    /// The exception is NPlug's way to answer that there is nothing here.
    /// </summary>
    bool IAudioProcessorUnitData.IsUnitDataSupported(AudioUnitId unitId) => false;

    void IAudioProcessorUnitData.GetUnitData(AudioUnitId unitId, Stream output) => throw new NotImplementedException();

    void IAudioProcessorUnitData.SetUnitData(AudioUnitId unitId, Stream input) => throw new NotImplementedException();

    protected override bool Initialize(AudioHostApplication host)
    {
        AddAudioInput("Input", SpeakerArrangement.SpeakerStereo);
        AddAudioOutput("Output", SpeakerArrangement.SpeakerStereo);

        return true;
    }

    protected override bool SetBusArrangements(Span<SpeakerArrangement> inputs, Span<SpeakerArrangement> outputs)
    {
        if (inputs is not [SpeakerArrangement.SpeakerMono or SpeakerArrangement.SpeakerStereo] || outputs is not [SpeakerArrangement.SpeakerMono or SpeakerArrangement.SpeakerStereo])
            return false;

        SetArrangement((AudioBusInfo)GetAudioInputBuses()[0], inputs[0]);
        SetArrangement((AudioBusInfo)GetAudioOutputBuses()[0], outputs[0]);

        return true;
    }

    protected override bool OnBusActivate(BusInfo busInfo, bool newActiveState)
    {
        if (busInfo.Direction == BusDirection.Input)
            inputActive = newActiveState;
        else
            outputActive = newActiveState;

        return newActiveState;
    }

    protected override void OnSetupProcessing(in AudioProcessSetupData processSetupData) => Renderer.Prepare(processSetupData.SampleRate, processSetupData.MaxSamplesPerBlock);

    /// <summary>The host starts the plugin. Some stop and start it only to get rid of what still sounds.</summary>
    protected override void OnActivate(bool isActive)
    {
        if (!isActive)
            return;

        CollectorMode.AskForShortPauses();
        Renderer.Reset();
    }

    protected override void SaveState(PortableBinaryWriter writer) => writer.Stream.Write(PluginState.Save(Model));

    protected override void RestoreState(PortableBinaryReader reader) => PluginState.Load(reader.Stream, Model);

    protected override void Process(in AudioProcessData data)
    {
        try
        {
            ReadParameters(data);
            Render(data, passInput: false);
        }
        catch (Exception)
        {
            // NPlug would only tell the host that the block failed, with whatever was in the output left as it is.
            Renderer.Reset();
            Render(data, passInput: true);
        }
    }

    private void ReadParameters(in AudioProcessData data)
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

                renderer.AddPoint(offset, id.Value, value);
                last = value;
            }

            if (double.IsFinite(last) && model.TryGetParameterById(id, out var parameter))
                parameter.NormalizedValue = last;
        }
    }

    private void Render(in AudioProcessData data, bool passInput)
    {
        var frames = data.SampleCount;
        var outLeft = outputActive ? Channel(data.Output, 0, frames) : default;
        var outRight = outputActive ? Channel(data.Output, 1, frames) : default;
        if (outLeft.IsEmpty && outRight.IsEmpty)
        {
            Renderer.Flush();
            return;
        }

        var inLeft = inputActive ? Channel(data.Input, 0, frames) : default;
        var inRight = !inLeft.IsEmpty && data.Input[0].ChannelCount == 1 ? inLeft : inputActive ? Channel(data.Input, 1, frames) : default;
        data.Output[0].SilenceFlags = passInput ? Renderer.PassInput(inLeft, inRight, outLeft, outRight, frames) : Renderer.Render(inLeft, inRight, outLeft, outRight, frames);
    }

    /// <summary>A channel of the first bus. It is empty where the host gives none, for which NPlug's own spans would lie at address zero.</summary>
    private static unsafe Span<float> Channel(scoped in AudioBusData data, int channel, int frames)
    {
        if (data.BusCount <= 0 || frames <= 0)
            return default;

        fixed (AudioBusBuffers* bus = &data[0])
        {
            if (bus == null || channel >= bus->ChannelCount)
                return default;

            var channels = *(float***)((byte*)bus + ChannelListOffset);

            return channels == null || channels[channel] == null ? default : new Span<float>(channels[channel], frames);
        }
    }

    /// <summary>NPlug keeps the arrangement of a bus, tells it to the host, and gives a plugin no way to change it.</summary>
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_SpeakerArrangement")]
    private static extern void SetArrangement(AudioBusInfo bus, SpeakerArrangement arrangement);
}
