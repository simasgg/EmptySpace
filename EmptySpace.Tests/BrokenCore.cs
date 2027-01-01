using System.Reflection;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Tests;

/// <summary>
/// A core that throws in every block until it is reset, as 1.2.0's did with PREDELAY at 0: the plate's pre-delay line
/// writes behind its end. The plugins' tests use it as well.
/// </summary>
internal static class BrokenCore
{
    public static void Break(ReverbCore core)
    {
        var line = Read(Read(core, "plate"), "PreDelay");
        Field(line, "write").SetValue(line, int.MaxValue);
    }

    public static object Read(object owner, string field) => Field(owner, field).GetValue(owner)!;

    private static FieldInfo Field(object owner, string name) => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingFieldException(owner.GetType().Name, name);
}
