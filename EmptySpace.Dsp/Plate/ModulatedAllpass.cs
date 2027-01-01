using System.Runtime.CompilerServices;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Dsp.Plate;

/// <summary>
/// A Schroeder all-pass whose delay length is modulated by an LFO (read with linear interpolation, which
/// takes some treble away between two samples). This is the plate tank's first decay diffuser — the
/// modulation continuously detunes the recirculating signal, giving the tail its subtle movement / lush
/// shimmer and breaking up metallic ringing.
/// </summary>
internal sealed class ModulatedAllpass
{
    private readonly PlateDelay delay = new();
    private int baseDelay;
    public float Gain;

    public void SetSize(int delaySamples, int excursion)
    {
        baseDelay = delaySamples;
        delay.SetSize(delaySamples + excursion + 2);
    }

    public void Clear() => delay.Clear();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float Process(float input, float modOffset)
    {
        var delayed = delay.TapInterpolated(baseDelay + modOffset);
        var v = DspHelper.Undenormalize(input + Gain * delayed);
        delay.Push(v);

        return delayed - Gain * v;
    }
}
