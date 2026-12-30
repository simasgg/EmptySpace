using System.Collections.Concurrent;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Tests;

/// <summary>The tail both plugins tell their host. It must not be over before the sound is.</summary>
public class ReverbTailTests
{
    private const int SampleRate = 24000;   // half the work, and the tail does not depend on it
    private const int Part = SampleRate / 20;

    /// <summary>
    /// The seconds from the end of a sound until all that follows is 60 dB down, in steps of 50 ms. Below 40 Hz nothing is
    /// heard, and nothing counts.
    /// </summary>
    private static double Measure(float[] values)
    {
        const int playing = 20;
        var core = new ReverbCore();
        core.EnsureCapacity(Part);
        core.Prepare(SampleRate);
        foreach (var info in ParameterTable.All)
            core.Set(info.Id, info.Id == ParamId.Mix ? 1f : values[info.Index]);

        var random = new Random(1);
        float[] left = new float[Part], right = new float[Part], outLeft = new float[Part], outRight = new float[Part];
        double lowLeft = 0.0, lowRight = 0.0;
        Rumble filterLeft = new(), filterRight = new();
        var powers = new List<double>();
        for (var part = 0; part < playing + (ReverbTail.Seconds(values) + 1.0) * 20; part++)
        {
            for (var i = 0; i < Part; i++)
            {
                left[i] = part < playing ? Sound(ref lowLeft) : 0f;
                right[i] = part < playing ? Sound(ref lowRight) : 0f;
            }

            core.Process(left, right, outLeft, outRight);
            var power = 0.0;
            for (var i = 0; i < Part; i++)
                power += Math.Pow(filterLeft.Remove(outLeft[i]), 2) + Math.Pow(filterRight.Remove(outRight[i]), 2);

            powers.Add(power);
        }

        var loudest = powers.Max();

        return (powers.FindLastIndex(power => power > loudest * 1e-6) + 1 - playing) / 20.0;

        // Noise with as much in the lows as music has.
        float Sound(ref double low)
        {
            low += 0.04 * (random.NextDouble() - 0.5 - low);

            return (float)(3.0 * low + 0.2 * (random.NextDouble() - 0.5));
        }
    }

    /// <summary>Takes out what is below 40 Hz: a Butterworth high-pass of the second order.</summary>
    private sealed class Rumble
    {
        private double x1, x2, y1, y2;

        public double Remove(double x)
        {
            const double angle = 2.0 * Math.PI * 40.0 / SampleRate;
            var alpha = Math.Sin(angle) / Math.Sqrt(2.0);
            var a0 = 1.0 + alpha;
            var y = ((1.0 + Math.Cos(angle)) / 2.0 * (x - 2.0 * x1 + x2) + 2.0 * Math.Cos(angle) * y1 - (1.0 - alpha) * y2) / a0;
            (x2, x1, y2, y1) = (x1, x, y1, y);

            return y;
        }
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void It_Is_Never_Shorter_Than_The_Sound(float mode)
    {
        // Every second setting has its knobs only at the ends, in the middle or on the default, where the extremes are. The
        // longest tails, of up to two minutes, take the most time and are no closer to the limit.
        var random = new Random(5);
        var settings = Enumerable.Range(0, 100).Select(k => ParameterTable.All.Select(info => info.Id switch
        {
            ParamId.Mode => mode,
            ParamId.Freeze => 0f,
            _ when k % 2 == 0 => info.FromNormalized(random.NextSingle()),
            _ => new[] { info.Min, info.Max, info.Default, info.FromNormalized(0.5f) }[random.Next(4)],
        }).ToArray()).Where(values => ReverbTail.Seconds(values) < 20.0).ToArray();
        Assert.InRange(settings.Length, 60, 100);
        var cut = new ConcurrentQueue<string>();

        Parallel.ForEach(settings, values =>
        {
            var real = Measure(values);
            if (real > ReverbTail.Seconds(values))
                cut.Enqueue($"{real:0.00} s, but {ReverbTail.Seconds(values):0.00} s with {string.Join(", ", ParameterTable.All.Select(info => $"{info.Id} {values[info.Index]:0.##}"))}");
        });

        Assert.Empty(cut);
    }

    [Fact]
    public void For_A_Preset_It_Is_Not_Much_Longer_Either()
    {
        Parallel.ForEach(ReverbPresets.All, preset =>
        {
            float[] values = [.. ParameterTable.All.Select(info => preset.ValueOf(info.Id))];

            Assert.InRange(ReverbTail.Seconds(values) / Measure(values), 1.0, 2.0);
        });
    }

    [Fact]
    public void It_Has_No_End_While_Freeze_Is_On()
    {
        var values = ParameterTable.CreateDefaults();
        Assert.InRange(ReverbTail.Seconds(values), 3.0, 6.0);

        values[(int)ParamId.Freeze] = 1f;

        Assert.Equal(double.PositiveInfinity, ReverbTail.Seconds(values));
    }
}
