using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Tests;

/// <summary>What becomes of the two sides: the dry sound stays on its own, MIX fades with equal power, and WIDTH goes from one sound for both to two.</summary>
public class StereoTests
{
    private const int SampleRate = 48000;
    private const int Burst = SampleRate / 10;

    // For as long as this, only the dry sound is heard, and by then the burst is over.
    private const int PreDelay = SampleRate / 5;

    /// <summary>A burst of noise on the sides asked for, and what comes out of it in half a second.</summary>
    private static (float[] Burst, float[] Left, float[] Right) Play(ReverbMode mode, float mix, float width, bool onLeft, bool onRight)
    {
        var core = new ReverbCore();
        core.Prepare(SampleRate);
        core.Set(ParamId.Mode, (float)mode);
        core.Set(ParamId.Mix, mix);
        core.Set(ParamId.Width, width);
        core.Set(ParamId.PreDelay, 200f);
        var random = new Random(1);
        var burst = new float[SampleRate / 2];
        for (var i = 0; i < Burst; i++)
            burst[i] = random.NextSingle() - 0.5f;

        float[] silence = new float[burst.Length], left = new float[burst.Length], right = new float[burst.Length];
        core.Process(onLeft ? burst : silence, onRight ? burst : silence, left, right);

        return (burst, left, right);
    }

    [Theory]
    [InlineData(ReverbMode.Plate)]
    [InlineData(ReverbMode.Freeverb)]
    public void The_Dry_Sound_Stays_On_Its_Side(ReverbMode mode)
    {
        foreach (var onLeft in new[] { true, false })
        {
            var (burst, left, right) = Play(mode, 0f, 1f, onLeft, !onLeft);
            Assert.Equal(burst, onLeft ? left : right);
            Assert.All(onLeft ? right : left, sample => Assert.Equal(0f, sample));
        }
    }

    [Theory]
    [InlineData(ReverbMode.Plate)]
    [InlineData(ReverbMode.Freeverb)]
    public void Mix_Fades_From_Dry_To_Wet_With_Equal_Power(ReverbMode mode)
    {
        var (_, wetLeft, wetRight) = Play(mode, 1f, 1f, true, true);
        foreach (var mix in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f })
        {
            var (burst, left, right) = Play(mode, mix, 1f, true, true);
            float dry = MathF.Cos(mix * MathF.PI / 2f), wet = MathF.Sin(mix * MathF.PI / 2f);
            for (var i = 0; i < burst.Length; i++)
            {
                Assert.Equal(i < PreDelay ? dry * burst[i] : wet * wetLeft[i], left[i], 1e-6f);
                Assert.Equal(i < PreDelay ? dry * burst[i] : wet * wetRight[i], right[i], 1e-6f);
            }
        }
    }

    [Theory]
    [InlineData(ReverbMode.Plate)]
    [InlineData(ReverbMode.Freeverb)]
    public void Width_Goes_From_One_Sound_For_Both_Sides_To_Two(ReverbMode mode)
    {
        Assert.InRange(Likeness(1f), -0.2, 0.2);
        Assert.InRange(Likeness(0.5f), 0.4, 0.75);

        var (_, left, right) = Play(mode, 1f, 0f, true, true);
        Assert.Equal(left, right);
        Assert.Contains(left, sample => sample != 0f);

        double Likeness(float width)
        {
            var (_, one, other) = Play(mode, 1f, width, true, true);

            return Sum(one, other) / Math.Sqrt(Sum(one, one) * Sum(other, other));
        }

        static double Sum(float[] one, float[] other) => one.Zip(other, (a, b) => (double)a * b).Sum();
    }

    /// <summary>The input is summed to mono in front of the tank: a sound with the two sides against each other gets no reverb.</summary>
    [Theory]
    [InlineData(ReverbMode.Plate)]
    [InlineData(ReverbMode.Freeverb)]
    public void Both_Sides_Get_The_Reverb_Of_Either(ReverbMode mode)
    {
        var (_, left, right) = Play(mode, 1f, 1f, true, false);
        var (_, otherLeft, otherRight) = Play(mode, 1f, 1f, false, true);
        Assert.Equal(left[PreDelay..], otherLeft[PreDelay..]);
        Assert.Equal(right[PreDelay..], otherRight[PreDelay..]);
        Assert.Contains(left[PreDelay..], sample => sample != 0f);
        Assert.Contains(right[PreDelay..], sample => sample != 0f);
    }
}
