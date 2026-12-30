using System.Collections.Concurrent;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Tests;

/// <summary>
/// Moved controls. Each glides to its new value and gets there: a value that stops just short of it would leave some of
/// the other engine in the mix and the pre-delay between two samples.
/// </summary>
public class GlideTests
{
    private const int Block = 512;

    private static ReverbCore Make(int sampleRate, params (ParamId Id, float Value)[] values)
    {
        var core = new ReverbCore();
        core.EnsureCapacity(Block);
        core.Prepare(sampleRate);
        foreach (var (id, value) in values)
            core.Set(id, value);

        return core;
    }

    private static float[] Noise(int length, int seed)
    {
        var random = new Random(seed);

        return [.. Enumerable.Range(0, length).Select(_ => random.NextSingle() - 0.5f)];
    }

    /// <summary>Plays both channels and returns the left one and then the right.</summary>
    private static float[] Render(ReverbCore core, float[] left, float[] right)
    {
        var length = left.Length;
        var output = new float[2 * length];
        for (var at = 0; at < length; at += Block)
        {
            var count = Math.Min(Block, length - at);
            core.Process(left.AsSpan(at, count), right.AsSpan(at, count), output.AsSpan(at, count), output.AsSpan(length + at, count));
        }

        return output;
    }

    /// <summary>
    /// Every control but two, moved to an end of its range where it has one that rings out soon. MOD RATE is left out: moved,
    /// the LFO stands at another point of its cycle for good. FREEZE is a case of its own.
    /// </summary>
    private static readonly (ParamId Id, float From, float To)[] Moves =
    [
        (ParamId.Mix, 0.4f, 1f), (ParamId.Mix, 0.4f, 0f), (ParamId.Size, 0.6f, 0f), (ParamId.Size, 0f, 0.05f), (ParamId.Damping, 0.7f, 0f), (ParamId.Damping, 0f, 1f),
        (ParamId.Width, 1f, 0f), (ParamId.Width, 0f, 1f), (ParamId.PreDelay, 10f, 200f), (ParamId.PreDelay, 90f, 0f), (ParamId.PreDelay, 200f, 33.3f),
        (ParamId.Mode, 0f, 1f), (ParamId.Mode, 1f, 0f), (ParamId.Bass, 0.8f, 0.5f), (ParamId.Bass, 0.5f, 0f), (ParamId.ModDepth, 0.2f, 1f), (ParamId.ModDepth, 1f, 0f),
        (ParamId.HighCut, 0.2f, 1f), (ParamId.HighCut, 1f, 0f), (ParamId.LowCut, 0.6f, 0f), (ParamId.LowCut, 0f, 1f), (ParamId.Diffusion, 0.75f, 0f), (ParamId.Diffusion, 0f, 1f),
        (ParamId.ModShape, 0f, 1f), (ParamId.ModShape, 1f, 0f),
    ];

    [Fact]
    public void A_Moved_Control_Ends_Where_A_Project_Saved_With_It_Starts()
    {
        const int sampleRate = 22050;   // half the work
        float[] left = Noise(sampleRate / 2, 1), right = Noise(sampleRate / 2, 2), silence = new float[11 * sampleRate];
        var wrong = new ConcurrentQueue<string>();

        Parallel.ForEach(from move in Moves from mode in new[] { 0f, 1f } where move.Id != ParamId.Mode || mode == 0f select (move, mode), test =>
        {
            var ((id, from, to), mode) = test;
            var moved = Make(sampleRate, (ParamId.Size, 0f), (ParamId.Mode, mode), (id, from));
            var saved = Make(sampleRate, (ParamId.Size, 0f), (ParamId.Mode, mode), (id, to));
            Render(moved, left, right);
            Render(saved, left, right);
            moved.Set(id, to);

            // Until nothing is left of what they played.
            Render(moved, silence, silence);
            Render(saved, silence, silence);

            if (!Render(moved, left, right).AsSpan().SequenceEqual(Render(saved, left, right)))
                wrong.Enqueue($"{id} {from} -> {to} on engine {mode}");
        });

        Assert.Empty(wrong);
    }

    /// <summary>The LFO stands still meanwhile, so for the reverb that time has not been.</summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void Freeze_Leaves_Nothing_Behind_Once_It_Is_Off_Again(float mode)
    {
        const int sampleRate = 22050;
        float[] left = Noise(sampleRate / 2, 1), right = Noise(sampleRate / 2, 2), silence = new float[11 * sampleRate];
        var frozen = Make(sampleRate, (ParamId.Size, 0f), (ParamId.Mode, mode));
        var never = Make(sampleRate, (ParamId.Size, 0f), (ParamId.Mode, mode));
        Render(frozen, left, right);
        Render(never, left, right);

        frozen.Set(ParamId.Freeze, 1f);
        Render(frozen, left, right);
        frozen.Set(ParamId.Freeze, 0f);
        Render(frozen, silence, silence);
        Render(never, silence, silence);

        Assert.True(Render(frozen, left, right).AsSpan().SequenceEqual(Render(never, left, right)));
    }

    /// <summary>
    /// The lows go round with a gain that the bass shelf raises again. Between two values of DECAY, the shelf of the one must
    /// not meet the decay of the other: a tail that is sent back and forth would grow instead.
    /// </summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void A_Fast_Automation_Lets_The_Tail_Die_Away(float mode)
    {
        const int sampleRate = 48000;
        var core = Make(sampleRate, (ParamId.Mix, 1f), (ParamId.Mode, mode), (ParamId.Bass, 1f), (ParamId.Size, 1f));
        var silence = new float[480];
        Render(core, Noise(sampleRate, 1), Noise(sampleRate, 2));

        var start = Play(50);
        Play(400);
        Assert.InRange(Play(50), 0.0, start * 0.03);

        double Play(int steps)
        {
            var power = 0.0;
            for (var step = 0; step < steps; step++)
            {
                core.Set(ParamId.Size, step % 2);
                power += Render(core, silence, silence).Sum(sample => (double)sample * sample);
            }

            return Math.Sqrt(power);
        }
    }

    [Theory]
    [InlineData(0f, 44100)]
    [InlineData(1f, 44100)]
    [InlineData(0f, 192000)]
    [InlineData(1f, 192000)]
    public void Mix_Turned_To_Zero_Is_The_Input_Itself(float mode, int sampleRate)
    {
        float[] left = Noise(sampleRate, 1), right = Noise(sampleRate, 2);
        var core = Make(sampleRate, (ParamId.Mode, mode), (ParamId.Mix, 0.6f));
        Render(core, left, right);

        core.Set(ParamId.Mix, 0f);
        Render(core, left, right);

        Assert.Equal([.. left, .. right], Render(core, left, right));
    }
}
