using System.Collections.Concurrent;
using EmptySpace.Dsp.Freeverb;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Plate;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Tests;

/// <summary>
/// The same settings are the same reverb at every sample rate: as loud, as long, moved as far and as fast, cut at the same
/// frequency. The numbers are the released sound's. Two things do not follow the rate, and are kept out of it: the damping
/// filters let more treble through at the higher rates, so DAMPING is at 0, and Freeverb's right side is behind its left by
/// a number of samples, which takes 2 % off the decay there.
/// </summary>
public class SampleRateTests
{
    private static readonly int[] Rates = [44100, 48000, 88200, 96000, 176400, 192000, 352800, 384000];
    private static readonly ReverbMode[] Engines = [ReverbMode.Plate, ReverbMode.Freeverb];

    /// <summary>Measures the engines at every rate, all at the same time, and tells what is not as expected.</summary>
    private static void AtEveryRate(IEnumerable<ReverbMode> modes, Func<ReverbMode, int, IEnumerable<(string What, double Found, double Expected, double Within)>> measure)
    {
        var wrong = new ConcurrentQueue<string>();
        Parallel.ForEach(from mode in modes from rate in Rates select (mode, rate), test =>
        {
            foreach (var (what, found, expected, within) in measure(test.mode, test.rate))
            {
                if (!(Math.Abs(found - expected) <= within))
                    wrong.Enqueue($"{test.mode} at {test.rate} Hz, {what}: {found:0.000} instead of {expected:0.000}");
            }
        });

        Assert.Empty(wrong);
    }

    /// <summary>An engine with a short tail and nothing dry, but for the values given.</summary>
    private static ReverbEngine Engine(ReverbMode mode, int rate, params (ParamId Id, float Value)[] values)
    {
        ReverbEngine engine = mode == ReverbMode.Plate ? new PlateReverbEngine() : new FreeverbEngine();
        foreach (var (id, value) in ((ParamId Id, float Value)[])[(ParamId.Mix, 1f), (ParamId.PreDelay, 0f), (ParamId.Size, 0f), (ParamId.Damping, 0f), .. values])
            engine.Set(id, value);

        engine.Prepare(rate);

        return engine;
    }

    private static (float[] Left, float[] Right) Play(ReverbEngine engine, float[] sound)
    {
        float[] left = [.. sound], right = [.. sound];
        engine.Process(left, right, sound.Length);

        return (left, right);
    }

    /// <summary>A pulse of a millisecond without corners: it has nothing above 2 kHz, so it is the same sound at every rate.</summary>
    private static float[] Pulse(int rate, double seconds)
    {
        var pulse = new float[(int)(seconds * rate)];
        var length = rate / 1000;
        for (var i = 0; i < length; i++)
            pulse[i] = (float)(0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / length));

        return pulse;
    }

    private static float[] Tone(int rate, double hertz, double seconds) => [.. Enumerable.Range(0, (int)(seconds * rate)).Select(i => (float)Math.Sin(2.0 * Math.PI * hertz * i / rate))];

    private static double Energy(ReadOnlySpan<float> sound)
    {
        var sum = 0.0;
        foreach (var sample in sound)
            sum += (double)sample * sample;

        return sum;
    }

    private static double Decibels(double energy) => 10.0 * Math.Log10(energy);

    /// <summary>The middle of the energy, in milliseconds. It moves with every delay the sound goes through.</summary>
    private static double Centre(float[] sound, int rate)
    {
        var sum = 0.0;
        for (var i = 0; i < sound.Length; i++)
            sum += i * (double)sound[i] * sound[i];

        return sum / Energy(sound) / rate * 1000.0;
    }

    /// <summary>The time a tail takes to fall by 60 dB, from the way between -5 and -35 dB.</summary>
    private static double DecaySeconds(float[] sound, int rate)
    {
        var left = Energy(sound);
        double high = left * Math.Pow(10.0, -0.5), low = left * Math.Pow(10.0, -3.5);
        int from = 0, to = 0;
        for (var i = 0; i < sound.Length; i++)
        {
            left -= (double)sound[i] * sound[i];
            if (left > high)
                from = i;

            if (left > low)
                to = i;
        }

        return 2.0 * (to - from) / rate;
    }

    [Theory]
    [InlineData(ReverbMode.Plate, 0.5f, -26.85, 163.8, 1.518)]
    [InlineData(ReverbMode.Plate, 1f, -20.95, 407.4, 5.525)]
    [InlineData(ReverbMode.Freeverb, 0.5f, -38.45, 90.6, 0.659)]
    [InlineData(ReverbMode.Freeverb, 1f, -35.65, 167.6, 2.280)]
    public void A_Pulse_Comes_Back_As_Loud_And_As_Long(ReverbMode engine, float bass, double decibels, double centre, double seconds) => AtEveryRate([engine], (mode, rate) =>
    {
        var (left, right) = Play(Engine(mode, rate, (ParamId.Bass, bass)), Pulse(rate, 4.0 * seconds / 3.0));

        return new[] { ("left", left), ("right", right) }.SelectMany(side => new[]
        {
            ($"{side.Item1} level", Decibels(Energy(side.Item2) / rate), decibels, 0.2),
            ($"{side.Item1} centre", Centre(side.Item2, rate), centre, 0.01 * centre),
            ($"{side.Item1} decay", DecaySeconds(side.Item2, rate), seconds, 0.015 * seconds),
        });
    });

    /// <summary>How much of the tail is another one than with a still tank.</summary>
    [Theory]
    [InlineData(0f, -2.0)]
    [InlineData(1f, -7.1)]
    public void The_Lfo_Moves_The_Tail_As_Far(float shape, double decibels) => AtEveryRate([ReverbMode.Plate], (mode, rate) =>
    {
        var pulse = Pulse(rate, 1.5);
        var still = Play(Engine(mode, rate, (ParamId.ModDepth, 0f)), pulse).Left;
        var moved = Play(Engine(mode, rate, (ParamId.ModDepth, 0.1f), (ParamId.ModRate, 0.2f), (ParamId.ModShape, shape)), pulse).Left;

        return [("moved", Decibels(Energy([.. still.Zip(moved, (a, b) => a - b)]) / Energy(still)), decibels, 0.15)];
    });

    /// <summary>A held tone gets louder and softer with the LFO: at 2 Hz it is the same again after half a second, and not after a quarter.</summary>
    [Fact]
    public void The_Lfo_Moves_The_Tail_As_Fast() => AtEveryRate([ReverbMode.Plate], (mode, rate) =>
    {
        var held = Play(Engine(mode, rate, (ParamId.ModDepth, 0.3f), (ParamId.ModRate, (float)((Math.Log10(2.0) + 1.0) / 2.0))), Tone(rate, 1000.0, 2.5)).Left;
        double[] levels = [.. Enumerable.Range(0, 250).Select(part => Math.Sqrt(Energy(held.AsSpan(part * rate / 100, rate / 100))))];

        return [("after half a second", Change(50), 0.0, 0.02), ("after a quarter", Change(25), 0.62, 0.1)];

        // From where the tail of the beginning is gone.
        double Change(int parts) => Enumerable.Range(150, 50).Sum(part => Math.Abs(levels[part + parts] - levels[part])) / levels[150..200].Sum();
    });

    [Fact]
    public void The_Cuts_Are_At_The_Frequency_They_Show() => AtEveryRate(Engines, (mode, rate) =>
        from cut in new[] { (Id: ParamId.HighCut, Hertz: 4472.1), (Id: ParamId.LowCut, Hertz: 141.4) }
        let tone = Tone(rate, cut.Hertz, 0.6)
        let open = Play(Engine(mode, rate, (ParamId.ModDepth, 0f)), tone)
        let closed = Play(Engine(mode, rate, (ParamId.ModDepth, 0f), (cut.Id, 0.5f)), tone)
        from side in new[] { (Name: "left", Open: open.Left, Closed: closed.Left), (Name: "right", Open: open.Right, Closed: closed.Right) }
        select ($"{cut.Id} {side.Name}", Decibels(Energy(side.Closed.AsSpan(tone.Length / 2)) / Energy(side.Open.AsSpan(tone.Length / 2))), -3.01, 0.2));

    [Fact]
    public void The_Pre_Delay_Is_As_Long_As_It_Shows() => AtEveryRate(Engines, (mode, rate) =>
    {
        var click = new float[rate / 2];
        click[0] = 1f;

        return [("the first echo at 200 ms", (First(200f) - First(0f)) * 1000.0 / rate, 200.0, 0.03)];

        int First(float milliseconds) => Array.FindIndex(Play(Engine(mode, rate, (ParamId.PreDelay, milliseconds)), click).Left, sample => MathF.Abs(sample) > 1e-4f);
    });

    /// <summary>What is held goes on for 200 ms before the reverb of it is heard. Until then the output is the gain of the dry sound.</summary>
    [Fact]
    public void Glides_Take_Their_Time_And_No_Other() => AtEveryRate([ReverbMode.Plate], (_, rate) =>
    {
        var time = Math.Exp(-1.0);
        var dry = Turn(0f, core => core.Set(ParamId.Mix, 1f), 0.02);
        var bypass = Turn(1f, core => core.Bypass = true, 0.02);

        // The engines give another part of the same held sound each. Between the two, the crossfade is the only thing that moves.
        var fade = new ReverbCore();
        fade.Prepare(rate);
        fade.Set(ParamId.Mix, 1f);
        fade.Set(ParamId.Size, 0f);
        var plate = Hold(fade, 3.0);
        fade.Set(ParamId.Mode, 1f);
        var between = Hold(fade, 0.04);
        var freeverb = Hold(fade, 1.0);

        return [("MIX after 20 ms", dry, time, 0.005), ("bypass after 20 ms", 1.0 - bypass, time, 0.005), ("ENGINE after 40 ms", (between - freeverb) / (plate - freeverb), time, 0.005)];

        double Turn(float mix, Action<ReverbCore> change, double seconds)
        {
            var core = new ReverbCore();
            core.Prepare(rate);
            core.Set(ParamId.Mix, mix);
            core.Set(ParamId.PreDelay, 200f);
            Hold(core, 0.01);
            change(core);

            return Hold(core, seconds);
        }

        double Hold(ReverbCore core, double seconds)
        {
            float[] held = [.. Enumerable.Repeat(1f, (int)(seconds * rate))], right = new float[held.Length], left = new float[held.Length];
            core.Process(held, held, left, right);

            return left[^1];
        }
    });
}
