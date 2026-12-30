using System.Globalization;
using EmptySpace.Dsp.Parameters;
using Jacobi.Vst.Core;

namespace EmptySpace.Vst2.Tests;

/// <summary>
/// What a host asks and tells by the opcodes, beside playing. Its parameter list shows the panel's readouts
/// and takes them back when they are typed, whatever language Windows speaks. A call that makes no sense is
/// answered and changes nothing: VST.NET would show an exception in a message box, on the thread that asked.
/// </summary>
public class CommandTests
{
    /// <summary>VST2 gives a name, a readout and a unit eight characters each, the end of the string among them.</summary>
    private const int Room = 7;

    private const int PluginId = 0x45735276;

    [Theory]
    [InlineData("")]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("lt-LT")]
    public void Every_Readout_Is_The_Panels_Has_Room_And_Reads_Back(string language) => In(language, () =>
    {
        var commands = new TestHost().Commands;
        foreach (var info in ParameterTable.All)
        {
            for (var step = 0; step <= 100; step++)
            {
                var value = step / 100f;
                commands.SetParameter(info.Index, value);
                string number = commands.GetParameterDisplay(info.Index), unit = commands.GetParameterLabel(info.Index);

                Assert.Equal(info.Format(info.FromNormalized(value)), $"{number} {unit}".Trim().Replace("Freevrb", "Freeverb"));
                Assert.InRange(number.Length, 1, Room);
                Assert.InRange(unit.Length, 0, Room);
                foreach (var typed in new[] { number, $"{number} {unit}", $"{number}{unit}" })
                {
                    commands.SetParameter(info.Index, value > 0.5f ? 0f : 1f);
                    Assert.True(commands.String2Parameter(info.Index, typed), $"\"{typed}\" is refused for {info.Title}.");
                    Assert.Equal((number, unit), (commands.GetParameterDisplay(info.Index), commands.GetParameterLabel(info.Index)));
                }
            }
        }
    });

    [Theory]
    [InlineData(ParamId.Mix, "50", 0.5f)]
    [InlineData(ParamId.Mix, "50 %", 0.5f)]
    [InlineData(ParamId.Mix, "1000", 1f)]
    [InlineData(ParamId.PreDelay, "0.05 s", 0.25f)]
    [InlineData(ParamId.HighCut, "off", 1f)]
    [InlineData(ParamId.LowCut, "1,000 Hz", 1f)]
    [InlineData(ParamId.Freeze, "On", 1f)]
    [InlineData(ParamId.Mode, "Freeverb", 1f)]
    [InlineData(ParamId.Mode, "freevrb", 1f)]
    [InlineData(ParamId.Mode, "plate", 0f)]
    [InlineData(ParamId.Mix, "loud", null)]
    [InlineData(ParamId.Mix, "NaN", null)]
    [InlineData(ParamId.Mix, "5 Hz", null)]
    [InlineData(ParamId.Mode, "Hall", null)]
    public void Typed_Text_Is_Read_As_The_Panel_Writes_It(ParamId id, string text, float? value) => In("de-DE", () =>
    {
        var commands = new TestHost().Commands;
        commands.SetParameter((int)id, 0.4f);

        Assert.Equal(value is not null, commands.String2Parameter((int)id, text));
        Assert.Equal(value ?? 0.4f, commands.GetParameter((int)id), 6);

        // Without a text, the host only asks whether it may offer typing.
        Assert.True(commands.String2Parameter((int)id, null!));
        Assert.True(commands.String2Parameter((int)id, ""));
        Assert.Equal(value ?? 0.4f, commands.GetParameter((int)id), 6);
    });

    [Fact]
    public void The_Properties_Say_What_Kind_A_Parameter_Is()
    {
        var commands = new TestHost().Commands;
        const VstParameterPropertiesFlags shown = VstParameterPropertiesFlags.ParameterSupportsDisplayIndex | VstParameterPropertiesFlags.ParameterSupportsDisplayCategory;
        foreach (var info in ParameterTable.All)
        {
            var properties = commands.GetParameterProperties(info.Index)!;

            Assert.Equal((info.Title, info.ShortTitle, info.Index), (properties.Label, properties.ShortLabel, properties.DisplayIndex));
            Assert.InRange(properties.ShortLabel.Length, 1, Room);
            Assert.Equal((1, "Reverb", 14), (properties.Category, properties.CategoryLabel, properties.ParameterCountInCategory));
            if (info.Kind == ParamKind.Continuous)
            {
                Assert.Equal(shown | VstParameterPropertiesFlags.ParameterUsesFloatStep, properties.Flags);
                Assert.Equal((0.01f, 0.05f, 0.1f), (properties.SmallStepFloat, properties.StepFloat, properties.LargeStepFloat));
            }
            else
            {
                Assert.Equal(shown | VstParameterPropertiesFlags.ParameterIsSwitch | VstParameterPropertiesFlags.ParameterUsesIntegerMinMax | VstParameterPropertiesFlags.ParameterUsesIntStep, properties.Flags);
                Assert.Equal((0, 1, 1, 1), (properties.MinInteger, properties.MaxInteger, properties.StepInteger, properties.LargeStepInteger));
            }
        }
    }

    /// <summary>Calls that make no sense, and the answer to each: nothing there, no, or silence about it.</summary>
    private static Dictionary<string, (Func<IVstPluginCommands24, object?> Make, object? Answer)> Calls
    {
        get
        {
            var calls = new Dictionary<string, (Func<IVstPluginCommands24, object?>, object?)>();
            foreach (var index in new[] { -1, 14, 1000, int.MinValue })
            {
                calls.Add($"value of {index}", (commands => commands.GetParameter(index), 0f));
                calls.Add($"set {index}", (commands => Do(() => commands.SetParameter(index, 0.5f)), null));
                calls.Add($"name of {index}", (commands => commands.GetParameterName(index), ""));
                calls.Add($"readout of {index}", (commands => commands.GetParameterDisplay(index), ""));
                calls.Add($"unit of {index}", (commands => commands.GetParameterLabel(index), ""));
                calls.Add($"automate {index}", (commands => commands.CanParameterBeAutomated(index), false));
                calls.Add($"properties of {index}", (commands => commands.GetParameterProperties(index), null));
                calls.Add($"text for {index}", (commands => commands.String2Parameter(index, "1"), false));
                calls.Add($"typing for {index}", (commands => commands.String2Parameter(index, null!), false));
                calls.Add($"input {index}", (commands => commands.GetInputProperties(index), null));
                calls.Add($"output {index}", (commands => commands.GetOutputProperties(index), null));
            }

            foreach (var program in new[] { -1, 1, 1000 })
            {
                calls.Add($"program {program}", (commands => Do(() => commands.SetProgram(program)) ?? commands.GetProgram(), 0));
                calls.Add($"name of program {program}", (commands => commands.GetProgramNameIndexed(program), null));
            }

            calls.Add("can do nothing", (commands => commands.CanDo(""), VstCanDoResult.Unknown));
            calls.Add("can do null", (commands => commands.CanDo(null!), VstCanDoResult.Unknown));
            calls.Add("can do anything", (commands => commands.CanDo("anything at all"), VstCanDoResult.Unknown));
            foreach (var rate in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0f, -48000f, 1e30f })
                calls.Add($"sample rate {rate}", (commands => Do(() => commands.SetSampleRate(rate)), null));

            foreach (var size in new[] { 0, -1, int.MinValue, int.MaxValue })
                calls.Add($"block size {size}", (commands => Do(() => commands.SetBlockSize(size)), null));

            calls.Add("no events", (commands => commands.ProcessEvents(null!), false));
            calls.Add("no file, program", (commands => commands.BeginLoadProgram(null!), VstCanDoResult.No));
            calls.Add("no file, bank", (commands => commands.BeginLoadBank(null!), VstCanDoResult.No));
            calls.Add("no speakers", (commands => commands.SetSpeakerArrangement(null!, null!), false));
            calls.Add("precision 77", (commands => commands.SetProcessPrecision((VstProcessPrecision)77), false));
            calls.Add("panel nowhere", (commands => commands.EditorOpen(0), false));
            calls.Add("panel in no window", (commands => commands.EditorOpen(0x7FFFFFF0), false));
            calls.Add("close no panel", (commands => Do(commands.EditorClose), null));

            return calls;

            static object? Do(Action call)
            {
                call();
                return null;
            }
        }
    }

    public static TheoryData<string> OddCalls => [.. Calls.Keys];

    [Theory]
    [MemberData(nameof(OddCalls))]
    public void A_Call_That_Makes_No_Sense_Is_Answered_And_Changes_Nothing(string call)
    {
        var (make, answer) = Calls[call];
        TestHost host = new(), untouched = new();

        Assert.Equal(answer, make(host.Commands));

        foreach (var info in ParameterTable.All)
            Assert.Equal(untouched.Commands.GetParameter(info.Index), host.Commands.GetParameter(info.Index));

        for (var block = 0; block < 4; block++)
        {
            var sound = Enumerable.Range(block * TestHost.Block, TestHost.Block).Select(t => MathF.Sin(t * 0.05f)).ToArray();
            var (left, right) = host.Play(sound, sound);
            var (expectedLeft, expectedRight) = untouched.Play(sound, sound);
            Assert.Equal(expectedLeft, left);
            Assert.Equal(expectedRight, right);
        }
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("Dark hall", "Dark hall")]
    [InlineData("My favourite dark hall 1", "My favourite dark hall ")]
    [InlineData("My favourite dark hall 12", "My favourite dark hall ")]
    [InlineData("A name of a preset file, long as it is", "A name of a preset file")]
    public void A_Program_Name_Is_Cut_To_What_The_Host_Reads_Back(string? name, string kept)
    {
        var commands = new TestHost().Commands;

        commands.SetProgramName(name!);

        Assert.Equal(kept, commands.GetProgramName());
        Assert.Equal(kept, commands.GetProgramNameIndexed(0));
    }

    /// <summary>A host's preset file holds the plugin's ID, a name and the fourteen values. Some hosts ask first whether the plugin can load it.</summary>
    [Fact]
    public void A_Preset_File_Goes_In_Again()
    {
        var saved = new TestHost().Commands;
        foreach (var info in ParameterTable.All)
            saved.SetParameter(info.Index, info.Kind == ParamKind.Continuous ? 0.05f + 0.06f * info.Index : 1f);

        var file = ParameterTable.All.Select(info => saved.GetParameter(info.Index)).ToArray();
        var commands = new TestHost().Commands;

        Assert.Equal(VstCanDoResult.Yes, commands.BeginLoadProgram(new VstPatchChunkInfo(1, PluginId, 1200, file.Length)));
        commands.BeginSetProgram();
        commands.SetProgramName("Twenty-seven letters, uncut");
        for (var i = 0; i < file.Length; i++)
            commands.SetParameter(i, file[i]);

        commands.EndSetProgram();

        Assert.Equal(file, ParameterTable.All.Select(info => commands.GetParameter(info.Index)));
        Assert.Equal("Twenty-seven letters, u", commands.GetProgramName());
    }

    [Theory]
    [InlineData(PluginId, 14, 1, VstCanDoResult.Yes)]
    [InlineData(PluginId, 5, 0, VstCanDoResult.Yes)]
    [InlineData(PluginId, 15, 2, VstCanDoResult.No)]
    [InlineData(PluginId, -1, -1, VstCanDoResult.No)]
    [InlineData(PluginId + 1, 14, 1, VstCanDoResult.No)]
    [InlineData(0, 14, 1, VstCanDoResult.No)]
    public void Only_A_File_Of_Its_Own_Can_Be_Loaded(int plugin, int parameters, int programs, VstCanDoResult answer)
    {
        var commands = new TestHost().Commands;
        foreach (var version in new[] { 1100, 1200, 9999 })
        {
            Assert.Equal(answer, commands.BeginLoadProgram(new VstPatchChunkInfo(1, plugin, version, parameters)));
            Assert.Equal(answer, commands.BeginLoadBank(new VstPatchChunkInfo(1, plugin, version, programs)));
        }
    }

    private static void In(string language, Action test)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);
        try
        {
            test();
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
