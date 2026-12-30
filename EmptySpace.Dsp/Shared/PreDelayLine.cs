using System.Runtime.CompilerServices;

namespace EmptySpace.Dsp.Shared;

/// <summary>
/// Fractional pre-delay line. The read tap glides toward its target length (one-pole, ~20 ms) and
/// is read with linear interpolation, so automating the pre-delay time sweeps smoothly - like a
/// tape delay - instead of clicking when the tap would otherwise jump. Allocation-free in
/// <see cref="Process"/>; the buffer is sized in <see cref="SetSampleRate"/>.
/// </summary>
internal sealed class PreDelayLine
{
    private const double Landed = 1e-6;

    private float[] buffer = [];
    private int write;

    // In single precision, the glide would get stuck up to eight samples short of its target.
    private double delaySamples;
    private double delaySamplesTarget;
    private float smoothCoeff = 1f;

    public void SetSampleRate(double sampleRate, float maxDelayMs, float smoothTimeSeconds)
    {
        var sr = sampleRate <= 0 ? 44100.0 : sampleRate;
        var maxSamples = (int)MathF.Round((float)(maxDelayMs * sr / 1000.0)) + 1;
        if (buffer.Length != maxSamples)
            buffer = new float[maxSamples];

        smoothCoeff = 1f - MathF.Exp(-1f / (smoothTimeSeconds * (float)sr));
        Clear();
    }

    public void SetDelaySamples(float samples)
    {
        var max = buffer.Length - 1;
        if (max < 0)
        {
            delaySamplesTarget = 0.0;
            return;
        }
        delaySamplesTarget = samples < 0f ? 0f : samples > max ? max : samples;
    }

    public void Clear()
    {
        Array.Clear(buffer);
        write = 0;
        Land();
    }

    /// <summary>Ends the glide: the tap is at its target from the next sample on.</summary>
    public void Land() => delaySamples = delaySamplesTarget;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float Process(float input)
    {
        var len = buffer.Length;
        buffer[write] = input;

        if (delaySamples != delaySamplesTarget)
        {
            delaySamples += (delaySamplesTarget - delaySamples) * smoothCoeff;
            if (Math.Abs(delaySamplesTarget - delaySamples) < Landed)
                delaySamples = delaySamplesTarget;
        }

        var readPos = write - (float)delaySamples;
        if (readPos < 0f)
            readPos += len;

        // A tap less than half a rounding step behind the write position comes out of that sum as len itself, one past
        // the end: where the ring starts again.
        if (readPos >= len)
            readPos = 0f;

        var i0 = (int)readPos;
        var frac = readPos - i0;
        var i1 = i0 + 1;
        if (i1 >= len)
            i1 -= len;

        var output = buffer[i0] + (buffer[i1] - buffer[i0]) * frac;

        if (++write >= len) write = 0;

        return output;
    }
}
