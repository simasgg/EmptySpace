using System.Text;
using System.Text.Json;
using EmptySpace.Dsp.Parameters;

namespace EmptySpace.Vst3.Tests;

/// <summary>
/// What a host may hand over as a state, through the plugin's own table of functions. One that can be read is loaded
/// whole, whatever stands around it, from a newer version, or without some of the parameters. Anything else is refused
/// with an error code and changes nothing. The processor and the controller agree on every one of them. A state of the
/// first release comes back as it was. NPlug's second way in, the raw numbers of a unit, is closed.
/// </summary>
public class StateTests
{
    private const string Whole = """{"format":"EmptySpace","version":1,"parameters":{"Mix":0.9,"Size":0.8,"Damping":0.1,"Width":0.2,"PreDelay":120,"Freeze":1,"Mode":1,"Bass":0.9,"ModDepth":0.7,"ModRate":0.8,"HighCut":0.4,"LowCut":0.3,"Diffusion":0.2,"ModShape":1},"bypass":true}""";
    private const string MixAlone = """{"format":"EmptySpace","version":1,"parameters":{"Mix":0.9}}""";
    private const string Before = """{"format":"EmptySpace","version":1,"parameters":{"Mix":0.42,"Size":0.6,"Width":0.77,"PreDelay":20,"Bass":0.4,"ModShape":1},"bypass":true}""";

    private static readonly int[] Ids = [.. ParameterTable.All.Select(info => PluginIdentity.ToVst3Id(info.Id)), PluginIdentity.BypassId];

    /// <summary>What it is called, its bytes, and the plain state that means the same.</summary>
    public static TheoryData<string, byte[], string> Readable => new()
    {
        { "as it was saved", Bytes(Whole), Whole },
        { "a byte order mark in front", [0xEF, 0xBB, 0xBF, .. Bytes(Whole)], Whole },
        { "a zero behind it", [.. Bytes(Whole), 0], Whole },
        { "64 zeros behind it", [.. Bytes(Whole), .. new byte[64]], Whole },
        { "text behind it", Bytes(Whole + "xyz"), Whole },
        { "written twice", Bytes(Whole + Whole), Whole },
        { "from a newer version", Bytes(Whole.Replace("\"version\":1", "\"version\":2").Replace("\"Mix\"", "\"Ducking\":[1,2],\"Mix\"").Replace("\"bypass\"", "\"preset\":{\"name\":\"Hall\"},\"bypass\"")), Whole },
        { "a version that is a word", Bytes(Whole.Replace("\"version\":1", "\"version\":\"abc\"")), Whole },
        { "no format and no version", Bytes(Whole.Replace("\"format\":\"EmptySpace\",\"version\":1,", "")), Whole },
        { "a broken key in front of the values", Bytes(Whole.Replace("\"Mix\"", "\"\\ud800\":1,\"Mix\"")), Whole },
        { "one parameter", Bytes(MixAlone), MixAlone },
        { "a value twice", Bytes(MixAlone.Replace("\"Mix\":0.9", "\"Mix\":0.1,\"Mix\":0.9")), MixAlone },
        { "values outside their range", Bytes("""{"parameters":{"Mix":-5,"PreDelay":1e9,"ModShape":7}}"""), """{"parameters":{"Mix":0,"PreDelay":200,"ModShape":1}}""" },
    };

    public static TheoryData<string, byte[]> Unreadable => new()
    {
        { "nothing", [] },
        { "a zero", [0] },
        { "no JSON", Bytes("hello") },
        { "cut in half", Bytes(Whole[..(Whole.Length / 2)]) },
        { "cut before the last bracket", Bytes(Whole[..^1]) },
        { "in UTF-16", Encoding.Unicode.GetBytes(Whole) },
        { "a list", Bytes("[1,2]") },
        { "no parameters", Bytes("""{"format":"EmptySpace","version":1}""") },
        { "the parameters are a list", Bytes("""{"format":"EmptySpace","version":1,"parameters":[0.1,0.2]}""") },
        { "none of the parameters", Bytes("""{"format":"EmptySpace","version":1,"parameters":{}}""") },
        { "the parameters of something else", Bytes("""{"parameters":{"Gain":0.9,"mix":0.9}}""") },
        { "another plugin's", Bytes(Whole.Replace("EmptySpace", "Noumenon")) },
        { "a format that is no text", Bytes(Whole.Replace("\"format\":\"EmptySpace\"", "\"format\":1")) },
        { "a broken format", Bytes(Whole.Replace("\"format\":\"EmptySpace\"", "\"format\":\"\\ud800\"")) },
        { "a value that is a text", Bytes(Whole.Replace("\"Bass\":0.9", "\"Bass\":\"0.9\"")) },
        { "a value that is null", Bytes(Whole.Replace("\"ModShape\":1", "\"ModShape\":null")) },
        { "a value beyond all numbers", Bytes(Whole.Replace("\"LowCut\":0.3", "\"LowCut\":1e999")) },
        { "a bypass that is a number", Bytes(Whole.Replace("\"bypass\":true", "\"bypass\":1")) },
        { "a broken key where values are missing", Bytes(MixAlone.Replace("\"Mix\"", "\"\\ud800\":1,\"Mix\"")) },
        { "100 lists in one another", Bytes(MixAlone.Replace("\"version\":1", "\"version\":" + new string('[', 100) + new string(']', 100))) },
        { "a comment", Bytes(MixAlone.Replace("{\"Mix\"", "{/*x*/\"Mix\"")) },
        { "NPlug's raw numbers", Raw() },
    };

    /// <summary>Both texts were written by the released 1.2.0: as it starts, and with every value changed.</summary>
    [Fact]
    public void What_The_First_Release_Saved_Is_Loaded_And_Saved_Again_As_It_Was()
    {
        const string start = """{"format":"EmptySpace","version":1,"parameters":{"Mix":0.3,"Size":0.5,"Damping":0.5,"Width":1,"PreDelay":10,"Freeze":0,"Mode":0,"Bass":0.5,"ModDepth":0.2,"ModRate":0.5,"HighCut":1,"LowCut":0,"Diffusion":0.75,"ModShape":0},"bypass":false}""";
        const string changed = """{"format":"EmptySpace","version":1,"parameters":{"Mix":0.9,"Size":0.8,"Damping":0.1,"Width":0.2,"PreDelay":120.00001,"Freeze":1,"Mode":1,"Bass":0.9,"ModDepth":0.7,"ModRate":0.85,"HighCut":0.4,"LowCut":0.3,"Diffusion":0.25,"ModShape":1},"bypass":true}""";
        using var processor = new NativeProcessor();
        using var controller = new NativeController();
        Assert.Equal(start, Encoding.UTF8.GetString(processor.GetState()));

        Assert.Equal(NativeInstance.Ok, processor.SetState(Bytes(changed)));
        Assert.Equal(NativeInstance.Ok, controller.SetComponentState(Bytes(changed)));

        Assert.Equal(changed, Encoding.UTF8.GetString(processor.GetState()));
        int[] ids = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 1000];
        Assert.Equal([0.9, 0.8, 0.1, 0.2, 0.6, 1.0, 1.0, 0.9, 0.7, 0.85, 0.4, 0.3, 0.25, 1.0, 1.0], ids.Select(id => Math.Round(controller[id], 5)));
    }

    [Theory]
    [MemberData(nameof(Readable))]
    public void A_State_That_Can_Be_Read_Is_Loaded_Whole(string name, byte[] state, string meaning)
    {
        using var processor = Processor();
        using var controller = Controller();

        Assert.Equal((name, NativeInstance.Ok), (name, processor.SetState(state)));
        Assert.Equal((name, NativeInstance.Ok), (name, controller.SetComponentState(state)));

        Assert.Equal(Values(Bytes(meaning)), Values(processor.GetState()));
        Assert.Equal(Values(Bytes(meaning)), Values(controller));
    }

    [Theory]
    [MemberData(nameof(Unreadable))]
    public void Any_Other_Is_Refused_And_Changes_Nothing(string name, byte[] state)
    {
        using var processor = Processor();
        using var controller = Controller();
        var saved = processor.GetState();

        Assert.True(processor.SetState(state) < 0, $"The processor took it: {name}");
        Assert.True(controller.SetComponentState(state) < 0, $"The controller took it: {name}");

        Assert.Equal(saved, processor.GetState());
        Assert.Equal(Values(saved), Values(controller));
    }

    [Fact]
    public void A_Stream_Is_Read_From_Where_It_Stands_And_One_That_Breaks_Off_Is_Refused()
    {
        using var processor = Processor();
        using var controller = Controller();
        var saved = processor.GetState();
        foreach (var piece in new[] { 1, 7, int.MaxValue })
        {
            using NativeStream forProcessor = new(Bytes(Whole), piece: piece, failsAt: 150), forController = new(Bytes(Whole), piece: piece, failsAt: 150);
            var breaksOff = piece < 150;
            Assert.Equal(breaksOff, processor.SetState(forProcessor) < 0);
            Assert.Equal(breaksOff, controller.SetComponentState(forController) < 0);
            Assert.Equal(breaksOff ? Values(saved) : Values(Bytes(Whole)), Values(processor.GetState()));
            Assert.Equal(breaksOff ? Values(saved) : Values(Bytes(Whole)), Values(controller));
        }

        using var inTheMiddle = new NativeStream(Bytes("HEADER" + MixAlone + "TRAILER"), position: 6, piece: 5);
        Assert.Equal(NativeInstance.Ok, processor.SetState(inTheMiddle));
        Assert.Equal(Values(Bytes(MixAlone)), Values(processor.GetState()));
    }

    [Fact]
    public void The_Raw_Numbers_Of_A_Unit_Are_Neither_Given_Nor_Taken()
    {
        using var processor = Processor();
        using var controller = Controller();
        var saved = processor.GetState();
        for (var unit = -1; unit < 8; unit++)
        {
            var (supported, get, bytes, set) = processor.RawUnit(unit, Raw());
            Assert.Equal((NativeInstance.False, 0), (supported, bytes));
            Assert.True(get < 0 && set < 0, $"unit {unit}: get {get:X}, set {set:X}");
            Assert.True(controller.SetRawUnit(unit, Raw()) < 0, $"unit {unit} of the controller");
        }

        Assert.Equal(saved, processor.GetState());
        Assert.Equal(Values(saved), Values(controller));
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>What NPlug saves by itself: every value from 0 to 1, one behind the other.</summary>
    private static byte[] Raw() => [.. Enumerable.Repeat(0.25, ParameterTable.Count + 1).SelectMany(BitConverter.GetBytes)];

    private static NativeProcessor Processor()
    {
        var processor = new NativeProcessor();
        Assert.Equal(NativeInstance.Ok, processor.SetState(Bytes(Before)));

        return processor;
    }

    private static NativeController Controller()
    {
        var controller = new NativeController();
        Assert.Equal(NativeInstance.Ok, controller.SetComponentState(Bytes(Before)));

        return controller;
    }

    /// <summary>Every value of a state from 0 to 1, the default where it is missing, and the bypass behind them.</summary>
    private static double[] Values(byte[] state)
    {
        using var document = JsonDocument.Parse(state);
        var parameters = document.RootElement.GetProperty("parameters");
        var bypass = document.RootElement.TryGetProperty("bypass", out var on) && on.GetBoolean();

        return [.. ParameterTable.All.Select(info => Math.Round(info.ToNormalized(parameters.TryGetProperty(info.Id.ToString(), out var value) ? value.GetSingle() : info.Default), 5)), bypass ? 1 : 0];
    }

    private static double[] Values(NativeController controller) => [.. Ids.Select(id => Math.Round(controller[id], 5))];
}
