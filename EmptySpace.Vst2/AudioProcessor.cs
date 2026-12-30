using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;
using EmptySpace.Vst2.Parameters;
using Jacobi.Vst.Core;
using Jacobi.Vst.Plugin.Framework;
using Jacobi.Vst.Plugin.Framework.Plugin;

namespace EmptySpace.Vst2;

/// <summary>
/// Bridges the host's audio callback to <see cref="ReverbCore"/>, the audio path both plugin formats
/// share (both engines, the ~40 ms Mode crossfade, the soft bypass). The host calls
/// <see cref="Process"/> on the audio thread, so the steady-state path is allocation-free: each block
/// hands the core the parameters' values (it applies only what changed) and the host's buffers
/// as spans; the core's scratch is (re)sized only when the sample rate or block size changes, both
/// delivered off the audio thread. An exception costs its block the reverb and no more: the dry input
/// goes out, and the next block starts with an empty core.
///
/// The core goes with the end of the plugin (<see cref="Dispose"/>): VST.NET holds a closed plugin for good, and all
/// but some kilobytes of it are the core's delay lines. A block that comes later all the same passes its input on.
/// </summary>
internal sealed class AudioProcessor(ReverbParameters parameters) : VstPluginAudioProcessor(AudioInputCount, AudioOutputCount, tailSize: 0, noSoundInStop: false), IVstPluginAudioProcessor, IVstPluginBypass, IDisposable
{
    private const int AudioInputCount = 2;
    private const int AudioOutputCount = 2;

    private readonly ReverbParameters parameters = parameters ?? throw new ArgumentNullException(nameof(parameters));
    private ReverbCore? core = new();

    public bool Bypass
    {
        get => core?.Bypass ?? false;
        set => core?.Bypass = value;
    }

    public override float SampleRate
    {
        get => base.SampleRate;
        set
        {
            if (!ReverbCore.IsSampleRate(value))
                return;

            base.SampleRate = value;
            core?.Prepare(value);
        }
    }

    /// <summary>
    /// The tail at the present settings, in samples. The base class knows only a fixed one, hence the interface once more.
    /// VST2 has no value for an endless tail; the largest number is what hosts take for it.
    /// </summary>
    int IVstPluginAudioProcessor.TailSize
    {
        get
        {
            Span<float> values = stackalloc float[ParameterTable.Count];
            for (var i = 0; i < values.Length; i++)
                values[i] = parameters.Value((ParamId)i);

            return (int)Math.Min(int.MaxValue, Math.Ceiling(ReverbTail.Seconds(values) * SampleRate));
        }
    }

    public override int BlockSize
    {
        get => base.BlockSize;
        set
        {
            if (!ReverbCore.IsBlockSize(value))
                return;

            base.BlockSize = value;
            core?.EnsureCapacity(value);
        }
    }

    /// <summary>Drops the tail, and every glide: the next block starts as the first one after loading does.</summary>
    public void Reset() => core?.Reset();

    public void Dispose() => core = null;

    public override void Process(VstAudioBuffer[] inChannels, VstAudioBuffer[] outChannels)
    {
        try
        {
            ProcessBlock(inChannels, outChannels);
        }
        catch (Exception)
        {
            // VST.NET would answer it with a message box on the audio thread, one for every block, and the host hangs behind it.
            Reset();
            PassInput(inChannels, outChannels);
        }
    }

    private void ProcessBlock(VstAudioBuffer[] inChannels, VstAudioBuffer[] outChannels)
    {
        if (core is not { } reverb)
        {
            PassInput(inChannels, outChannels);
            return;
        }

        for (var i = 0; i < parameters.Count; i++)
            reverb.Set((ParamId)i, parameters.Value((ParamId)i));

        VstAudioBuffer outL = outChannels[0], outR = outChannels[1];
        var count = outL.SampleCount;
        reverb.Process(inChannels[0].AsReadOnlySpan()[..count], inChannels[1].AsReadOnlySpan()[..count], outL.AsSpan(), outR.AsSpan());
    }

    private static void PassInput(VstAudioBuffer[] inChannels, VstAudioBuffer[] outChannels)
    {
        for (var channel = 0; channel < outChannels.Length; channel++)
            ReverbCore.PassInput(channel < inChannels.Length ? inChannels[channel].AsReadOnlySpan() : default, outChannels[channel].AsSpan());
    }
}
