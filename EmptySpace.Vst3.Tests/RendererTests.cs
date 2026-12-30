using System.Reflection;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;
using EmptySpace.Tests;
using EmptySpace.Vst3.Processing;

namespace EmptySpace.Vst3.Tests;

/// <summary>
/// The block renderer the processor drives: a block cut without a change renders bit-identically to an uncut one, the
/// bypass point drives the core's soft bypass, a flush applies everything at once, and silence is flagged. How a curve
/// is played is in <see cref="AutomationTests"/>.
/// </summary>
public class RendererTests
{
    private const int SampleRate = 48000;
    private const int Block = 512;

    private static BlockRenderer Prepared()
    {
        var renderer = new BlockRenderer();
        renderer.Prepare(SampleRate, Block);

        return renderer;
    }

    private static (float[] Left, float[] Right) Signal(int length, int start)
    {
        var left = new float[length];
        var right = new float[length];
        for (var i = 0; i < length; i++)
        {
            var t = start + i;
            left[i] = 0.5f * MathF.Sin(t * 0.031f) + 0.3f * MathF.Sin(t * 0.117f);
            right[i] = 0.4f * MathF.Sin(t * 0.043f) - 0.25f * MathF.Sin(t * 0.091f);
        }

        return (left, right);
    }

    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(-48000.0, -1)]
    [InlineData(1e300, int.MaxValue)]
    [InlineData(double.NaN, int.MinValue)]
    [InlineData(double.PositiveInfinity, 1)]
    public void A_Set_Up_That_Makes_No_Sense_Leaves_The_Last_One(double sampleRate, int maxFrames)
    {
        BlockRenderer odd = Prepared(), plain = Prepared();
        odd.Prepare(sampleRate, maxFrames);
        Assert.Equal(SampleRate, odd.SampleRate);

        const int length = 5000;   // more than any of the two set-ups announced
        var (left, right) = Signal(length, 0);
        float[] oddLeft = new float[length], oddRight = new float[length], plainLeft = new float[length], plainRight = new float[length];
        odd.Render(left, right, oddLeft, oddRight, length);
        plain.Render(left, right, plainLeft, plainRight, length);

        Assert.Equal(plainLeft, oddLeft);
        Assert.Equal(plainRight, oddRight);
    }

    [Fact]
    public void A_Cut_Without_A_Change_Renders_As_If_Uncut()
    {
        var cut = Prepared();
        var whole = Prepared();
        var cutLeft = new float[Block];
        var cutRight = new float[Block];
        var wholeLeft = new float[Block];
        var wholeRight = new float[Block];

        for (var block = 0; block < 20; block++)
        {
            var (left, right) = Signal(Block, block * Block);
            cut.AddPoint(17, PluginIdentity.ToVst3Id(ParamId.Mix), ParameterTable.Get(ParamId.Mix).ToNormalized(0.30f));
            cut.AddPoint(401, PluginIdentity.ToVst3Id(ParamId.Width), 1.0);
            cut.Render(left, right, cutLeft, cutRight, Block);
            whole.Render(left, right, wholeLeft, wholeRight, Block);

            Assert.Equal(wholeLeft, cutLeft);
            Assert.Equal(wholeRight, cutRight);
        }
    }

    [Fact]
    public void The_Bypass_Point_Glides_To_The_Dry_Input()
    {
        var renderer = Prepared();
        var outLeft = new float[Block];
        var outRight = new float[Block];
        var (left, right) = Signal(Block, 0);

        renderer.AddPoint(0, PluginIdentity.BypassId, 1.0);
        for (var block = 0; block < 200; block++)
            renderer.Render(left, right, outLeft, outRight, Block);

        Assert.Equal(left, outLeft);
        Assert.Equal(right, outRight);
    }

    [Fact]
    public void A_Flush_Applies_Every_Point_At_Once_And_Unknown_Ids_Are_Ignored()
    {
        var renderer = Prepared();
        renderer.AddPoint(0, PluginIdentity.ToVst3Id(ParamId.Freeze), 1.0);
        renderer.AddPoint(0, 77777, 0.5);
        Assert.Equal(1, renderer.PendingPointCount);

        renderer.Flush();

        Assert.Equal(0, renderer.PendingPointCount);
        Assert.Equal(1f, ((ReverbCore)BrokenCore.Read(renderer, "core")).Get(ParamId.Freeze));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(1e-6f)]
    public void Only_What_Is_Below_The_Limit_For_A_While_Is_Silence(float sample)
    {
        var renderer = Prepared();
        var (left, right) = (new float[Block], new float[Block]);
        Assert.Equal(3UL, renderer.Render(default, default, left, right, Block));   // an empty core has been silent all along

        // A sample as the last one of what the core rendered.
        ((float[])BrokenCore.Read(renderer, "outputLeft"))[Block - 1] = sample;
        Assert.Equal(2UL, Write(renderer, left, right));
        Assert.Equal(sample, left[Block - 1]);

        ((float[])BrokenCore.Read(renderer, "outputLeft"))[Block - 1] = 1e-7f;
        for (var block = 0; block < SampleRate / 10 / Block; block++)
            Assert.Equal(2UL, Write(renderer, left, right));

        Assert.Equal(1e-7f, left[Block - 1]);
        Assert.Equal(3UL, Write(renderer, left, right));
        Assert.Equal(0f, left[Block - 1]);

        ((float[])BrokenCore.Read(renderer, "outputLeft"))[Block - 1] = sample;
        Assert.Equal(2UL, Write(renderer, left, right));
        renderer.Reset();
        Assert.Equal(3UL, renderer.Render(default, default, left, right, Block));
    }

    private static ulong Write(BlockRenderer renderer, float[] left, float[] right) => (ulong)typeof(BlockRenderer).GetMethod("Write", BindingFlags.NonPublic | BindingFlags.Instance)!.CreateDelegate<WriteCall>(renderer)(left, right, left.Length);

    private delegate ulong WriteCall(Span<float> outLeft, Span<float> outRight, int count);
}
