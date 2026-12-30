using System.Text;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;
using EmptySpace.Tests;
using EmptySpace.Vst3.Parameters;
using EmptySpace.Vst3.Processing;
using NPlug;

namespace EmptySpace.Vst3.Tests;

/// <summary>
/// The module as a host scans and drives it: one factory with the Fx|Reverb processor and its
/// controller, the parameter list under permanent IDs with titles, units and text both ways, the
/// tail (live, and infinite while frozen), state that round-trips and tolerates what it does not
/// know, and a process call through native bus buffers that renders exactly what the shared core
/// renders, flags silence honestly and allocates nothing. No value that is no number is taken, and an
/// exception in a block costs it the reverb and no more.
/// </summary>
public class PluginTests
{
    private const int SampleRate = 48000;
    private const int Block = 512;

    private static AudioProcessData Data(in AudioBusData inputs, in AudioBusData outputs, int frames = Block) => new(IntPtr.Zero, AudioProcessMode.Realtime, AudioSampleSize.Float32, frames, in inputs, in outputs);

    private static void Fill(NativeBus bus, int block)
    {
        var left = bus.Channel(0);
        var right = bus.Channel(1);
        for (var i = 0; i < left.Length; i++)
        {
            var t = block * left.Length + i;
            left[i] = 0.5f * MathF.Sin(t * 0.031f) + 0.3f * MathF.Sin(t * 0.117f);
            right[i] = 0.4f * MathF.Sin(t * 0.043f) - 0.25f * MathF.Sin(t * 0.091f);
        }
    }

    private static EmptySpaceProcessor Prepared()
    {
        var processor = new EmptySpaceProcessor();
        ((IAudioProcessor)processor).SetupProcessing(new AudioProcessSetupData(AudioProcessMode.Realtime, AudioSampleSize.Float32, Block, SampleRate));

        return processor;
    }

    /// <summary>Plays the tones, or silence, and returns the left channel and then the right.</summary>
    private static unsafe float[] Play(IAudioProcessor host, int blocks = 40, bool silence = false)
    {
        using var input = new NativeBus(2, Block);
        using var output = new NativeBus(2, Block);
        var heard = new float[2 * blocks * Block];
        for (var block = 0; block < blocks; block++)
        {
            if (!silence)
                Fill(input, block);

            host.Process(Data(new AudioBusData(1, input.Buffers, default, default), new AudioBusData(1, output.Buffers, default, default)));
            output.Channel(0).CopyTo(heard.AsSpan(block * Block));
            output.Channel(1).CopyTo(heard.AsSpan((blocks + block) * Block));
        }

        return heard;
    }

    private static void Restart(IAudioProcessor host)
    {
        host.SetActive(false);
        host.SetActive(true);
    }

    private static string State(EmptySpaceProcessor processor)
    {
        using var stream = new MemoryStream();
        ((IAudioProcessor)processor).GetState(stream);

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    [Fact]
    public void The_Factory_Exports_One_Reverb_Processor_And_Its_Controller()
    {
        var factory = EmptySpaceFactory.Create();
        var infos = factory.PluginClassInfos;
        Assert.Equal(2, infos.Count);

        var processor = Assert.IsType<AudioProcessorClassInfo>(infos[0]);
        Assert.Equal(PluginIdentity.ProcessorClassId, processor.ClassId);
        Assert.Equal("EmptySpace", processor.Name);
        Assert.Equal(AudioProcessorCategory.EffectReverb, processor.Category);
        Assert.Equal(PluginIdentity.ControllerClassId, Assert.IsType<AudioControllerClassInfo>(infos[1]).ClassId);
        Assert.All(infos, info => Assert.Equal(PluginIdentity.Vendor, info.Vendor));
        var release = typeof(PluginTests).Assembly.GetName().Version!;   // Directory.Build.props gives it to every project
        Assert.All(infos, info => Assert.Equal(new Version(release.Major, release.Minor, release.Build), info.Version));

        var created = Assert.IsType<EmptySpaceProcessor>(factory.CreateInstance(PluginIdentity.ProcessorClassId));
        Assert.Equal(PluginIdentity.ControllerClassId, created.ControllerClassId);
        Assert.IsType<EmptySpaceController>(factory.CreateInstance(PluginIdentity.ControllerClassId));
        Assert.NotNull(AudioPluginFactoryExporter.Instance);
    }

    [Fact]
    public void Every_Table_Parameter_Is_Listed_Under_Its_Permanent_Id_And_Starts_At_Its_Default()
    {
        var model = new EmptySpaceModel();
        model.Initialize();
        Assert.Equal(ParameterTable.Count + 1, model.ParameterCount);

        foreach (var info in ParameterTable.All)
        {
            var parameter = model.GetParameterById(info.Index + 1);
            Assert.Same(model.TableParameters[info.Index], parameter);
            Assert.Equal(info.Title, parameter.Title);
            Assert.Equal(info.ShortTitle, parameter.ShortTitle);
            Assert.Equal(info.StepCount, parameter.StepCount);
            Assert.Equal(info.ToNormalized(info.Default), parameter.DefaultNormalizedValue, 6);
            Assert.Equal(parameter.DefaultNormalizedValue, parameter.NormalizedValue, 6);
            Assert.Equal(ParameterTable.GroupName(info.Group), parameter.Unit!.Name);
            Assert.Equal(info.Kind == ParamKind.Choice, (parameter.Flags & AudioParameterFlags.IsList) != 0);
            Assert.True((parameter.Flags & AudioParameterFlags.CanAutomate) != 0);
        }

        var bypass = model.GetParameterById(PluginIdentity.BypassId);
        Assert.Same(model.Bypass, bypass);
        Assert.True((bypass.Flags & AudioParameterFlags.IsBypass) != 0);
        Assert.False(model.Bypass.Value);
    }

    [Fact]
    public void Parameter_Text_Is_The_Panels_Readout_Both_Ways()
    {
        var model = new EmptySpaceModel();
        model.Initialize();
        var mix = model.TableParameters[(int)ParamId.Mix];
        var preDelay = model.TableParameters[(int)ParamId.PreDelay];
        var highCut = model.TableParameters[(int)ParamId.HighCut];
        var mode = model.TableParameters[(int)ParamId.Mode];

        Assert.Equal("30.0 %", mix.ToString(0.3));
        Assert.Equal("10 ms", preDelay.ToString(0.05));
        Assert.Equal("Off", highCut.ToString(1.0));
        Assert.Equal(1.0, highCut.FromString("off"));
        Assert.Equal("Freeverb", mode.ToString(1.0));
        Assert.Equal(1.0, mode.FromString("Freeverb"));
        Assert.Equal(0.45, mix.FromString("45 %"), 5);
        Assert.Throws<ArgumentException>(() => mode.FromString("sideways"));
    }

    [Fact]
    public void A_Switch_Answers_For_The_Value_It_Is_Asked_About_And_Takes_No_Unknown_Text()
    {
        var model = new EmptySpaceModel();
        model.Initialize();
        (AudioParameter Parameter, IReadOnlyList<string> Items)[] switches = [.. model.TableParameters.Where(parameter => parameter.StepCount == 1).Select(parameter => (parameter, parameter.Info.Items)), (model.Bypass, ["Off", "On"])];
        Assert.Equal(4, switches.Length);
        foreach (var (parameter, items) in switches)
        {
            foreach (var present in new[] { 0.0, 1.0 })
            {
                parameter.NormalizedValue = present;
                for (var choice = 0; choice < 2; choice++)
                {
                    Assert.Equal(items[choice], parameter.ToString(choice));
                    Assert.Equal(choice, parameter.FromString(items[choice]));
                    Assert.Equal(choice, parameter.FromString(items[choice].ToUpperInvariant()));
                    Assert.Equal(choice, parameter.FromString($"{choice}"));
                }

                Assert.Equal(items[0], parameter.ToString(0.49));
                Assert.Equal(items[1], parameter.ToString(0.5));
                foreach (var text in new[] { "", "sideways", "2", "0.7" })
                    Assert.Throws<ArgumentException>(() => parameter.FromString(text));
            }
        }
    }

    [Fact]
    public void Half_Way_A_Switch_Is_On_In_This_Block_In_The_Next_And_In_The_Saved_State()
    {
        foreach (var id in new[] { PluginIdentity.ToVst3Id(ParamId.Freeze), PluginIdentity.ToVst3Id(ParamId.Mode), PluginIdentity.ToVst3Id(ParamId.ModShape), PluginIdentity.BypassId })
        {
            EmptySpaceProcessor half = Prepared(), on = Prepared(), off = Prepared();
            Play(half);
            Play(on);
            Play(off);
            PlayWith(half, new ParameterQueues((id, [(10, 0.5)])));
            PlayWith(on, new ParameterQueues((id, [(10, 1.0)])));

            var heard = Play(half);
            Assert.Equal(Play(on), heard);
            Assert.NotEqual(Play(off), heard);
            if (id == PluginIdentity.BypassId)
                Assert.Equal(State(on), State(half));
        }
    }

    [Fact]
    public void A_Value_Survives_The_Hosts_Conversion_To_Plain_And_Back()
    {
        using var controller = new NativeController();
        int[] ids = [.. ParameterTable.All.Select(info => PluginIdentity.ToVst3Id(info.Id)), PluginIdentity.BypassId];
        foreach (var id in ids)
        {
            foreach (var normalized in id == PluginIdentity.BypassId ? new[] { 0.0, 1.0 } : [0.0, 0.05, 0.25, 0.5, 1.0])
                Assert.Equal(normalized, controller.ToNormalized(id, controller.ToPlain(id, normalized)), 6);
        }
    }

    [Fact]
    public void It_Takes_Samples_Of_32_Bits_Only()
    {
        IAudioProcessor host = Prepared();

        Assert.True(host.CanProcessSampleSize(AudioSampleSize.Float32));
        Assert.False(host.CanProcessSampleSize(AudioSampleSize.Float64));
    }

    /// <summary>A host that exports a song renders that much after its end, and one that saves power stops a silent plugin after it.</summary>
    [Fact]
    public void A_Hall_Has_Rung_Out_When_The_Reported_Tail_Is_Over()
    {
        var processor = Prepared();
        foreach (var info in ParameterTable.All)
            processor.Model.TableParameters[info.Index].NormalizedValue = info.ToNormalized(info.Id == ParamId.Mix ? 1f : ReverbPresets.Find("Hall")!.ValueOf(info.Id));

        IAudioProcessor host = processor;
        var tail = host.TailSamples;
        var loudest = Play(host).Max(MathF.Abs);
        for (var left = (long)tail; left > 0; left -= 20 * Block)
            Play(host, 20, silence: true);

        var after = Play(host, 20, silence: true).Max(MathF.Abs);
        Assert.True(after < loudest / 1000f, $"It is only {20.0 * Math.Log10(loudest / after):0} dB down after {(double)tail / SampleRate:0.0} s.");
    }

    [Fact]
    public void The_Tail_Follows_The_Settings_And_Has_No_End_While_Freeze_Is_On()
    {
        var saved = new EmptySpaceProcessor();
        saved.Model.TableParameters[(int)ParamId.Freeze].NormalizedValue = 1.0;
        var state = Encoding.UTF8.GetBytes(State(saved));
        var processor = Prepared();
        IAudioProcessor host = processor;
        Assert.InRange(Tail(ParamId.Size, 0.0), 1u * SampleRate, 3u * SampleRate);
        var longest = Tail(ParamId.Size, 1.0);
        Assert.InRange(longest, 20u * SampleRate, 60u * SampleRate);
        Assert.InRange(Tail(ParamId.Bass, 1.0), 3 * longest, 5 * longest);
        Assert.Equal(longest, Tail(ParamId.Bass, 0.5));
        Assert.InRange(Tail(ParamId.PreDelay, 1.0) - longest, SampleRate * 0.18, SampleRate * 0.2);
        Assert.InRange(Tail(ParamId.Mode, 1.0), 1u, longest / 2);

        // A host asks when a project is loaded, before the first block.
        host.SetState(new MemoryStream(state));
        Assert.Equal(uint.MaxValue, host.TailSamples);

        // And FREEZE may go off in the middle of a block.
        var point = new ParameterQueues((PluginIdentity.ToVst3Id(ParamId.Freeze), [(300, 0.0)]));
        PlayWith(host, point);
        Assert.InRange(host.TailSamples, 1u, 10u * SampleRate);

        uint Tail(ParamId id, double value)
        {
            processor.Model.TableParameters[(int)id].NormalizedValue = value;

            return host.TailSamples;
        }
    }

    private static unsafe void PlayWith(IAudioProcessor host, ParameterQueues points)
    {
        using var input = new NativeBus(2, Block);
        using var output = new NativeBus(2, Block);
        host.Process(Data(new AudioBusData(1, input.Buffers, points.Changes, default), new AudioBusData(1, output.Buffers, default, default)));
    }

    [Fact]
    public void State_Round_Trips_And_Tolerates_What_It_Does_Not_Know()
    {
        var source = new EmptySpaceProcessor();
        source.Model.TableParameters[(int)ParamId.Size].NormalizedValue = 0.9;
        source.Model.TableParameters[(int)ParamId.PreDelay].NormalizedValue = 0.25;
        source.Model.TableParameters[(int)ParamId.Mode].NormalizedValue = 1.0;
        source.Model.Bypass.Value = true;
        using var stream = new MemoryStream();
        ((IAudioProcessor)source).GetState(stream);
        Assert.Equal((byte)'{', stream.ToArray()[0]);

        var target = new EmptySpaceProcessor();
        stream.Position = 0;
        ((IAudioProcessor)target).SetState(stream);
        Assert.Equal(0.9, target.Model.TableParameters[(int)ParamId.Size].NormalizedValue, 6);
        Assert.Equal(0.25, target.Model.TableParameters[(int)ParamId.PreDelay].NormalizedValue, 6);
        Assert.Equal(1.0, target.Model.TableParameters[(int)ParamId.Mode].NormalizedValue);
        Assert.True(target.Model.Bypass.Value);

        // An older state without a parameter, and a key from a newer one: the missing one defaults, the unknown one is ignored.
        var older = """{"format":"EmptySpace","version":1,"parameters":{"Mix":0.5,"FutureKnob":3}}"""u8.ToArray();
        ((IAudioProcessor)target).SetState(new MemoryStream(older));
        Assert.Equal(0.5, target.Model.TableParameters[(int)ParamId.Mix].NormalizedValue, 6);
        Assert.Equal(ParameterTable.Get(ParamId.Size).ToNormalized(0.5f), target.Model.TableParameters[(int)ParamId.Size].NormalizedValue, 6);
        Assert.False(target.Model.Bypass.Value);

        // Garbage changes nothing, and the host learns of it (more of that in StateTests).
        Assert.Throws<ArgumentException>(() => ((IAudioProcessor)target).SetState(new MemoryStream("nonsense"u8.ToArray())));
        Assert.Equal(0.5, target.Model.TableParameters[(int)ParamId.Mix].NormalizedValue, 6);
    }

    [Fact]
    public unsafe void Process_Renders_Exactly_What_The_Shared_Core_Renders()
    {
        var processor = new EmptySpaceProcessor();
        IAudioProcessor host = processor;
        host.SetupProcessing(new AudioProcessSetupData(AudioProcessMode.Realtime, AudioSampleSize.Float32, Block, SampleRate));
        using var input = new NativeBus(2, Block);
        using var output = new NativeBus(2, Block);
        var inputs = new AudioBusData(1, input.Buffers, default, default);
        var outputs = new AudioBusData(1, output.Buffers, default, default);

        var core = new ReverbCore();
        core.EnsureCapacity(1024);
        core.Prepare(SampleRate);
        var expectedLeft = new float[Block];
        var expectedRight = new float[Block];

        for (var block = 0; block < 40; block++)
        {
            Fill(input, block);
            host.Process(Data(inputs, outputs));
            core.Process(input.Channel(0), input.Channel(1), expectedLeft, expectedRight);

            Assert.Equal(expectedLeft, output.Channel(0).ToArray());
            Assert.Equal(expectedRight, output.Channel(1).ToArray());
        }

        Assert.Equal(0UL, output.SilenceFlags);
    }

    [Theory]
    [InlineData(ReverbMode.Plate)]
    [InlineData(ReverbMode.Freeverb)]
    public void A_Loaded_Project_Sounds_The_Same_Every_Time(ReverbMode mode)
    {
        foreach (var preset in ReverbPresets.All)
        {
            var saved = new EmptySpaceProcessor();
            foreach (var info in ParameterTable.All)
                saved.Model.TableParameters[info.Index].NormalizedValue = info.ToNormalized(info.Id == ParamId.Mode ? (float)mode : preset.ValueOf(info.Id));

            var state = Encoding.UTF8.GetBytes(State(saved));
            IAudioProcessor host = Prepared();
            host.SetState(new MemoryStream(state));
            host.SetActive(true);
            var first = Play(host);

            // Before an export, some hosts prepare the plugin again, and others only stop and start it.
            host.SetActive(false);
            host.SetupProcessing(new AudioProcessSetupData(AudioProcessMode.Offline, AudioSampleSize.Float32, Block, SampleRate));
            host.SetActive(true);
            Assert.True(first.AsSpan().SequenceEqual(Play(host)), $"{preset.Name}: another sound after a second set-up.");

            Restart(host);
            Assert.True(first.AsSpan().SequenceEqual(Play(host)), $"{preset.Name}: another sound after a stop and a start.");

            // Some hosts hand over the state first and prepare the plugin after it.
            IAudioProcessor early = new EmptySpaceProcessor();
            early.SetState(new MemoryStream(state));
            early.SetupProcessing(new AudioProcessSetupData(AudioProcessMode.Realtime, AudioSampleSize.Float32, Block, SampleRate));
            early.SetActive(true);
            Assert.True(first.AsSpan().SequenceEqual(Play(early)), $"{preset.Name}: another sound when the state comes first.");
        }
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.0)]
    public void A_Stop_And_A_Start_Leave_Nothing_Of_The_Tail(double mode)
    {
        var processor = Prepared();
        processor.Model.TableParameters[(int)ParamId.Mix].NormalizedValue = 1.0;
        processor.Model.TableParameters[(int)ParamId.Size].NormalizedValue = 1.0;
        processor.Model.TableParameters[(int)ParamId.Mode].NormalizedValue = mode;
        IAudioProcessor host = processor;
        host.SetActive(true);
        Play(host);
        Assert.Contains(Play(host, 1, silence: true), sample => MathF.Abs(sample) > 0.01f);

        Restart(host);

        Assert.DoesNotContain(Play(host, 100, silence: true), sample => sample != 0f);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.0)]
    public void A_Project_Saved_With_Freeze_On_Holds_What_It_Is_Played(double mode)
    {
        var saved = new EmptySpaceProcessor();
        saved.Model.TableParameters[(int)ParamId.Mode].NormalizedValue = mode;
        saved.Model.TableParameters[(int)ParamId.Freeze].NormalizedValue = 1.0;
        IAudioProcessor host = Prepared();
        host.SetState(new MemoryStream(Encoding.UTF8.GetBytes(State(saved))));
        host.SetActive(true);
        Play(host, 6 * SampleRate / Block);

        Play(host, 1000, silence: true);

        Assert.Contains(Play(host, 1, silence: true), sample => MathF.Abs(sample) > 0.01f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public unsafe void An_Exception_In_A_Block_Costs_It_The_Reverb_And_No_More(bool inPlace)
    {
        var processor = Prepared();
        IAudioProcessor host = processor;
        using var input = new NativeBus(2, Block);
        using var separate = new NativeBus(2, Block);
        var output = inPlace ? input : separate;
        var inputs = new AudioBusData(1, input.Buffers, default, default);
        var outputs = new AudioBusData(1, output.Buffers, default, default);
        var core = new ReverbCore();
        core.EnsureCapacity(1024);
        core.Prepare(SampleRate);
        var expectedLeft = new float[Block];
        var expectedRight = new float[Block];
        for (var block = 0; block < 20; block++)
        {
            Fill(input, block);
            core.Process(input.Channel(0), input.Channel(1), expectedLeft, expectedRight);
            host.Process(Data(inputs, outputs));
        }

        BrokenCore.Break((ReverbCore)BrokenCore.Read(processor.Renderer, "core"));
        output.SilenceFlags = 3;
        Fill(input, 20);
        float[] left = [.. input.Channel(0)], right = [.. input.Channel(1)];
        var point = new ParameterQueues((PluginIdentity.ToVst3Id(ParamId.Size), [(300, 0.9)]));
        host.Process(Data(new AudioBusData(1, input.Buffers, point.Changes, default), outputs));

        Assert.Equal(left, output.Channel(0).ToArray());
        Assert.Equal(right, output.Channel(1).ToArray());
        Assert.Equal(0UL, output.SilenceFlags);
        Assert.Equal(0, processor.Renderer.PendingPointCount);

        // From the next block on it sounds like a core that has just been emptied, with the value the block brought.
        core.Reset();
        core.Set(ParamId.Size, 0.9f);
        for (var block = 21; block < 40; block++)
        {
            Fill(input, block);
            core.Process(input.Channel(0), input.Channel(1), expectedLeft, expectedRight);
            host.Process(Data(inputs, outputs));

            Assert.Equal(expectedLeft, output.Channel(0).ToArray());
            Assert.Equal(expectedRight, output.Channel(1).ToArray());
        }
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public unsafe void A_Point_That_Is_No_Number_Changes_Nothing(double value)
    {
        int[] ids = [.. ParameterTable.All.Select(info => PluginIdentity.ToVst3Id(info.Id)), PluginIdentity.BypassId];
        foreach (var id in ids)
        {
            // Two hosts send the same good point; one of them sends a bad one after it, and in the next block nothing else.
            EmptySpaceProcessor good = Prepared(), bad = Prepared();
            using var input = new NativeBus(2, Block);
            using var goodOutput = new NativeBus(2, Block);
            using var badOutput = new NativeBus(2, Block);
            for (var block = 0; block < 4; block++)
            {
                Fill(input, block);
                var goodPoints = block == 1 ? new ParameterQueues((id, [(10, 0.7)])) : new ParameterQueues();
                var badPoints = block switch
                {
                    1 => new ParameterQueues((id, [(10, 0.7), (100, value)])),
                    2 => new ParameterQueues((id, [(100, value)])),
                    _ => new ParameterQueues()
                };

                ((IAudioProcessor)good).Process(Data(new AudioBusData(1, input.Buffers, goodPoints.Changes, default), new AudioBusData(1, goodOutput.Buffers, default, default)));
                ((IAudioProcessor)bad).Process(Data(new AudioBusData(1, input.Buffers, badPoints.Changes, default), new AudioBusData(1, badOutput.Buffers, default, default)));

                Assert.Equal(goodOutput.Channel(0).ToArray(), badOutput.Channel(0).ToArray());
                Assert.Equal(goodOutput.Channel(1).ToArray(), badOutput.Channel(1).ToArray());
            }

            Assert.Equal(State(good), State(bad));
        }
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(1e30f)]
    [InlineData(1.8e38f)]
    public unsafe void A_Sample_That_Is_No_Sound_Does_Not_Get_Through(float sample)
    {
        IAudioProcessor host = Prepared();
        using var input = new NativeBus(2, Block);
        using var output = new NativeBus(2, Block);
        for (var block = 0; block < 60; block++)
        {
            Fill(input, block);
            if (block == 20)
            {
                input.Channel(0)[100] = sample;
                input.Channel(1)[100] = sample;
            }

            host.Process(Data(new AudioBusData(1, input.Buffers, default, default), new AudioBusData(1, output.Buffers, default, default)));
            for (var channel = 0; channel < 2; channel++)
            {
                foreach (var heard in output.Channel(channel))
                    Assert.InRange(heard, -2f, 2f);
            }
        }
    }

    /// <summary>
    /// A host may stop a plugin whose output is flagged, and need not read the output. So the flag must come neither too early nor
    /// again and again, and what it covers must be exact zeros.
    /// </summary>
    [Theory]
    [InlineData(ReverbMode.Plate, 64)]
    [InlineData(ReverbMode.Plate, 8192)]
    [InlineData(ReverbMode.Freeverb, 512)]
    public unsafe void Silence_Is_Flagged_Once_When_The_Tail_Has_Gone_And_Is_Exact(ReverbMode mode, int frames)
    {
        var processor = new EmptySpaceProcessor();
        processor.Model.TableParameters[(int)ParamId.Mode].NormalizedValue = (double)mode;
        processor.Model.TableParameters[(int)ParamId.Size].NormalizedValue = 0.3;
        IAudioProcessor host = processor;
        host.SetupProcessing(new AudioProcessSetupData(AudioProcessMode.Realtime, AudioSampleSize.Float32, frames, SampleRate));
        using var input = new NativeBus(2, frames);
        using var output = new NativeBus(2, frames);
        var inputs = new AudioBusData(1, input.Buffers, default, default);
        var outputs = new AudioBusData(1, output.Buffers, default, default);
        host.Process(Data(inputs, outputs, frames));
        Assert.Equal(3UL, output.SilenceFlags);   // nothing has been played yet

        for (var block = 0; block < SampleRate / frames; block++)
        {
            Fill(input, block);
            host.Process(Data(inputs, outputs, frames));
            Assert.Equal(0UL, output.SilenceFlags);
        }

        input.Channel(0).Clear();
        input.Channel(1).Clear();
        int[] changes = [0, 0], quiet = [0, 0];
        bool[] flagged = [false, false];
        for (var block = 0; block < 15 * SampleRate / frames; block++)
        {
            host.Process(Data(inputs, outputs, frames));
            for (var channel = 0; channel < 2; channel++)
            {
                var flag = (output.SilenceFlags >> channel & 1) != 0;
                if (flag != flagged[channel])
                    changes[channel]++;

                if (flag && !flagged[channel])
                    Assert.True(quiet[channel] >= 0.1 * SampleRate - frames, $"It is flagged {1000.0 * quiet[channel] / SampleRate:0} ms after the last sound.");

                flagged[channel] = flag;
                foreach (var sample in output.Channel(channel))
                {
                    quiet[channel] = MathF.Abs(sample) > 1.2e-7f ? 0 : quiet[channel] + 1;   // the last bit of 24, -138 dBFS
                    Assert.True(!flag || sample == 0f, $"{sample} is flagged as silence.");
                }
            }
        }

        Assert.Equal([1, 1], changes);
        Assert.Equal([true, true], flagged);
    }

    [Fact]
    public unsafe void A_Flush_Needs_No_Buffers()
    {
        var none = new AudioBusData(0, null, default, default);

        ((IAudioProcessor)Prepared()).Process(Data(none, none, 0));
    }

    [Fact]
    public unsafe void Process_Does_Not_Allocate_In_Steady_State()
    {
        var processor = new EmptySpaceProcessor();
        IAudioProcessor host = processor;
        host.SetupProcessing(new AudioProcessSetupData(AudioProcessMode.Realtime, AudioSampleSize.Float32, Block, SampleRate));
        using var input = new NativeBus(2, Block);
        using var output = new NativeBus(2, Block);
        var inputs = new AudioBusData(1, input.Buffers, default, default);
        var outputs = new AudioBusData(1, output.Buffers, default, default);
        Fill(input, 0);

        var before = 0L;
        for (var i = 0; i < 120; i++)
        {
            if (i == 20)
                before = GC.GetAllocatedBytesForCurrentThread();

            processor.Model.TableParameters[(int)ParamId.Mode].NormalizedValue = (i & 8) != 0 ? 1.0 : 0.0;
            processor.Model.TableParameters[(int)ParamId.Freeze].NormalizedValue = (i & 32) != 0 ? 1.0 : 0.0;
            processor.Model.Bypass.Value = (i & 16) != 0;
            host.Process(Data(inputs, outputs));
            _ = host.TailSamples;
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
