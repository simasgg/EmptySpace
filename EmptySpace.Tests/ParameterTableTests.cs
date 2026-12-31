using System.Globalization;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Tests;

/// <summary>
/// The parameter table both plugin formats and the editor read. Its layout is the identity of every
/// saved project and automation lane (append-only), the VST2 names are frozen, and all but three fit the
/// seven letters VST2 has room for, the defaults are the Default preset row, values map linearly onto a
/// host's 0..1, and the readouts are exactly the strings the 1.1 editor drew — and read back.
/// </summary>
public class ParameterTableTests
{
    private static ParamInfo Get(ParamId id) => ParameterTable.Get(id);

    [Fact]
    public void A_Value_That_Is_No_Number_Is_The_Default()
    {
        foreach (var info in ParameterTable.All)
        {
            Assert.Equal(info.Default, info.FromNormalized(float.NaN));
            Assert.Equal(info.Default, info.Clamp(float.NaN));
        }
    }

    [Fact]
    public void Layout_Is_Pinned()
    {
        string[] expected = ["Mix", "Size", "Damping", "Width", "PreDelay", "Freeze", "Mode", "Bass", "ModDepth", "ModRate", "HighCut", "LowCut", "Diffusion", "ModShape"];

        Assert.Equal(expected, Enum.GetNames<ParamId>());
        Assert.Equal(expected.Length, ParameterTable.Count);
        for (var i = 0; i < ParameterTable.Count; i++)
            Assert.Equal((ParamId)i, ParameterTable.All[i].Id);
    }

    [Fact]
    public void Vst2_Host_Names_Are_Frozen_And_A_Host_Shows_Seven_Letters_Of_Them()
    {
        string[] names = ["Mix", "Size", "Damping", "Width", "PreDelay", "Freeze", "Mode", "Bass", "ModDepth", "ModRate", "HighCut", "LowCut", "Diffuse", "ModShape"];

        Assert.Equal(names, ParameterTable.All.Select(info => info.HostName));

        // Three of 1.1 are too long. They stay: hosts that save settings by name know them as they show them, cut.
        Assert.Equal(["PreDelay", "ModDepth", "ModShape"], names.Where(name => name.Length > 7));
        Assert.Equal(names.Length, names.Select(name => name[..Math.Min(7, name.Length)]).Distinct().Count());
        Assert.All(ParameterTable.All.SelectMany(info => info.HostItems.Append(info.ShortTitle)), text => Assert.InRange(text.Length, 1, 7));
        Assert.Equal(ParameterTable.Count, ParameterTable.All.Select(info => info.Title).Distinct().Count());
    }

    [Fact]
    public void Defaults_Are_The_Default_Preset_Row()
    {
        var factoryReset = ReverbPresets.All[0];

        foreach (var info in ParameterTable.All)
            Assert.Equal(factoryReset.ValueOf(info.Id), info.Default);
    }

    [Fact]
    public void Switches_Are_Two_Named_Steps()
    {
        Assert.Equal(["Off", "On"], Get(ParamId.Freeze).Items);
        Assert.Equal(["Plate", "Freeverb"], Get(ParamId.Mode).Items);
        Assert.Equal(["Sine", "Drift"], Get(ParamId.ModShape).Items);
        Assert.All(ParameterTable.All, info => Assert.Equal(info.Kind == ParamKind.Continuous ? 0 : 1, info.StepCount));
        Assert.True(ParameterTable.SwitchOn(0.5f));
        Assert.False(ParameterTable.SwitchOn(0.49f));
        Assert.Equal(1, ParameterTable.SwitchIndex(0.6f, 2));
    }

    [Fact]
    public void Values_Map_Linearly_Onto_The_Hosts_Normalized_Range()
    {
        var preDelay = Get(ParamId.PreDelay);

        Assert.Equal(0.05f, preDelay.ToNormalized(10f), 6);
        Assert.Equal(10f, preDelay.FromNormalized(0.05f), 4);
        Assert.Equal(1f, preDelay.ToNormalized(500f));
        Assert.Equal(0f, preDelay.FromNormalized(-1f));

        foreach (var info in ParameterTable.All)
        {
            for (var n = 0f; n <= 1f; n += 0.125f)
                Assert.Equal(n, info.ToNormalized(info.FromNormalized(n)), 5);
        }
    }

    /// <summary>A pixel is a millisecond, and with Shift a quarter of one: without the digit the knob would turn and nothing would happen.</summary>
    [Theory]
    [InlineData(10f, "10 ms")]
    [InlineData(10.25f, "10.3 ms")]
    [InlineData(10.5f, "10.5 ms")]
    [InlineData(0.25f, "0.3 ms")]
    [InlineData(99.75f, "99.8 ms")]
    [InlineData(99.96f, "100 ms")]
    [InlineData(123.4f, "123 ms")]
    [InlineData(200f, "200 ms")]
    public void The_Pre_Delay_Shows_A_Part_Of_A_Millisecond_Where_There_Is_One(float value, string shown) => Assert.Equal(shown, Get(ParamId.PreDelay).Format(value));

    [Fact]
    public void Readouts_Are_The_1_1_Editor_Strings()
    {
        Assert.Equal("30.0 %", Get(ParamId.Mix).Format(0.30f));
        Assert.Equal("10 ms", Get(ParamId.PreDelay).Format(10f));
        Assert.Equal("1.00 X", Get(ParamId.Bass).Format(0.5f));
        Assert.Equal("0.40 ms", Get(ParamId.ModDepth).Format(0.2f));
        Assert.Equal("1.00 Hz", Get(ParamId.ModRate).Format(0.5f));
        Assert.Equal("Off", Get(ParamId.HighCut).Format(1f));
        Assert.Equal("4472 Hz", Get(ParamId.HighCut).Format(0.5f));
        Assert.Equal("Off", Get(ParamId.LowCut).Format(0f));
        Assert.Equal("141 Hz", Get(ParamId.LowCut).Format(0.5f));
        Assert.Equal("75.0 %", Get(ParamId.Diffusion).Format(0.75f));
        Assert.Equal("On", Get(ParamId.Freeze).Format(1f));
        Assert.Equal("Freeverb", Get(ParamId.Mode).Format(1f));
        Assert.Equal("Sine", Get(ParamId.ModShape).Format(0.2f));
    }

    [Theory]
    [InlineData("")]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("lt-LT")]
    public void Every_Readout_Reads_Back_To_Itself(string language)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);

        // The two cuts are Off at one end, and a hair beside it a frequency again.
        float[] besideTheEnds = [float.BitIncrement(0f), 1e-6f, 1e-4f, 0.002f, 0.0063f, 0.9999f, 0.99999f, 0.999992f, 0.999999f, float.BitDecrement(1f)];
        var positions = Enumerable.Range(0, 1001).Select(step => step / 1000f).Concat(besideTheEnds).ToArray();
        foreach (var info in ParameterTable.All)
        {
            foreach (var position in positions)
            {
                var text = info.Format(info.FromNormalized(position));

                Assert.True(info.TryParse(text, out var value), $"{info.Id} at {position}: '{text}' did not parse");
                Assert.Equal((position, text), (position, info.Format(value)));
            }
        }
    }

    /// <summary>What a person may type, and the readout it becomes. No readout: the text is refused.</summary>
    public static TheoryData<ParamId, string, string?> TypedTexts => new()
    {
        { ParamId.HighCut, "4500", "4500 Hz" },
        { ParamId.HighCut, "4500Hz", "4500 Hz" },
        { ParamId.HighCut, "4.5 kHz", "4500 Hz" },
        { ParamId.HighCut, "4,5k", "4500 Hz" },
        { ParamId.HighCut, "4,500 Hz", "4500 Hz" },
        { ParamId.HighCut, "4,500", "4500 Hz" },
        { ParamId.HighCut, "4 500 Hz", "4500 Hz" },
        { ParamId.HighCut, "4\u00a0500 Hz", "4500 Hz" },
        { ParamId.HighCut, "12,000 Hz", "12000 Hz" },
        { ParamId.HighCut, "4,500.4 Hz", "4500 Hz" },
        { ParamId.HighCut, "4 500,4 Hz", "4500 Hz" },
        { ParamId.HighCut, "4,500 kHz", "4500 Hz" },
        { ParamId.HighCut, "1.5e3 Hz", "1500 Hz" },
        { ParamId.HighCut, "20 kHz", "20000 Hz" },
        { ParamId.HighCut, "96000", "20000 Hz" },
        { ParamId.HighCut, "off", "Off" },
        { ParamId.HighCut, "0 Hz", null },
        { ParamId.HighCut, "1.234,500 Hz", null },
        { ParamId.HighCut, "45 00 Hz", null },
        { ParamId.HighCut, "4500 bananas", null },
        { ParamId.HighCut, "4500 ms", null },
        { ParamId.HighCut, "4 MHz", null },
        { ParamId.LowCut, "1,000 Hz", "1000 Hz" },
        { ParamId.LowCut, "1 000", "1000 Hz" },
        { ParamId.LowCut, "0.1 kHz", "100 Hz" },
        { ParamId.LowCut, "1e2", "100 Hz" },
        { ParamId.LowCut, "20 Hz", "20 Hz" },
        { ParamId.LowCut, "5 Hz", "20 Hz" },
        { ParamId.LowCut, "0,250 Hz", "20 Hz" },
        { ParamId.LowCut, "0", "Off" },
        { ParamId.LowCut, "0 Hz", "Off" },
        { ParamId.LowCut, "OFF", "Off" },
        { ParamId.PreDelay, "50", "50 ms" },
        { ParamId.PreDelay, "50 MS", "50 ms" },
        { ParamId.PreDelay, "0.05 s", "50 ms" },
        { ParamId.PreDelay, "0,05 sec", "50 ms" },
        { ParamId.PreDelay, "1 s", "200 ms" },
        { ParamId.PreDelay, "-5 ms", "0 ms" },
        { ParamId.PreDelay, "100 us", null },
        { ParamId.PreDelay, "1 000 ms", null },
        { ParamId.PreDelay, "50 Hz", null },
        { ParamId.ModDepth, "0.4 ms", "0.40 ms" },
        { ParamId.ModDepth, "0.001 s", "1.00 ms" },
        { ParamId.ModDepth, "400 us", null },
        { ParamId.ModDepth, "20 %", null },
        { ParamId.ModRate, "0,250 Hz", "0.25 Hz" },
        { ParamId.ModRate, "0.001 kHz", "1.00 Hz" },
        { ParamId.ModRate, "2 kHz", "10.00 Hz" },
        { ParamId.ModRate, "0", "0.10 Hz" },
        { ParamId.ModRate, "500 mHz", null },
        { ParamId.Bass, "2x", "2.00 X" },
        { ParamId.Bass, "1,250", "1.25 X" },
        { ParamId.Bass, "1.25 \u00d7", "1.25 X" },
        { ParamId.Bass, "1/2", null },
        { ParamId.Bass, "0 X", null },
        { ParamId.Mix, "45", "45.0 %" },
        { ParamId.Mix, "45.5 %", "45.5 %" },
        { ParamId.Mix, "45,5 %", "45.5 %" },
        { ParamId.Mix, "+45%", "45.0 %" },
        { ParamId.Mix, "4.5e1 %", "45.0 %" },
        { ParamId.Mix, "500 %", "100.0 %" },
        { ParamId.Mix, "-6 dB", null },
        { ParamId.Mix, "50 garbage", null },
        { ParamId.Mix, "50 % wet", null },
        { ParamId.Mix, "5e", null },
        { ParamId.Mix, "1e99", null },
        { ParamId.Mix, "NaN", null },
        { ParamId.Mix, "loud", null },
        { ParamId.Mix, "%", null },
        { ParamId.Mix, "", null },
        { ParamId.Size, "2 s", null },
        { ParamId.Mode, "freeverb", "Freeverb" },
        { ParamId.Mode, "0", "Plate" },
        { ParamId.Mode, "2", null },
        { ParamId.Freeze, "true", "On" },
        { ParamId.Freeze, " on ", "On" },
        { ParamId.Freeze, "0", "Off" },
        { ParamId.Freeze, "sideways", null },
        { ParamId.ModShape, "1", "Drift" },
    };

    [Theory]
    [MemberData(nameof(TypedTexts))]
    public void Typed_Text_Is_Read_In_Display_Units(ParamId id, string text, string? readout)
    {
        foreach (var language in new[] { "", "en-US", "de-DE", "lt-LT" })
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);

            Assert.Equal((language, readout), (language, Get(id).TryParse(text, out var value) ? Get(id).Format(value) : null));
        }
    }
}
