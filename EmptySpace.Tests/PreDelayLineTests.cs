using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Tests;

public class PreDelayLineTests
{
    private const int SampleRate = 44100;
    private const float MaxDelayMs = 250f;
    private const float SmoothTime = 0.02f;

    private static PreDelayLine Make()
    {
        var d = new PreDelayLine();
        d.SetSampleRate(SampleRate, MaxDelayMs, SmoothTime);

        return d;
    }

    [Fact]
    public void ZeroDelay_Is_Passthrough()
    {
        var d = Make();
        d.SetDelaySamples(0f);
        d.Clear();
        for (var i = 0; i < 1000; i++)
        {
            var x = MathF.Sin(i * 0.05f);
            Assert.True(MathF.Abs(x - d.Process(x)) < 1e-6f, $"zero-delay altered sample {i}");
        }
    }

    [Fact]
    public void Static_Delay_Delays_Impulse()
    {
        var d = Make();
        d.SetDelaySamples(100f);
        d.Clear();

        var hit = -1;
        for (var i = 0; i < 300; i++)
        {
            var y = d.Process(i == 0 ? 1f : 0f);
            if (y > 0.5f)
            {
                hit = i;
                break;
            }
        }

        Assert.Equal(100, hit);
    }

    [Fact]
    public void Delay_Sweep_Is_Click_Free()
    {
        const float freq = 441f;
        const float amp = 0.5f;
        var d = Make();
        d.SetDelaySamples(1000f);
        d.Clear();

        var prev = 0f;
        var baseline = 0f;
        for (var i = 0; i < 4000; i++)
        {
            var y = d.Process(amp * MathF.Sin(2f * MathF.PI * freq * i / SampleRate));
            if (i >= 1000)
                baseline = MathF.Max(baseline, MathF.Abs(y - prev));

            prev = y;
        }

        d.SetDelaySamples(1250f);
        var sweepMax = 0f;
        for (var i = 4000; i < 8000; i++)
        {
            var y = d.Process(amp * MathF.Sin(2f * MathF.PI * freq * i / SampleRate));
            sweepMax = MathF.Max(sweepMax, MathF.Abs(y - prev));
            prev = y;
        }

        Assert.True(baseline > 0.02f, $"test setup: expected a lively baseline slew, got {baseline}");
        Assert.True(sweepMax < baseline * 3f, $"delay sweep clicked: sweepMax={sweepMax} vs baseline={baseline} (a jump would be ~{2 * amp})");
    }

    public static TheoryData<int> Rates => [44100, 48000, 88200, 96000, 176400, 192000, 352800, 384000];

    /// <summary>
    /// The length an engine asks for when a host sets this many milliseconds. The value comes as a host sends it, as a
    /// number from 0 to 1: 15 ms are then a hair more than 15, and that hair is what these tests are about.
    /// </summary>
    private static float Samples(int milliseconds, int sampleRate) => (float)(ParameterTable.Get(ParamId.PreDelay).FromNormalized((float)(milliseconds / 200.0)) * (double)sampleRate / 1000.0);

    [Theory]
    [MemberData(nameof(Rates))]
    public void Every_Whole_Millisecond_Is_Held_All_The_Way_Round(int sampleRate)
    {
        const float step = 0.01f;
        var ring = (int)(sampleRate * MaxDelayMs / 1000f) + 2;
        var line = new PreDelayLine();
        line.SetSampleRate(sampleRate, MaxDelayMs, SmoothTime);

        for (var milliseconds = 0; milliseconds <= 200; milliseconds++)
        {
            // As when the host sets the plugin up again: the tap starts at its target, without a glide.
            var delay = Samples(milliseconds, sampleRate);
            line.SetDelaySamples(delay);
            line.Clear();

            var worst = 0f;
            for (var i = 0; i < 2 * ring; i++)
            {
                var output = line.Process(MathF.Sin(i * step));
                if (i > delay + 1f)
                    worst = MathF.Max(worst, MathF.Abs(output - MathF.Sin((i - delay) * step)));
            }

            Assert.True(worst < 1e-3f, $"{milliseconds} ms: {worst} away from the input {delay} samples ago");
        }
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void A_Glide_To_Zero_Ends_On_The_Input_Itself(int sampleRate)
    {
        var line = new PreDelayLine();
        line.SetSampleRate(sampleRate, MaxDelayMs, SmoothTime);

        foreach (var from in new[] { 200, 10, 1 })
        {
            line.SetDelaySamples(Samples(from, sampleRate));
            line.Clear();
            line.SetDelaySamples(0f);

            var last = 2 * sampleRate;
            for (var i = 0; i < last; i++)
            {
                var input = MathF.Sin(i * 0.05f);
                var output = line.Process(input);
                if (i > last - sampleRate / 2 && output != input)
                    Assert.Fail($"from {from} ms, sample {i}: {output} instead of {input}");
            }
        }
    }

    /// <summary>A line that rises by one with every sample comes out as much lower as the tap is behind.</summary>
    [Theory]
    [MemberData(nameof(Rates))]
    public void A_Glide_Takes_As_Long_At_Every_Rate(int sampleRate)
    {
        var line = new PreDelayLine();
        line.SetSampleRate(sampleRate, MaxDelayMs, SmoothTime);
        var start = sampleRate / 4;
        for (var i = 0; i < start; i++)
            line.Process(i);

        var target = sampleRate / 10f;
        line.SetDelaySamples(target);
        var last = start + (int)(SmoothTime * sampleRate) - 1;
        var output = 0f;
        for (var i = start; i <= last; i++)
            output = line.Process(i);

        Assert.Equal(1.0 - Math.Exp(-1.0), (last - output) / target, 2e-3);
    }

    /// <summary>Between two samples, the tap would be the mean of both: a low-pass on everything the reverb gets.</summary>
    [Theory]
    [MemberData(nameof(Rates))]
    public void A_Glide_Ends_On_The_Very_Sample(int sampleRate)
    {
        var line = new PreDelayLine();
        line.SetSampleRate(sampleRate, MaxDelayMs, SmoothTime);
        foreach (var milliseconds in new[] { 10, 200, 100, 0, 40, 30, 200, 10 })
        {
            var delay = milliseconds * sampleRate / 1000f;
            line.SetDelaySamples(delay);
            for (var i = 0; i < sampleRate; i++)
                line.Process(0f);

            // On whole samples, one sample in is one sample out; else it is the two around the delay.
            var before = (int)delay;
            for (var i = 0; i < before + 100; i++)
            {
                var expected = i == before ? 1f - (delay - before) : i == before + 1 ? delay - before : 0f;
                Assert.Equal(expected, line.Process(i == 0 ? 1f : 0f), delay == before ? 0f : 5e-3f);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void A_Glide_Through_Every_Millisecond_Stays_On_The_Signal(int sampleRate)
    {
        var line = new PreDelayLine();
        line.SetSampleRate(sampleRate, MaxDelayMs, SmoothTime);
        var random = new Random(1);
        var loudest = 0f;
        for (var i = 0; i < 400; i++)
        {
            // Up to 200 ms and down again, then anywhere; the last value is not always reached.
            var milliseconds = i <= 200 ? i : random.Next(201);
            line.SetDelaySamples(Samples(milliseconds, sampleRate));
            for (var n = random.Next(sampleRate / 10); n >= 0; n--)
                loudest = MathF.Max(loudest, MathF.Abs(line.Process((n & 64) != 0 ? 0.5f : -0.5f)));
        }

        Assert.Equal(0.5f, loudest);
    }
}
