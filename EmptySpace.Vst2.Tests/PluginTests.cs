using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;
using EmptySpace.Tests;
using Jacobi.Vst.Core;

namespace EmptySpace.Vst2.Tests;

/// <summary>
/// The VST2 as a host meets it: the identity and the parameter list that saved projects rely on, and that its blocks
/// are the shared core's, bit for bit, for whatever the host set — at any rate and block size, and in place. The host's
/// bypass passes the input, no value outside 0 to 1 is taken, a sample that is no sound stays out, and an exception in a
/// block never gets to VST.NET, which would answer it with a message box on the audio thread.
/// </summary>
public class PluginTests
{
    private const int Frames = 50 * TestHost.Block;

    private static readonly float[] InLeft = Noise(1);
    private static readonly float[] InRight = Noise(2);

    private static float[] Noise(int seed)
    {
        var random = new Random(seed);

        return [.. Enumerable.Range(0, Frames).Select(_ => random.NextSingle() - 0.5f)];
    }

    private static ReverbCore Core(float sampleRate)
    {
        var core = new ReverbCore();
        core.EnsureCapacity(TestHost.Block);
        core.Prepare(sampleRate);

        return core;
    }

    /// <summary>What comes out of the plugin, the left channel and then the right, in blocks of the given sizes, over and over.</summary>
    private static float[] Render(TestHost host, bool inPlace = false, params int[] blocks)
    {
        var sizes = blocks.Length == 0 ? [TestHost.Block] : blocks;
        var output = new float[2 * Frames];
        var position = 0;
        for (var i = 0; position < Frames; i++)
        {
            var count = Math.Min(sizes[i % sizes.Length], Frames - position);
            var (left, right) = host.Play(InLeft.AsSpan(position, count), InRight.AsSpan(position, count), inPlace);
            left.CopyTo(output, position);
            right.CopyTo(output, Frames + position);
            position += count;
        }

        return output;
    }

    private static float[] Render(ReverbCore core)
    {
        var output = new float[2 * Frames];
        for (var position = 0; position < Frames; position += TestHost.Block)
            core.Process(InLeft.AsSpan(position, TestHost.Block), InRight.AsSpan(position, TestHost.Block), output.AsSpan(position, TestHost.Block), output.AsSpan(Frames + position, TestHost.Block));

        return output;
    }

    [Fact]
    public void Its_Identity_Is_The_One_Saved_Projects_Look_For()
    {
        var host = new TestHost();

        Assert.Equal(0x45735276, host.Info.PluginID);
        Assert.Equal((2, 2), (host.Info.AudioInputCount, host.Info.AudioOutputCount));
        Assert.Equal((14, 1), (host.Info.ParameterCount, host.Info.ProgramCount));

        // Without a chunk, a host saves the fourteen values one by one: that is what a project of 1.1 holds.
        Assert.Equal(VstPluginFlags.HasEditor | VstPluginFlags.CanReplacing, host.Info.Flags);
        Assert.Equal(VstPluginCategory.RoomFx, host.Commands.GetCategory());
        Assert.Equal("EmptySpace", host.Commands.GetEffectName());
        Assert.Equal("EmptySpace Reverb", host.Commands.GetProductString());
        Assert.Equal("EmptySpace", host.Commands.GetVendorString());
    }

    [Fact]
    public void Its_Version_Is_The_Releases_In_Thousands_Notation()
    {
        var version = typeof(PluginTests).Assembly.GetName().Version!;   // Directory.Build.props gives it to every project

        Assert.Equal(version.Major * 1000 + Math.Min(9, version.Minor) * 100 + Math.Min(9, version.Build) * 10, new TestHost().Commands.GetVendorVersion());
    }

    [Fact]
    public void The_Parameters_Are_Those_Of_1_1()
    {
        var host = new TestHost();
        string[] parameters = ["Mix 0.3", "Size 0.5", "Damping 0.5", "Width 1", "PreDelay 0.05", "Freeze 0", "Mode 0", "Bass 0.5", "ModDepth 0.2", "ModRate 0.5", "HighCut 1", "LowCut 0", "Diffuse 0.75", "ModShape 0"];

        Assert.Equal(parameters, Enumerable.Range(0, host.Info.ParameterCount).Select(i => FormattableString.Invariant($"{host.Commands.GetParameterName(i)} {host.Commands.GetParameter(i)}")));
    }

    [Fact]
    public void The_Host_Reads_Back_What_It_Set()
    {
        var host = new TestHost();
        foreach (var info in ParameterTable.All)
        {
            foreach (var value in info.Kind == ParamKind.Continuous ? new[] { 0f, 0.3f, 0.725f, 1f } : [1f, 0f])
            {
                host.Commands.SetParameter(info.Index, value);
                Assert.Equal(value, host.Commands.GetParameter(info.Index), 6);
            }
        }
    }

    [Fact]
    public void A_Value_Outside_0_To_1_Is_Held_To_It_And_No_Number_Is_Dropped()
    {
        var host = new TestHost();
        foreach (var info in ParameterTable.All)
        {
            foreach (var (value, expected) in new[] { (1.5f, 1f), (1e30f, 1f), (-0.5f, 0f), (-1e30f, 0f) })
            {
                host.Commands.SetParameter(info.Index, value);
                Assert.Equal(expected, host.Commands.GetParameter(info.Index));
            }

            host.Commands.SetParameter(info.Index, 1f);
            foreach (var value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                host.Commands.SetParameter(info.Index, value);
                Assert.Equal(1f, host.Commands.GetParameter(info.Index));
            }
        }
    }

    [Fact]
    public void What_The_Host_Sets_Is_Not_Sent_Back_To_It()
    {
        var host = new TestHost();
        foreach (var info in ParameterTable.All)
            host.Commands.SetParameter(info.Index, info.Kind == ParamKind.Continuous ? 0.6f : 1f);

        Assert.Empty(host.Edits);
    }

    [Theory]
    [InlineData(44100f)]
    [InlineData(96000f)]
    public void What_The_Host_Sets_Is_What_Is_Heard(float sampleRate)
    {
        var untouched = Render(new TestHost(sampleRate));
        Assert.Equal(Render(Core(sampleRate)), untouched);

        foreach (var info in ParameterTable.All)
        {
            // Away from the default: a switch to its other side, a knob across the middle.
            var value = info.Kind != ParamKind.Continuous ? 1f : info.ToNormalized(info.Default) < 0.6f ? 0.8f : 0.2f;
            var host = new TestHost(sampleRate);
            host.Commands.SetParameter(info.Index, value);
            var core = Core(sampleRate);
            core.Set(info.Id, info.FromNormalized(value));

            var heard = Render(host);

            Assert.False(heard.AsSpan().SequenceEqual(untouched), $"{info.Id} changes nothing.");
            Assert.True(heard.AsSpan().SequenceEqual(Render(core)), $"{info.Id} does not sound as it does in the core.");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Blocks_Of_Any_Size_Sound_The_Same_Also_In_Place(bool inPlace)
    {
        var expected = Render(new TestHost());

        Assert.Equal(expected, Render(new TestHost(), inPlace));
        Assert.Equal(expected, Render(new TestHost(), inPlace, 1, 61, 512, 7, 2000));   // the last is more than was announced
    }

    [Fact]
    public void The_Hosts_Bypass_Passes_The_Input_And_Lets_Go_Again()
    {
        var plain = new TestHost();
        var host = new TestHost();
        Assert.Equal(VstCanDoResult.Yes, host.Commands.CanDo("bypass"));
        Render(plain);
        Render(host);

        Assert.True(host.Commands.SetBypass(true));
        Render(plain);
        var bypassed = Render(host);
        Assert.True(host.Commands.SetBypass(false));
        var expected = Render(plain);
        var back = Render(host);

        // Each switch takes a fifth of a second at most.
        const int settled = 9600;
        Assert.Equal(InLeft[settled..], bypassed[settled..Frames]);
        Assert.Equal(InRight[settled..], bypassed[(Frames + settled)..]);
        Assert.Equal(expected[settled..Frames], back[settled..Frames]);
        Assert.Equal(expected[(Frames + settled)..], back[(Frames + settled)..]);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(1e30f)]
    [InlineData(1.8e38f)]
    public void A_Sample_That_Is_No_Sound_Does_Not_Get_Through(float sample)
    {
        var host = new TestHost();
        for (var at = 0; at + TestHost.Block <= Frames; at += TestHost.Block)
        {
            var (inLeft, inRight) = (InLeft[at..(at + TestHost.Block)], InRight[at..(at + TestHost.Block)]);
            if (at == 20 * TestHost.Block)
            {
                inLeft[100] = sample;
                inRight[100] = sample;
            }

            var (left, right) = host.Play(inLeft, inRight);
            Assert.All(left.Concat(right), heard => Assert.InRange(heard, -2f, 2f));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_Exception_In_A_Block_Costs_It_The_Reverb_And_No_More(bool inPlace)
    {
        var host = new TestHost();
        Render(host, inPlace);
        BrokenCore.Break(host.Core);

        var (left, right) = host.Play(InLeft.AsSpan(0, TestHost.Block), InRight.AsSpan(0, TestHost.Block), inPlace);
        Assert.Equal(InLeft[..TestHost.Block], left);
        Assert.Equal(InRight[..TestHost.Block], right);

        // From the next block on it sounds like a core that has just been emptied.
        var core = Core(48000f);
        Render(core);
        core.Reset();
        Assert.Equal(Render(core), Render(host, inPlace));
    }

    [Fact]
    public unsafe void Buffers_The_Host_Left_Out_Are_No_Reason_For_An_Exception()
    {
        var host = new TestHost();
        var samples = new float[TestHost.Block];
        Array.Fill(samples, 7f);
        fixed (float* memory = samples)
        {
            VstAudioBuffer missing = new(null, TestHost.Block, canWrite: false), output = new(memory, TestHost.Block, canWrite: true);

            host.Commands.ProcessReplacing([missing, missing], [output, output]);
            Assert.All(samples, sample => Assert.Equal(0f, sample));

            var none = Array.Empty<VstAudioBuffer>();
            Array.Fill(samples, 7f);
            host.Commands.ProcessReplacing(none, [output]);
            Assert.All(samples, sample => Assert.Equal(0f, sample));

            host.Commands.ProcessReplacing(none, none);
        }
    }

    [Theory]
    [InlineData(44100f)]
    [InlineData(96000f)]
    public void The_Tail_Is_Four_Seconds_At_The_Rate(float sampleRate) => Assert.Equal((int)(4 * sampleRate), new TestHost(sampleRate).Commands.GetTailSize());
}
