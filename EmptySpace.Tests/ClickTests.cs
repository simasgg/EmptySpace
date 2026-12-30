using System.Collections.Concurrent;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Tests;

/// <summary>
/// A control that jumps under a held bass note must not click. The note has nothing above 2 kHz, so whatever is heard
/// there afterwards is the click. The older tests compare neighbouring samples and miss most of them.
/// </summary>
public class ClickTests
{
    private const int SampleRate = 44100;
    private const int Block = 512;
    private const double Hertz = 110.0;

    /// <summary>Half a second to fade in without a corner, then the note at −6 dBFS.</summary>
    private static float[] Note(double seconds, double phase)
    {
        var note = new float[(int)(seconds * SampleRate)];
        for (var i = 0; i < note.Length; i++)
        {
            var t = Math.Min(1.0, i / (0.5 * SampleRate));
            note[i] = (float)(0.5 * t * t * t * (10.0 - 15.0 * t + 6.0 * t * t) * Math.Sin(2.0 * Math.PI * Hertz * i / SampleRate + phase));
        }

        return note;
    }

    /// <summary>What lies above 2 kHz: a Butterworth high-pass of the sixth order.</summary>
    private static double[] High(float[] signal)
    {
        var output = Array.ConvertAll(signal, sample => (double)sample);
        const double angle = 2.0 * Math.PI * 2000.0 / SampleRate;
        foreach (var q in new[] { 0.5176, 0.7071, 1.9319 })
        {
            var alpha = Math.Sin(angle) / (2.0 * q);
            var a0 = 1.0 + alpha;
            var b = (1.0 + Math.Cos(angle)) / 2.0 / a0;
            var a1 = -2.0 * Math.Cos(angle) / a0;
            var a2 = (1.0 - alpha) / a0;
            double x1 = 0.0, x2 = 0.0, y1 = 0.0, y2 = 0.0;
            for (var i = 0; i < output.Length; i++)
            {
                var x = output[i];
                var y = b * (x - 2.0 * x1 + x2) - a1 * y1 - a2 * y2;
                (x2, x1, y2, y1) = (x1, x, y1, y);
                output[i] = y;
            }
        }

        return output;
    }

    /// <summary>The loudest 10 ms between two moments, in dBFS.</summary>
    private static double Loudest(double[] left, double[] right, double from, double to)
    {
        const int length = SampleRate / 100;
        var loudest = 1e-30;
        for (var at = (int)(from * SampleRate); at + length <= (int)(to * SampleRate); at += length / 4)
        {
            var power = 0.0;
            for (var i = at; i < at + length; i++)
                power += left[i] * left[i] + right[i] * right[i];

            loudest = Math.Max(loudest, power / (2 * length));
        }

        return 10.0 * Math.Log10(loudest);
    }

    /// <summary>
    /// Holds the note, changes the controls after 1.3 s, and gives the level above 2 kHz in the half second after that, and
    /// from then on. On the plate, a click comes out only when it leaves the delay lines. A first change can come after 0.8 s.
    /// </summary>
    private static (double Click, double Later) Play(double phase, Action<ReverbCore> before, Action<ReverbCore> change, double seconds = 1.9, Action<ReverbCore>? first = null)
    {
        var core = new ReverbCore();
        core.EnsureCapacity(Block);
        core.Prepare(SampleRate);
        core.Set(ParamId.Mix, 1f);
        before(core);
        float[] left = Note(seconds, phase), right = Note(seconds, phase + 1.0), outLeft = new float[left.Length], outRight = new float[left.Length];

        const int firstMoment = SampleRate * 8 / 10, moment = SampleRate * 13 / 10;
        for (var at = 0; at < left.Length;)
        {
            if (at == firstMoment)
                first?.Invoke(core);
            else if (at == moment)
                change(core);

            var count = Math.Min(Block, (at < firstMoment ? firstMoment : at < moment ? moment : left.Length) - at);
            core.Process(left.AsSpan(at, count), right.AsSpan(at, count), outLeft.AsSpan(at, count), outRight.AsSpan(at, count));
            at += count;
        }

        double[] highLeft = High(outLeft), highRight = High(outRight);

        return (Loudest(highLeft, highRight, 1.295, 1.8), Loudest(highLeft, highRight, 1.8, seconds));
    }

    /// <summary>The click depends on where in its wave the note is, by more than 10 dB.</summary>
    private static readonly double[] Phases = [0.0, Math.PI / 4.0, Math.PI / 2.0, 3.0 * Math.PI / 4.0];

    /// <summary>
    /// Every control but PREDELAY from one end to the other. While the pre-delay moves, the note is played faster or slower:
    /// that is a sweep and no click.
    /// </summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void No_Control_Clicks_Under_A_Held_Note(float mode)
    {
        var loud = new ConcurrentQueue<string>();

        Parallel.ForEach(from info in ParameterTable.All where info.Id != ParamId.PreDelay from up in new[] { true, false } from phase in Phases select (info, up, phase), test =>
        {
            var (info, up, phase) = test;
            float from = up ? info.Min : info.Max, to = up ? info.Max : info.Min;

            // DIFFUSE is the loudest of those that always glided: the all-passes it closes are full of the note. DAMPING takes
            // little from a bass note, so its clicks are quieter, too.
            var limit = info.Id switch
            {
                ParamId.Diffusion => -68.0,
                ParamId.Damping => -94.0,
                _ => -74.0,
            };
            var (click, _) = Play(phase, core =>
            {
                core.Set(ParamId.Mode, mode);
                core.Set(info.Id, from);
            }, core => core.Set(info.Id, to));

            if (click > limit)
                loud.Enqueue($"{info.Id} {from} -> {to}: {click:0.0} dBFS");
        });

        Assert.Empty(loud);
    }

    [Fact]
    public void No_Preset_Clicks_Under_A_Held_Note()
    {
        var loud = new ConcurrentQueue<string>();

        Parallel.ForEach(from before in ReverbPresets.All from after in ReverbPresets.All where before != after from phase in Phases select (before, after, phase), test =>
        {
            var (before, after, phase) = test;
            var (click, _) = Play(phase, core => Choose(core, before), core => Choose(core, after));
            if (click > -74.0)
                loud.Enqueue($"{before.Name} -> {after.Name}: {click:0.0} dBFS");
        });

        Assert.Empty(loud);

        static void Choose(ReverbCore core, ReverbPreset preset)
        {
            foreach (var info in ParameterTable.All.Where(info => info.Id != ParamId.PreDelay))
                core.Set(info.Id, preset.ValueOf(info.Id));
        }
    }

    /// <summary>What FREEZE catches goes round for good: also a click of its own.</summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void Freeze_Holds_The_Note_And_No_Click(float mode)
    {
        foreach (var phase in Phases)
        {
            var (click, later) = Play(phase, core => core.Set(ParamId.Mode, mode), core => core.Set(ParamId.Freeze, 1f), 4.0);
            Assert.InRange(click, -200.0, -80.0);
            Assert.InRange(later, -200.0, -80.0);
        }
    }

    /// <summary>The moving taps rest under FREEZE. If DEPTH is moved meanwhile, they have a long way to go when it is off again.</summary>
    [Fact]
    public void A_Depth_Moved_Under_Freeze_Does_Not_Click_Afterwards()
    {
        foreach (var phase in Phases)
        {
            var (click, _) = Play(phase, core => core.Set(ParamId.ModDepth, 1f), core => core.Set(ParamId.Freeze, 0f), first: core =>
            {
                core.Set(ParamId.Freeze, 1f);
                core.Set(ParamId.ModDepth, 0f);
            });
            Assert.InRange(click, -200.0, -74.0);
        }
    }
}
