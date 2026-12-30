using EmptySpace.Dsp.Parameters;
using EmptySpace.Tests;
using EmptySpace.Vst3.Processing;
using NPlug;

namespace EmptySpace.Vst3.Tests;

/// <summary>
/// The audio buses as hosts use them. An input that is switched off or that comes without memory is silence, and the
/// tail rings on; without an output only the values are applied. One bus each way is taken, mono or stereo: a mono input
/// feeds both sides, and a mono output is the mean of both. A block that fails passes its input on by the same rules.
/// </summary>
public class BusTests
{
    private const int SampleRate = 48000;
    private const int Block = 512;
    private const SpeakerArrangement Mono = SpeakerArrangement.SpeakerMono;
    private const SpeakerArrangement Stereo = SpeakerArrangement.SpeakerStereo;

    /// <summary>The ways a host has to say that there is no bus.</summary>
    public enum Missing
    {
        SwitchedOff,
        NoBus,
        NoChannels,
        NoList,
        NoMemory,
    }

    [Theory]
    [InlineData(Missing.SwitchedOff)]
    [InlineData(Missing.NoBus)]
    [InlineData(Missing.NoChannels)]
    [InlineData(Missing.NoList)]
    [InlineData(Missing.NoMemory)]
    public void An_Input_That_Is_Not_There_Is_Silence_And_The_Tail_Rings_On(Missing how)
    {
        using Host host = new(), silent = new();
        host.Play(10);
        silent.Play(10);
        host.Leave(BusDirection.Input, how);
        for (var block = 0; block < 20; block++)
        {
            Assert.Equal(silent.Play(1, silence: true), host.Play(1));
            Assert.Contains(host.Output.Channel(0).ToArray(), sample => MathF.Abs(sample) > 1e-3f);
        }

        host.Return(BusDirection.Input);

        Assert.Equal(silent.Play(10), host.Play(10));
    }

    [Theory]
    [InlineData(Missing.SwitchedOff)]
    [InlineData(Missing.NoBus)]
    [InlineData(Missing.NoChannels)]
    [InlineData(Missing.NoList)]
    [InlineData(Missing.NoMemory)]
    public void Without_An_Output_Only_The_Values_Are_Applied(Missing how)
    {
        using Host host = new(), flushed = new();
        host.Play(10);
        flushed.Play(10);
        var points = new ParameterQueues((PluginIdentity.ToVst3Id(ParamId.Mix), [(300, 0.9)]), (PluginIdentity.BypassId, [(0, 1.0), (400, 0.0)]));
        host.Leave(BusDirection.Output, how);
        host.Process(points);
        for (var block = 0; block < 20; block++)
            host.Process();

        host.Return(BusDirection.Output);
        flushed.Process(points, frames: 0);

        Assert.Equal(0.9, host.Plugin.Model.TableParameters[(int)ParamId.Mix].NormalizedValue);
        Assert.Equal(flushed.Play(10, silence: true), host.Play(10, silence: true));
        Assert.Contains(host.Output.Channel(0).ToArray(), sample => MathF.Abs(sample) > 1e-3f);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_Channel_That_Is_Not_There_Is_Silence_Coming_In_And_Leaves_The_Mean_To_The_Other_Going_Out(int channel)
    {
        using Host host = new(), whole = new(), other = new();
        host.Input.LeaveOut(channel);
        other.Output.LeaveOut(channel);
        for (var block = 0; block < 10; block++)
        {
            whole.Fill(block);
            whole.Input.Channel(channel).Clear();
            host.Fill(block);
            other.Fill(block);
            other.Input.Channel(channel).Clear();
            whole.Process();
            host.Process();
            other.Process();

            Assert.Equal(whole.Output.Channel(0).ToArray(), host.Output.Channel(0).ToArray());
            Assert.Equal(whole.Output.Channel(1).ToArray(), host.Output.Channel(1).ToArray());
            Assert.Equal(Mean(whole.Output), other.Output.Channel(1 - channel).ToArray());
        }
    }

    [Fact]
    public void A_Mono_Input_Sounds_Like_The_Same_Signal_On_Both_Channels()
    {
        using Host mono = new(1), stereo = new();
        for (var block = 0; block < 20; block++)
        {
            mono.Fill(block);
            stereo.Fill(block);
            stereo.Input.Channel(0).CopyTo(stereo.Input.Channel(1));
            mono.Process();
            stereo.Process();

            Assert.Equal(stereo.Output.Channel(0).ToArray(), mono.Output.Channel(0).ToArray());
            Assert.Equal(stereo.Output.Channel(1).ToArray(), mono.Output.Channel(1).ToArray());
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_Mono_Output_Is_The_Mean_Of_Both_Sides(int inputs)
    {
        using Host mono = new(inputs, 1), stereo = new(inputs);
        for (var block = 0; block < 20; block++)
        {
            mono.Fill(block);
            stereo.Fill(block);
            mono.Process();
            stereo.Process();

            Assert.Equal(Mean(stereo.Output), mono.Output.Channel(0).ToArray());
        }

        // On a mono track the dry sound stays what it was, and the reverb is about as loud as on one side of a stereo track.
        foreach (var (host, mix) in new[] { (mono, 0.0), (mono, 1.0), (stereo, 1.0) })
        {
            host.Plugin.Model.TableParameters[(int)ParamId.Mix].NormalizedValue = mix;
            host.Play(100);
            if (mix == 0.0 && inputs == 1)
                Assert.Equal(host.Input.Channel(0).ToArray(), host.Output.Channel(0).ToArray());
        }

        var difference = 20 * Math.Log10(Level(mono.Play(100)[..(100 * Block)]) / Level(stereo.Play(100)[..(100 * Block)]));
        Assert.InRange(difference, -4.5, 1.0);
    }

    [Theory]
    [InlineData(1, false, 1UL)]
    [InlineData(2, true, 1UL)]
    [InlineData(2, false, 3UL)]
    public void Only_A_Channel_That_Is_There_Is_Reported_As_Silent(int outputs, bool withoutRight, ulong silent)
    {
        using var host = new Host(2, outputs);
        if (withoutRight)
            host.Output.LeaveOut(1);

        host.Process();
        Assert.Equal(silent, host.Output.SilenceFlags);

        host.Fill(0);
        host.Process();
        Assert.Equal(0UL, host.Output.SilenceFlags);
    }

    public static TheoryData<SpeakerArrangement[], SpeakerArrangement[], bool> Layouts => new()
    {
        { [Stereo], [Stereo], true },
        { [Mono], [Mono], true },
        { [Mono], [Stereo], true },
        { [Stereo], [Mono], true },
        { [], [Stereo], false },
        { [Stereo], [], false },
        { [Stereo, Stereo], [Stereo], false },
        { [Stereo], [Stereo, Stereo], false },
        { [SpeakerArrangement.Speaker51], [SpeakerArrangement.Speaker51], false },
        { [Mono], [SpeakerArrangement.Speaker51], false },
        { [0], [0], false },
    };

    [Theory]
    [MemberData(nameof(Layouts))]
    public void One_Bus_Each_Way_Is_Taken_Mono_Or_Stereo_And_Anything_Else_Changes_Nothing(SpeakerArrangement[] inputs, SpeakerArrangement[] outputs, bool taken)
    {
        foreach (var (before, after) in new[] { (Stereo, Stereo), (Mono, Mono) })
        {
            using var host = new Host();
            Assert.True(host.Audio.SetBusArrangements([before], [after]));

            Assert.Equal(taken, host.Audio.SetBusArrangements(inputs, outputs));

            Expect(BusDirection.Input, taken ? inputs[0] : before);
            Expect(BusDirection.Output, taken ? outputs[0] : after);

            void Expect(BusDirection direction, SpeakerArrangement layout)
            {
                Assert.Equal(1, host.Audio.GetBusCount(BusMediaType.Audio, direction));
                Assert.Equal(layout, host.Audio.GetBusArrangement(direction, 0));
                Assert.Equal(layout == Mono ? 1 : 2, host.Audio.GetBusInfo(BusMediaType.Audio, direction, 0).ChannelCount);
            }
        }
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    [InlineData(1, 1)]
    public void A_Block_That_Fails_Passes_Its_Input_On_By_The_Same_Rules(int inputs, int outputs)
    {
        using Host host = new(inputs, outputs), off = new(inputs, outputs);
        off.Leave(BusDirection.Input, Missing.SwitchedOff);
        foreach (var each in new[] { host, off })
        {
            each.Fill(3);
            BrokenCore.Break((Dsp.Shared.ReverbCore)BrokenCore.Read(each.Plugin.Renderer, "core"));
            each.Process();
        }

        for (var channel = 0; channel < outputs; channel++)
        {
            Assert.Equal(inputs == 1 ? host.Input.Channel(0).ToArray() : Mean(host.Input), host.Output.Channel(channel).ToArray());
            Assert.All(off.Output.Channel(channel).ToArray(), sample => Assert.Equal(0f, sample));
        }
    }

    private static float[] Mean(NativeBus bus)
    {
        var mean = bus.Channel(0).ToArray();
        for (var i = 0; i < mean.Length; i++)
            mean[i] = (mean[i] + bus.Channel(1)[i]) * 0.5f;

        return mean;
    }

    private static double Level(float[] sound) => Math.Sqrt(sound.Average(sample => (double)sample * sample));

    /// <summary>A host with its two buses and one plugin, whose buses it sets up as mono or stereo.</summary>
    private sealed unsafe class Host : IDisposable
    {
        private readonly HashSet<BusDirection> gone = [];
        private int block;

        public Host(int inputs = 2, int outputs = 2)
        {
            Input = new NativeBus(inputs, Block);
            Output = new NativeBus(outputs, Block);
            Audio.Initialize(null!);
            Assert.True(Audio.SetBusArrangements([inputs == 1 ? Mono : Stereo], [outputs == 1 ? Mono : Stereo]));
            Audio.ActivateBus(BusMediaType.Audio, BusDirection.Input, 0, true);
            Audio.ActivateBus(BusMediaType.Audio, BusDirection.Output, 0, true);
            Audio.SetupProcessing(new AudioProcessSetupData(AudioProcessMode.Realtime, AudioSampleSize.Float32, Block, SampleRate));
            Audio.SetActive(true);
        }

        public EmptySpaceProcessor Plugin { get; } = new();

        public IAudioProcessor Audio => Plugin;

        public NativeBus Input { get; }

        public NativeBus Output { get; }

        public void Leave(BusDirection direction, Missing how)
        {
            var bus = direction == BusDirection.Input ? Input : Output;
            switch (how)
            {
                case Missing.SwitchedOff:
                    Audio.ActivateBus(BusMediaType.Audio, direction, 0, false);
                    break;
                case Missing.NoBus:
                    gone.Add(direction);
                    break;
                case Missing.NoChannels:
                    bus.ChannelCount = 0;
                    break;
                case Missing.NoList:
                    bus.LeaveOutTheList();
                    break;
                case Missing.NoMemory:
                    bus.LeaveOut(0);
                    bus.LeaveOut(1);
                    break;
            }
        }

        public void Return(BusDirection direction)
        {
            Audio.ActivateBus(BusMediaType.Audio, direction, 0, true);
            gone.Remove(direction);
            (direction == BusDirection.Input ? Input : Output).PutBack();
        }

        public void Fill(int number)
        {
            for (var channel = 0; channel < Input.ChannelCount; channel++)
            {
                var samples = Input.Channel(channel);
                for (var i = 0; i < samples.Length; i++)
                {
                    var t = number * Block + i;
                    samples[i] = channel == 0 ? 0.5f * MathF.Sin(t * 0.031f) + 0.3f * MathF.Sin(t * 0.117f) : 0.4f * MathF.Sin(t * 0.043f) - 0.25f * MathF.Sin(t * 0.091f);
                }
            }
        }

        public void Process(ParameterQueues? points = null, int frames = Block) => Audio.Process(new AudioProcessData(IntPtr.Zero, AudioProcessMode.Realtime, AudioSampleSize.Float32, frames, Bus(BusDirection.Input, points), Bus(BusDirection.Output, null)));

        /// <summary>Plays the tones, or silence, and returns the left channel and then the right.</summary>
        public float[] Play(int blocks, bool silence = false)
        {
            var heard = new List<float>();
            var right = new List<float>();
            for (var i = 0; i < blocks; i++)
            {
                Fill(block++);
                for (var channel = 0; channel < Input.ChannelCount && silence; channel++)
                    Input.Channel(channel).Clear();

                Process();
                heard.AddRange(Output.Channel(0));
                right.AddRange(Output.Channel(Output.ChannelCount - 1));
            }

            return [.. heard, .. right];
        }

        public void Dispose()
        {
            Input.Dispose();
            Output.Dispose();
        }

        private AudioBusData Bus(BusDirection direction, ParameterQueues? points) => gone.Contains(direction)
            ? new AudioBusData(0, null, points == null ? default : points.Changes, default)
            : new AudioBusData(1, (direction == BusDirection.Input ? Input : Output).Buffers, points == null ? default : points.Changes, default);
    }
}
