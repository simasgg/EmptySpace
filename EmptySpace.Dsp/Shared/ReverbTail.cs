using EmptySpace.Dsp.Freeverb;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Plate;

namespace EmptySpace.Dsp.Shared;

/// <summary>
/// How long the reverb goes on after its input stops. Both plugins tell the host: it renders that much after the end of a
/// song, and may let a silent plugin rest after it.
/// </summary>
public static class ReverbTail
{
    /// <summary>
    /// The time until all that can be heard is 60 dB down, at these plain values (by <see cref="ParamId"/>). A little long
    /// and never too short, and without an end while FREEZE is on.
    /// </summary>
    public static double Seconds(ReadOnlySpan<float> values)
    {
        if (ParameterTable.SwitchOn(values[(int)ParamId.Freeze]))
            return double.PositiveInfinity;

        float size = values[(int)ParamId.Size], bass = values[(int)ParamId.Bass];
        var decay = ParameterTable.SwitchOn(values[(int)ParamId.Mode]) ? FreeverbEngine.DecaySeconds(size, bass) : PlateReverbEngine.DecaySeconds(size, bass);

        return decay + values[(int)ParamId.PreDelay] / 1000.0;
    }

    /// <summary>
    /// The time in which a loop falls by 60 dB that multiplies by <paramref name="gain"/> once every
    /// <paramref name="seconds"/>. BASS makes it that much longer for the lows; below 1 X, the rest lasts longest.
    /// </summary>
    internal static double DecaySeconds(double seconds, double gain, float bass) => seconds * 3.0 / -Math.Log10(gain) * Math.Max(1.0, DspHelper.BassMultiplier(bass));
}
