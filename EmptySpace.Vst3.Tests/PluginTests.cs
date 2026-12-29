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
    public void The_Tail_Is_Four_Seconds_At_The_Rate_And_Infinite_While_Frozen()
    {
        var processor = new EmptySpaceProcessor();
        IAudioProcessor host = processor;
        host.SetupProcessing(new AudioProcessSetupData(AudioProcessMode.Realtime, AudioSampleSize.Float32, Block, SampleRate));

        Assert.Equal(4u * SampleRate, host.TailSamples);
        Assert.True(host.CanProcessSampleSize(AudioSampleSize.Float32));
        Assert.False(host.CanProcessSampleSize(AudioSampleSize.Float64));

        processor.Renderer.Set(ParamId.Freeze, 1.0);

        Assert.Equal(uint.MaxValue, host.TailSamples);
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

        // Garbage changes nothing.
        ((IAudioProcessor)target).SetState(new MemoryStream("nonsense"u8.ToArray()));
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
        Assert.Equal(0, processor.Renderer.PendingEventCount);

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

    [Fact]
    public unsafe void Buffers_The_Host_Left_Out_Are_No_Reason_For_An_Exception()
    {
        IAudioProcessor host = Prepared();
        using var input = new NativeBus(2, Block);
        using var output = new NativeBus(2, Block);
        output.Channel(0).Fill(7f);
        output.Channel(1).Fill(7f);

        input.LeaveOut();
        host.Process(Data(new AudioBusData(1, input.Buffers, default, default), new AudioBusData(1, output.Buffers, default, default)));
        Assert.All(output.Channel(0).ToArray(), sample => Assert.Equal(0f, sample));
        Assert.All(output.Channel(1).ToArray(), sample => Assert.Equal(0f, sample));

        output.LeaveOut();
        host.Process(Data(new AudioBusData(1, input.Buffers, default, default), new AudioBusData(1, output.Buffers, default, default)));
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

    [Fact]
    public unsafe void Silence_Is_Flagged_Once_The_Tail_Has_Gone_And_A_Flush_Needs_No_Buffers()
    {
        var processor = new EmptySpaceProcessor();
        IAudioProcessor host = processor;
        host.SetupProcessing(new AudioProcessSetupData(AudioProcessMode.Realtime, AudioSampleSize.Float32, Block, SampleRate));
        using var input = new NativeBus(2, Block);
        using var output = new NativeBus(2, Block);
        var inputs = new AudioBusData(1, input.Buffers, default, default);
        var outputs = new AudioBusData(1, output.Buffers, default, default);

        for (var block = 0; block < 1000; block++)
            host.Process(Data(inputs, outputs));

        Assert.Equal(3UL, output.SilenceFlags);

        var none = new AudioBusData(0, null, default, default);
        host.Process(Data(none, none, 0));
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
            processor.Model.Bypass.Value = (i & 16) != 0;
            host.Process(Data(inputs, outputs));
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
