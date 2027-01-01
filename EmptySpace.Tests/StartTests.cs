using EmptySpace.Dsp.Freeverb;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Plate;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Tests;

/// <summary>
/// How a core starts. A host hands the values of a project over only after it has prepared the plugin, so the first block
/// starts on them as if they had always been there: a project sounds the same however often it is loaded and exported.
/// </summary>
public class StartTests
{
    private const int SampleRate = 48000;
    private const int Block = 512;

    private static readonly float[] Left = Noise(SampleRate / 2, 1), Right = Noise(SampleRate / 2, 2);

    private static float[] Noise(int length, int seed)
    {
        var random = new Random(seed);

        return [.. Enumerable.Range(0, length).Select(_ => random.NextSingle() - 0.5f)];
    }

    private static ReverbCore Prepared(int sampleRate = SampleRate)
    {
        var core = new ReverbCore();
        core.EnsureCapacity(Block);
        core.Prepare(sampleRate);

        return core;
    }

    /// <summary>Plays half a second of noise, and returns the left channel and then the right.</summary>
    private static float[] Render(ReverbCore core)
    {
        var length = Left.Length;
        var output = new float[2 * length];
        for (var at = 0; at < length; at += Block)
        {
            var count = Math.Min(Block, length - at);
            core.Process(Left.AsSpan(at, count), Right.AsSpan(at, count), output.AsSpan(at, count), output.AsSpan(length + at, count));
        }

        return output;
    }

    private static void Pick(ReverbCore core, ReverbPreset preset, ReverbMode mode)
    {
        foreach (var info in ParameterTable.All)
            core.Set(info.Id, info.FromNormalized(info.ToNormalized(preset.ValueOf(info.Id))));

        core.Set(ParamId.Mode, (float)mode);
    }

    private static IEnumerable<(string Name, Action<ReverbCore> Load)> Projects()
    {
        foreach (var preset in ReverbPresets.All)
        {
            foreach (var mode in new[] { ReverbMode.Plate, ReverbMode.Freeverb })
                yield return ($"{preset.Name} on the {mode}", core => Pick(core, preset, mode));
        }

        yield return ("a send", core => core.Set(ParamId.Mix, 1f));
        yield return ("bypassed", core => core.Bypass = true);
        yield return ("every knob at its lowest", core => SetAll(core, info => info.Min));
        yield return ("every knob at its highest", core => SetAll(core, info => info.Id == ParamId.Freeze ? 0f : info.Max));

        static void SetAll(ReverbCore core, Func<ParamInfo, float> value)
        {
            foreach (var info in ParameterTable.All)
                core.Set(info.Id, value(info));
        }
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(96000)]
    public void The_First_Render_After_A_Load_Is_The_Second_One(int sampleRate)
    {
        foreach (var (name, load) in Projects())
        {
            var core = Prepared(sampleRate);
            load(core);
            var first = Render(core);

            // For the second one, the host prepares the plugin again.
            core.Prepare(sampleRate);
            Assert.True(first.AsSpan().SequenceEqual(Render(core)), $"{name}: the second render is another one.");

            // Some hosts load the values before they prepare it.
            var early = new ReverbCore();
            load(early);
            early.Prepare(sampleRate);
            Assert.True(first.AsSpan().SequenceEqual(Render(early)), $"{name}: it matters whether the values come first.");
        }
    }

    [Fact]
    public void A_Core_That_Has_Played_Starts_A_Project_As_A_New_One_Does()
    {
        var used = Prepared();
        foreach (var (name, load) in Projects())
        {
            // Back from what the last project left, also in the middle of its glides.
            used.Bypass = false;
            foreach (var info in ParameterTable.All)
                used.Set(info.Id, info.Default);

            var fresh = Prepared();
            load(fresh);
            load(used);
            used.Prepare(SampleRate);

            Assert.True(Render(used).AsSpan().SequenceEqual(Render(fresh)), $"{name}: something of the last project is still there.");
        }
    }

    [Fact]
    public void A_Reset_Starts_On_The_Values_Too()
    {
        foreach (var (name, load) in Projects())
        {
            var core = Prepared();
            Render(core);
            load(core);
            core.Reset();
            var fresh = Prepared();
            load(fresh);

            Assert.True(Render(core).AsSpan().SequenceEqual(Render(fresh)), $"{name}: something from before the reset is still there.");
        }
    }

    [Fact]
    public void A_Block_Without_Audio_Is_Not_The_First_One()
    {
        var core = Prepared();
        core.Process([], [], [], []);
        core.Set(ParamId.Mix, 1f);
        core.Set(ParamId.Mode, 1f);
        var expected = Prepared();
        expected.Set(ParamId.Mix, 1f);
        expected.Set(ParamId.Mode, 1f);

        Assert.Equal(Render(expected), Render(core));
    }

    [Theory]
    [InlineData(ReverbMode.Plate)]
    [InlineData(ReverbMode.Freeverb)]
    public void From_The_First_Sample_On_Only_The_Chosen_Engine_Is_Heard(ReverbMode mode)
    {
        ReverbEngine engine = mode == ReverbMode.Plate ? new PlateReverbEngine() : new FreeverbEngine();
        engine.Prepare(SampleRate);
        var preset = ReverbPresets.All[1];
        engine.Mix = 1f;
        engine.Size = preset.Size;
        engine.Damping = preset.Damping;
        engine.Width = 0.8f;
        engine.PreDelayMs = preset.PreDelayMs;
        engine.Bass = preset.Bass;
        engine.ModDepth = preset.ModDepth;
        engine.ModRate = preset.ModRate;
        engine.HighCut = preset.HighCut;
        engine.LowCut = preset.LowCut;
        engine.Diffusion = preset.Diffusion;
        engine.ModDrift = preset.ModDrift;
        engine.Reset();
        float[] left = [.. Left], right = [.. Right];
        engine.Process(left, right, left.Length);

        var core = Prepared();
        Pick(core, preset, mode);
        core.Set(ParamId.Mix, 1f);
        core.Set(ParamId.Width, 0.8f);

        // All wet: nothing of the dry signal either. And no two controls have the same value, so none went to a wrong place.
        var heard = Render(core);
        for (var i = 0; i < left.Length; i++)
        {
            Assert.Equal(left[i], heard[i], 1e-6f);
            Assert.Equal(right[i], heard[left.Length + i], 1e-6f);
        }
    }

    [Fact]
    public void A_Bypassed_Project_Passes_The_Input_From_The_First_Sample_On()
    {
        var core = Prepared();
        core.Set(ParamId.Mix, 1f);
        core.Bypass = true;

        Assert.Equal([.. Left, .. Right], Render(core));
    }
}
