using System.Reflection;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Tests;

/// <summary>
/// Silence is cheap. A tail that rings out halves and halves again until its numbers are too small for the processor's
/// usual format, and it takes several times as long with each of those. They have to become 0 instead.
/// </summary>
public class DenormalTests
{
    private const int SampleRate = 44100;
    private const int Block = 4410;

    /// <summary>Counts such numbers in everything the engines hold: what they delay, filter and glide.</summary>
    private static Dictionary<string, int> Find(ReverbCore core)
    {
        var found = new Dictionary<string, int>();
        Look(core, "core");

        return found;

        void Look(object? value, string name)
        {
            switch (value)
            {
                case float number:
                    Count(number, name);
                    break;
                case float[] numbers:
                    foreach (var number in numbers)
                        Count(number, name);

                    break;
                case Array many:
                    foreach (var one in many)
                        Look(one, name);

                    break;
                case not null when value.GetType() is { IsEnum: false } type && type.Assembly == typeof(ReverbCore).Assembly:
                    // One class at a time: a type does not tell of the private fields it inherits.
                    for (var part = type; part != null; part = part.BaseType)
                    {
                        foreach (var field in part.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                            Look(field.GetValue(value), $"{name}.{field.Name}");
                    }

                    break;
            }
        }

        void Count(float number, string name)
        {
            if (float.IsSubnormal(number))
                found[name] = found.GetValueOrDefault(name) + 1;
        }
    }

    [Theory]
    [InlineData(0f, true)]   // the plate's damping then lets everything pass as it is
    [InlineData(0f, false)]
    [InlineData(0.5f, true)]
    [InlineData(0.5f, false)]
    public void A_Tail_Rings_Out_Without_One(float damping, bool up)
    {
        var core = new ReverbCore();
        core.EnsureCapacity(Block);
        core.Prepare(SampleRate);
        Turn(!up);
        core.Set(ParamId.Size, 0f);
        core.Set(ParamId.Damping, damping);
        var random = new Random(1);
        float[] sound = [.. Enumerable.Range(0, Block).Select(_ => random.NextSingle() - 0.5f)], silence = new float[Block], left = new float[Block], right = new float[Block];
        core.Process(sound, silence, left, right);

        // Every glide ends in this silence, too.
        Turn(up);
        for (var tenth = 0; tenth < 400; tenth++)
        {
            Assert.Empty(Find(core));
            core.Process(silence, silence, left, right);
        }

        Assert.All(left.Concat(right), sample => Assert.Equal(0f, sample));

        void Turn(bool all)
        {
            foreach (var info in ParameterTable.All.Where(info => info.Id is not (ParamId.Size or ParamId.Damping or ParamId.Freeze)))
                core.Set(info.Id, all ? info.Max : info.Min);
        }
    }
}
