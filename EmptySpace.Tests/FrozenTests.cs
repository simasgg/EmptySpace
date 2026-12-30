using System.Collections.Concurrent;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Tests;

/// <summary>What FREEZE holds: the sound as it was, for as long as it is on.</summary>
public class FrozenTests
{
    private const int Block = 4800;

    private static readonly double[] Octaves = [125.0, 250.0, 500.0, 1000.0, 2000.0, 4000.0, 8000.0, 16000.0];

    private static ReverbCore Make(int sampleRate, params (ParamId Id, float Value)[] values)
    {
        var core = new ReverbCore();
        core.EnsureCapacity(Block);
        core.Prepare(sampleRate);
        core.Set(ParamId.Mix, 1f);
        foreach (var (id, value) in values)
            core.Set(id, value);

        return core;
    }

    private static float[] Noise(int length, int seed)
    {
        var random = new Random(seed);

        return [.. Enumerable.Range(0, length).Select(_ => random.NextSingle() - 0.5f)];
    }

    /// <summary>Plays both channels, or silence for a time, and returns the left one.</summary>
    private static float[] Render(ReverbCore core, float[] left, float[] right)
    {
        float[] outLeft = new float[left.Length], outRight = new float[left.Length];
        for (var at = 0; at < left.Length; at += Block)
        {
            var count = Math.Min(Block, left.Length - at);
            core.Process(left.AsSpan(at, count), right.AsSpan(at, count), outLeft.AsSpan(at, count), outRight.AsSpan(at, count));
        }

        return outLeft;
    }

    private static float[] Silence(ReverbCore core, int samples)
    {
        var silence = new float[samples];

        return Render(core, silence, silence);
    }

    /// <summary>The level in every octave, in dB: a band-pass for each.</summary>
    private static double[] Levels(float[] signal, int sampleRate) => Array.ConvertAll(Octaves, hertz =>
    {
        var angle = 2.0 * Math.PI * hertz / sampleRate;
        var alpha = Math.Sin(angle) / 2.82;
        double b = alpha / (1.0 + alpha), a1 = -2.0 * Math.Cos(angle) / (1.0 + alpha), a2 = (1.0 - alpha) / (1.0 + alpha), x1 = 0.0, x2 = 0.0, y1 = 0.0, y2 = 0.0, power = 1e-30;
        foreach (var x in signal)
        {
            var y = b * (x - x2) - a1 * y1 - a2 * y2;
            (x2, x1, y2, y1) = (x1, x, y1, y);
            power += y * y;
        }

        return 10.0 * Math.Log10(power / signal.Length);
    });

    /// <summary>
    /// A tail that moves is read between two samples, and that takes a little of the treble every time. In a tail that never
    /// ends, nothing would be left of it after a minute. Half a decibel in 15 seconds would be too much.
    /// </summary>
    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(96000)]
    public void No_Octave_Fades_From_A_Frozen_Tail(int sampleRate)
    {
        var lost = new ConcurrentQueue<string>();
        (string Name, float Mode, float Depth, float Rate, float Shape)[] cases = [("defaults", 0f, 0.2f, 0.5f, 0f), ("sine, all up", 0f, 1f, 1f, 0f), ("drift, all up", 0f, 1f, 1f, 1f), ("Freeverb", 1f, 0.2f, 0.5f, 0f)];

        Parallel.ForEach(cases, test =>
        {
            var core = Make(sampleRate, (ParamId.Mode, test.Mode), (ParamId.Size, 0.7f), (ParamId.Damping, 0f), (ParamId.ModDepth, test.Depth), (ParamId.ModRate, test.Rate), (ParamId.ModShape, test.Shape));
            Render(core, Noise(sampleRate, 1), Noise(sampleRate, 2));
            core.Set(ParamId.Freeze, 1f);
            Silence(core, sampleRate);

            var before = Levels(Silence(core, 2 * sampleRate), sampleRate);
            Silence(core, 13 * sampleRate);

            var after = Levels(Silence(core, 2 * sampleRate), sampleRate);
            for (var i = 0; i < Octaves.Length; i++)
                if (Math.Abs(after[i] - before[i]) > 0.5)
                    lost.Enqueue($"{test.Name}, {Octaves[i]} Hz: {after[i] - before[i]:0.0} dB");
        });

        Assert.Empty(lost);
    }

    /// <summary>
    /// The taps that move come to rest when FREEZE goes on. On a long way there they would bend the note, and the bend would
    /// come round again and again.
    /// </summary>
    [Theory]
    [InlineData(0.2f, 0.5f)]
    [InlineData(1f, 0f)]
    public void A_Frozen_Note_Is_Not_Bent(float depth, float rate)
    {
        const int sampleRate = 48000, length = 1 << 17;
        const double hertz = 440.0;
        var levels = new double[6];

        // At several moments of the LFO. The note goes on while the reverb freezes: its end would be a click.
        Parallel.For(0, levels.Length, turn =>
        {
            var core = Make(sampleRate, (ParamId.Damping, 0f), (ParamId.ModDepth, depth), (ParamId.ModRate, rate));
            float[] note = [.. Enumerable.Range(0, 3 * sampleRate + turn * 17011).Select(i => (float)(0.5 * Math.Min(1.0, i / (0.5 * sampleRate)) * Math.Sin(2.0 * Math.PI * hertz * i / sampleRate)))];
            Render(core, note[..^sampleRate], note[..^sampleRate]);
            core.Set(ParamId.Freeze, 1f);
            Render(core, note[^sampleRate..], note[^sampleRate..]);

            double[] held = [.. Silence(core, length).Select((sample, i) => sample * (0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / length)))];
            var near = 0.0;
            const int away = 30 * length / sampleRate;
            for (var bin = (int)(hertz * length / sampleRate) - away; bin <= hertz * length / sampleRate + away; bin++)
            {
                var turned = System.Numerics.Complex.Zero;
                for (var i = 0; i < length; i++)
                    turned += System.Numerics.Complex.FromPolarCoordinates(held[i], -2.0 * Math.PI * bin * i / length);

                near += turned.Magnitude * turned.Magnitude * 2.0 / length;
            }

            levels[turn] = 10.0 * Math.Log10(1.0 - near / held.Sum(sample => sample * sample));
        });

        // What lies more than 30 Hz away from the note.
        Assert.InRange(levels.Max(), -200.0, -30.0);
    }

    /// <summary>
    /// A project saved with FREEZE on has nothing to hold yet, and a reverb that also lets nothing in would stay silent. It
    /// takes in two seconds of sound first, however long the silence before them is.
    /// </summary>
    [Theory]
    [InlineData(0f, 0)]
    [InlineData(1f, 0)]
    [InlineData(0f, 5)]
    [InlineData(1f, 5)]
    public void A_Project_Saved_With_Freeze_On_Holds_What_It_Is_Played(float mode, int secondsBefore)
    {
        const int sampleRate = 48000;
        var core = Make(sampleRate, (ParamId.Mode, mode), (ParamId.Freeze, 1f));
        float[] left = Noise(3 * sampleRate, 1), right = Noise(3 * sampleRate, 2);

        // An export prepares the plugin once more, also with a pad that was frozen by hand, and a stop empties it.
        foreach (var again in new Action[] { () => core.Prepare(sampleRate), core.Reset, () => { } })
        {
            Silence(core, secondsBefore * sampleRate);
            var playing = Level(Render(core, left, right)[(2 * sampleRate)..]);
            Silence(core, 20 * sampleRate);
            Assert.InRange(Level(Silence(core, sampleRate)), playing * 0.7, playing * 1.4);

            // And from then on nothing gets in.
            Render(core, Array.ConvertAll(left, sample => 10f * sample), right);
            Assert.InRange(Level(Silence(core, sampleRate)), playing * 0.7, playing * 1.4);
            again();
        }

        static double Level(float[] signal) => Math.Sqrt(signal.Average(sample => (double)sample * sample));
    }

    /// <summary>A hit shortly before the two seconds are over still gets in, and one shortly after that does not.</summary>
    [Theory]
    [InlineData(0f, 44100, true)]
    [InlineData(1f, 44100, false)]
    [InlineData(0f, 96000, false)]
    [InlineData(1f, 96000, true)]
    public void An_Empty_Reverb_Takes_In_Two_Seconds_Of_Sound(float mode, int sampleRate, bool onTheRight)
    {
        Assert.False(Hear(1.8).AsSpan().SequenceEqual(Hear(null)));
        Assert.True(Hear(2.3).AsSpan().SequenceEqual(Hear(null)));

        float[] Hear(double? hit)
        {
            var core = Make(sampleRate, (ParamId.Mode, mode), (ParamId.Freeze, 1f));
            float[] sound = Array.ConvertAll(Noise(3 * sampleRate, 1), sample => 0.1f * sample), none = new float[sound.Length];
            if (hit is { } seconds)
                for (var i = 0; i < sampleRate / 10; i++)
                    sound[(int)(seconds * sampleRate) + i] *= 10f;

            Render(core, onTheRight ? none : sound, onTheRight ? sound : none);

            return Silence(core, sampleRate);
        }
    }

    /// <summary>A reverb that has heard anything at all is not empty: FREEZE holds it at once.</summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void Freeze_Holds_A_Short_Hit_At_Once(float mode)
    {
        const int sampleRate = 48000;
        var held = Make(sampleRate, (ParamId.Mode, mode));
        var alone = Make(sampleRate, (ParamId.Mode, mode));
        float[] hit = Noise(sampleRate / 10, 1), loud = Array.ConvertAll(Noise(3 * sampleRate, 2), sample => 10f * sample);
        Render(held, hit, hit);
        Render(alone, hit, hit);
        held.Set(ParamId.Freeze, 1f);
        alone.Set(ParamId.Freeze, 1f);
        Silence(held, sampleRate);
        Silence(alone, sampleRate);

        Render(held, loud, loud);
        Silence(alone, loud.Length);

        var expected = Silence(alone, sampleRate);
        Assert.Contains(expected, sample => MathF.Abs(sample) > 1e-3f);
        Assert.Equal(expected, Silence(held, sampleRate));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void The_Size_Of_The_Blocks_Makes_No_Difference(float mode)
    {
        const int sampleRate = 44100;
        float[] left = [.. new float[1000], .. Noise(3 * sampleRate, 1)], right = [.. new float[1000], .. Noise(3 * sampleRate, 2)];
        var expected = Render(Make(sampleRate, (ParamId.Mode, mode), (ParamId.Freeze, 1f)), left, right);

        foreach (var block in new[] { 64, 997 })
        {
            var core = Make(sampleRate, (ParamId.Mode, mode), (ParamId.Freeze, 1f));
            float[] outLeft = new float[left.Length], outRight = new float[left.Length];
            for (var at = 0; at < left.Length; at += block)
            {
                var count = Math.Min(block, left.Length - at);
                core.Process(left.AsSpan(at, count), right.AsSpan(at, count), outLeft.AsSpan(at, count), outRight.AsSpan(at, count));
            }

            Assert.True(expected.AsSpan().SequenceEqual(outLeft), $"Blocks of {block} sound different.");
        }
    }
}
