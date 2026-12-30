using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;
using EmptySpace.Tests;
using EmptySpace.Vst3.Processing;
using NPlug;
using CurvePoint = (int Id, int Offset, double Value);

namespace EmptySpace.Vst3.Tests;

/// <summary>
/// Automation as VST3 has it: a block brings a few points of a curve, which goes in a straight line from one to the
/// next, and from the value the last block ended on to the first. So it sounds the same in blocks of any size, a jump is
/// two points, and a switch turns at its point. More points than there is room for lose nothing but detail.
/// </summary>
public class AutomationTests
{
    private const int SampleRate = 48000;
    private const int LargeBlock = 8192;
    private const int Length = 6 * LargeBlock;

    public static TheoryData<ParamId, double> Ramps
    {
        get
        {
            var ramps = new TheoryData<ParamId, double>();
            foreach (var info in ParameterTable.All.Where(info => info.Kind == ParamKind.Continuous))
            {
                ramps.Add(info.Id, 0.0);
                ramps.Add(info.Id, 1.0);
            }

            return ramps;
        }
    }

    [Theory]
    [MemberData(nameof(Ramps))]
    public void A_Ramp_Sounds_The_Same_In_Blocks_Of_Any_Size(ParamId id, double engine)
    {
        var small = Play(64);
        foreach (var block in new[] { 100, 512, LargeBlock })
        {
            var difference = Difference(small, Play(block));
            Assert.True(difference < -60, $"{id} in blocks of {block} is {difference:0.0} dB off.");
        }

        // From 0 to 1 over the whole length, with one point at the end of each block.
        float[] Play(int block) => AutomationTests.Play(Prepared(block, (ParamId.Mix, 1.0), (ParamId.Mode, engine), (id, 0.0)), block, (start, count) => [(Id(id), count - 1, (start + count) / (double)Length)]);
    }

    [Fact]
    public void A_Curve_Of_More_Points_Than_There_Is_Room_For_Loses_Nothing_But_Detail()
    {
        Assert.True(Curve(0, LargeBlock).Length > BlockRenderer.MaxPoints);
        var processor = Prepared(LargeBlock, (ParamId.Mix, 0.0), (ParamId.Width, 1.0));

        var difference = Difference(Play(Prepared(512, (ParamId.Mix, 0.0), (ParamId.Width, 1.0)), 512, Curve), Play(processor, LargeBlock, Curve));

        Assert.True(difference < -60, $"It is {difference:0.0} dB off.");
        Assert.Equal([0f, 0.25f, 1f], Values(processor, ParamId.Mix, ParamId.Width, ParamId.Freeze));

        // MIX goes up in one large block and down in the next, with a point on five of eight samples. The points of the others come after it.
        static CurvePoint[] Curve(int start, int count) =>
        [
            .. Enumerable.Range(start, count).Where(t => t % 8 is 0 or 1 or 3 or 6 or 7).Select(t => (Id(ParamId.Mix), t - start, Triangle(t + 1))),
            (Id(ParamId.Width), count - 1, Math.Max(0.25, 1.0 - 0.75 * (start + count) / LargeBlock)),
            .. start <= Length / 2 && start + count > Length / 2 ? new[] { (Id(ParamId.Freeze), Length / 2 - start, 1.0) } : [],
        ];

        static double Triangle(int t) => 1.0 - Math.Abs(t % (2 * LargeBlock) / (double)LargeBlock - 1.0);
    }

    [Fact]
    public void A_Jump_Is_Two_Points_And_A_Switch_Turns_At_One()
    {
        const int block = 512, first = 10 * block, jump = 300, at = first + jump;
        var core = new ReverbCore();
        core.EnsureCapacity(block);
        core.Prepare(SampleRate);
        var (left, right) = Signal(Length);
        float[] expectedLeft = new float[Length], expectedRight = new float[Length];
        for (int start = 0, end; start < Length; start = end)
        {
            end = start < at ? Math.Min(start + block, at) : Math.Min(start + block, Length);
            if (start == at)
            {
                core.Set(ParamId.Size, 0.9f);
                core.Set(ParamId.Mode, 1f);
                core.Set(ParamId.ModShape, 1f);
            }

            core.Process(left.AsSpan(start..end), right.AsSpan(start..end), expectedLeft.AsSpan(start..end), expectedRight.AsSpan(start..end));
        }

        var heard = Play(Prepared(block), block, (start, _) => start != first ? [] : [(Id(ParamId.Size), jump - 1, 0.5), (Id(ParamId.Size), jump, 0.9f), (Id(ParamId.Mode), jump, 1.0), (Id(ParamId.ModShape), jump, 1.0)]);

        Assert.Equal([.. expectedLeft, .. expectedRight], heard);
    }

    [Theory]
    [InlineData(512)]
    [InlineData(0)]
    public void Points_Outside_The_Block_Or_Out_Of_Order_Still_End_On_The_Last_One(int frames)
    {
        var renderer = new BlockRenderer();
        renderer.Prepare(SampleRate, 512);
        foreach (var (id, offset, value) in new[]
        {
            (ParamId.Mix, 400, 0.2), (ParamId.Mix, 100, 0.4), (ParamId.Mix, -50, 0.6),
            (ParamId.Width, -1, 0.5),
            (ParamId.Size, frames + 1000, 0.7),
            (ParamId.Freeze, int.MaxValue, 1.0), (ParamId.Diffusion, int.MaxValue, 0.0),
            (ParamId.Bass, int.MinValue, 0.1),
        })
            renderer.AddPoint(offset, Id(id), value);

        if (frames > 0)
            renderer.Render(default, default, new float[frames], new float[frames], frames);
        else
            renderer.Flush();

        var core = (ReverbCore)BrokenCore.Read(renderer, "core");
        Assert.Equal([0.6f, 0.5f, 0.7f, 1f, 0f, 0.1f], new[] { ParamId.Mix, ParamId.Width, ParamId.Size, ParamId.Freeze, ParamId.Diffusion, ParamId.Bass }.Select(core.Get));
        Assert.Equal(0, renderer.PendingPointCount);
    }

    [Fact]
    public void A_Curve_Costs_No_Memory()
    {
        const int block = 512;
        IAudioProcessor host = Prepared(block);
        using var input = new NativeBus(2, block);
        using var output = new NativeBus(2, block);
        Signal(block).Left.CopyTo(input.Channel(0));
        ParameterQueues[] curves =
        [
            new([.. ParameterTable.All.Select(info => (Id(info.Id), new[] { (100, 0.2), (block - 1, 0.9) }))]),
            new([.. ParameterTable.All.Select(info => (Id(info.Id), new[] { (0, 0.8), (300, 0.1) }))]),
        ];

        var before = 0L;
        for (var i = 0; i < 100; i++)
        {
            if (i == 20)
                before = GC.GetAllocatedBytesForCurrentThread();

            Process(host, input, output, block, curves[i % 2]);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static int Id(ParamId id) => PluginIdentity.ToVst3Id(id);

    private static EmptySpaceProcessor Prepared(int block, params (ParamId Id, double Value)[] values)
    {
        var processor = new EmptySpaceProcessor();
        ((IAudioProcessor)processor).SetupProcessing(new AudioProcessSetupData(AudioProcessMode.Realtime, AudioSampleSize.Float32, block, SampleRate));
        foreach (var (id, value) in values)
            processor.Model.TableParameters[(int)id].NormalizedValue = value;

        return processor;
    }

    private static float[] Values(EmptySpaceProcessor processor, params ParamId[] ids)
    {
        var core = (ReverbCore)BrokenCore.Read(processor.Renderer, "core");

        return [.. ids.Select(core.Get)];
    }

    private static unsafe void Process(IAudioProcessor host, NativeBus input, NativeBus output, int frames, ParameterQueues points) =>
        host.Process(new AudioProcessData(IntPtr.Zero, AudioProcessMode.Realtime, AudioSampleSize.Float32, frames, new AudioBusData(1, input.Buffers, points.Changes, default), new AudioBusData(1, output.Buffers, default, default)));

    /// <summary>Plays the signal, with the points each block brings (asked for by its start and its length), and returns the left channel and then the right.</summary>
    private static float[] Play(IAudioProcessor host, int block, Func<int, int, CurvePoint[]> points)
    {
        var (left, right) = Signal(Length);
        var heard = new float[2 * Length];
        using var input = new NativeBus(2, block);
        using var output = new NativeBus(2, block);
        for (var start = 0; start < Length; start += block)
        {
            var frames = Math.Min(block, Length - start);
            left.AsSpan(start, frames).CopyTo(input.Channel(0));
            right.AsSpan(start, frames).CopyTo(input.Channel(1));
            var queues = new ParameterQueues([.. points(start, frames).GroupBy(point => point.Id).Select(queue => (queue.Key, queue.Select(point => (point.Offset, point.Value)).ToArray()))]);
            Process(host, input, output, frames, queues);
            output.Channel(0)[..frames].CopyTo(heard.AsSpan(start));
            output.Channel(1)[..frames].CopyTo(heard.AsSpan(Length + start));
        }

        return heard;
    }

    /// <summary>A few tones, and a click now and then.</summary>
    private static (float[] Left, float[] Right) Signal(int length)
    {
        var left = new float[length];
        var right = new float[length];
        for (var t = 0; t < length; t++)
        {
            left[t] = 0.3f * MathF.Sin(t * 0.031f) + 0.2f * MathF.Sin(t * 0.117f) + (t % 5000 == 0 ? 0.4f : 0f);
            right[t] = 0.3f * MathF.Sin(t * 0.043f) - 0.2f * MathF.Sin(t * 0.291f);
        }

        return (left, right);
    }

    /// <summary>How far the second is off the first, in dB below its level.</summary>
    private static double Difference(float[] first, float[] second)
    {
        double sound = 0, difference = 1e-30;
        for (var i = 0; i < first.Length; i++)
        {
            sound += first[i] * (double)first[i];
            difference += (first[i] - second[i]) * (double)(first[i] - second[i]);
        }

        return 10 * Math.Log10(difference / sound);
    }
}
