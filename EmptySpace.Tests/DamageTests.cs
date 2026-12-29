using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using EmptySpace.Dsp.Freeverb;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Plate;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Tests;

/// <summary>
/// What a broken plugin before this one, a damaged file or a broken automation lane can send. A reverb feeds its output
/// back into itself, so one sample that is no number would stay in it for good. Such a sample counts as silence, such
/// a parameter value is ignored, and an engine that went bad all the same is emptied before anyone hears it.
/// </summary>
public class DamageTests
{
    private const int SampleRate = 48000;
    private const int Block = 512;
    private const int Blocks = 100;

    private static readonly float[] BadSamples = [float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1e30f, -1e30f, 1.8e38f, 1001f, -1001f];

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "plate")]
    private static extern ref readonly PlateReverbEngine Plate(ReverbCore core);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "freeverb")]
    private static extern ref readonly FreeverbEngine Freeverb(ReverbCore core);

    private static ReverbCore Make(ReverbMode mode)
    {
        var core = new ReverbCore();
        core.EnsureCapacity(Block);
        core.Prepare(SampleRate);
        core.Set(ParamId.Mode, (float)mode);

        return core;
    }

    private static (float[] Left, float[] Right) Signal()
    {
        var random = new Random(1);
        var left = new float[Blocks * Block];
        var right = new float[Blocks * Block];
        for (var i = 0; i < left.Length; i++)
        {
            left[i] = random.NextSingle() - 0.5f;
            right[i] = random.NextSingle() - 0.5f;
        }

        return (left, right);
    }

    /// <summary>Plays the signal block by block, both channels into one array; <paramref name="before"/> runs before each block.</summary>
    private static float[] Render(ReverbCore core, (float[] Left, float[] Right) input, Action<int>? before = null)
    {
        var length = input.Left.Length;
        var output = new float[2 * length];
        for (var block = 0; block < Blocks; block++)
        {
            before?.Invoke(block);
            var at = block * Block;
            core.Process(input.Left.AsSpan(at, Block), input.Right.AsSpan(at, Block), output.AsSpan(at, Block), output.AsSpan(length + at, Block));
        }

        return output;
    }

    public static TheoryData<ReverbMode, bool> EnginesAndBypass => new() { { ReverbMode.Plate, false }, { ReverbMode.Freeverb, false }, { ReverbMode.Plate, true } };

    [Theory]
    [MemberData(nameof(EnginesAndBypass))]
    public void A_Sample_That_Is_No_Sound_Counts_As_Silence(ReverbMode mode, bool bypass)
    {
        // Into the left channel, into the right one and into both at once.
        (int Left, int Right)[] places = [(5000, 9000), (20000, 20000), (30000, 40000)];
        var silenced = Signal();
        foreach (var (left, right) in places)
        {
            silenced.Left[left] = 0f;
            silenced.Right[right] = 0f;
        }

        var expected = Render(Core(), silenced);
        foreach (var bad in BadSamples)
        {
            var damaged = Signal();
            foreach (var (left, right) in places)
            {
                damaged.Left[left] = bad;
                damaged.Right[right] = bad;
            }

            var heard = Render(Core(), damaged);

            Assert.True(heard.All(float.IsFinite), $"{bad} reaches the output.");
            Assert.True(heard.AsSpan().SequenceEqual(expected), $"{bad} does not count as silence.");
        }

        ReverbCore Core()
        {
            var core = Make(mode);
            core.Bypass = bypass;

            return core;
        }
    }

    [Fact]
    public void The_Loudest_Sound_There_Is_Passes_A_Bypass_Untouched()
    {
        var core = Make(ReverbMode.Plate);
        core.Bypass = true;
        var input = Signal();
        for (var i = 0; i < input.Left.Length; i += 7)
            input.Left[i] = i % 2 == 0 ? 1000f : -1000f;

        var output = Render(core, input);

        Assert.Equal(input.Left[SampleRate..], output[SampleRate..input.Left.Length]);
    }

    /// <summary>A thousand times the level is a thousand times the output: with the longest tail, too, nothing is cut off as a fault.</summary>
    [Theory]
    [InlineData(ReverbMode.Plate)]
    [InlineData(ReverbMode.Freeverb)]
    public void The_Loudest_Sound_There_Is_Is_No_Fault(ReverbMode mode)
    {
        var (left, right) = Signal();
        for (var i = 0; i < left.Length; i++)
        {
            left[i] = 2f * left[i];
            right[i] = 2f * right[i];
        }

        var expected = Render(Core(), (left, right));
        var peak = 1000f * expected.Max(MathF.Abs);
        var heard = Render(Core(), ([.. left.Select(sample => 1000f * sample)], [.. right.Select(sample => 1000f * sample)]));

        for (var i = 0; i < heard.Length; i++)
            Assert.Equal(1000f * expected[i], heard[i], 1e-3f * peak);

        ReverbCore Core()
        {
            var core = Make(mode);
            core.Set(ParamId.Mix, 1f);
            core.Set(ParamId.Size, 1f);
            core.Set(ParamId.Bass, 1f);
            core.Set(ParamId.Damping, 0f);

            return core;
        }
    }

    [Theory]
    [InlineData(ReverbMode.Plate)]
    [InlineData(ReverbMode.Freeverb)]
    public void A_Parameter_Value_That_Is_No_Number_Changes_Nothing(ReverbMode mode)
    {
        var input = Signal();
        var expected = Render(Make(mode), input);
        foreach (var info in ParameterTable.All)
        {
            foreach (var bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                var core = Make(mode);
                var kept = core.Get(info.Id);

                var heard = Render(core, input, block =>
                {
                    if (block == 10)
                        core.Set(info.Id, bad);
                });

                Assert.True(heard.AsSpan().SequenceEqual(expected), $"{info.Id} = {bad} changes the sound.");
                Assert.Equal(kept, core.Get(info.Id));
            }
        }
    }

    [Theory]
    [InlineData(ReverbMode.Plate, float.NaN)]
    [InlineData(ReverbMode.Plate, float.PositiveInfinity)]
    [InlineData(ReverbMode.Plate, 1e30f)]
    [InlineData(ReverbMode.Freeverb, float.NaN)]
    [InlineData(ReverbMode.Freeverb, float.NegativeInfinity)]
    [InlineData(ReverbMode.Freeverb, 1e30f)]
    public void An_Engine_That_Went_Bad_Is_Emptied_Before_Anyone_Hears_It(ReverbMode mode, float bad)
    {
        // Also while the other engine plays: switched off, a bad engine is still in the mix.
        foreach (var heardMode in new[] { ReverbMode.Plate, ReverbMode.Freeverb })
        {
            var core = Make(heardMode);
            core.Set(ParamId.Mix, 1f);

            var output = Render(core, Signal(), block =>
            {
                if (block != 50)
                    return;

                // Past the core's check of its input, with a pre-delay of 10 ms still to go.
                var left = new float[Block];
                left[0] = bad;
                IReverbEngine engine = mode == ReverbMode.Plate ? Plate(core) : Freeverb(core);
                engine.Process(left, new float[Block], Block);
            });

            Assert.True(output.All(sample => MathF.Abs(sample) < 100f), $"{bad} in the {mode} while the {heardMode} plays reaches the output.");
            Assert.True(output[(60 * Block)..(70 * Block)].Max(MathF.Abs) > 0.01f, "The reverb is not back within 0.1 s.");
        }
    }

    [Fact]
    public void The_Input_Is_Passed_On_And_Silence_Where_The_Host_Gave_None()
    {
        float[] input = [0.5f, float.NaN, -0.25f, 1e30f], output = [7f, 7f, 7f, 7f];
        ReverbCore.PassInput(input, output);
        Assert.Equal([0.5f, 0f, -0.25f, 0f], output);

        Array.Fill(output, 7f);
        ReverbCore.PassInput(input.AsSpan(0, 2), output);
        Assert.Equal(new float[4], output);

        Array.Fill(output, 7f);
        ReverbCore.PassInput(MemoryMarshal.CreateReadOnlySpan(ref Unsafe.NullRef<float>(), 4), output);
        Assert.Equal(new float[4], output);

        ReverbCore.PassInput(input, MemoryMarshal.CreateSpan(ref Unsafe.NullRef<float>(), 4));
    }

    [Fact]
    public void A_Reset_Brings_Back_A_Core_That_Throws()
    {
        var core = Make(ReverbMode.Plate);
        BrokenCore.Break(core);
        Assert.Throws<IndexOutOfRangeException>(() => Render(core, Signal()));
        Assert.Throws<IndexOutOfRangeException>(() => Render(core, Signal()));

        core.Reset();

        Assert.True(Render(core, Signal()).All(float.IsFinite));
    }

    [Theory]
    [InlineData(ReverbMode.Plate)]
    [InlineData(ReverbMode.Freeverb)]
    public void A_Reset_Leaves_No_Tail(ReverbMode mode)
    {
        var core = Make(mode);
        core.Set(ParamId.Mix, 1f);
        core.Set(ParamId.Size, 1f);
        Assert.Contains(Render(core, Signal())[^Block..], sample => MathF.Abs(sample) > 0.01f);

        core.Reset();

        Assert.All(Render(core, (new float[Blocks * Block], new float[Blocks * Block])), sample => Assert.Equal(0f, sample));
    }
}
