using System.Globalization;
using EmptySpace.Dsp.Freeverb;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Plate;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Tests;

/// <summary>
/// Sanity guards for the factory preset table. Presets are pure data over the existing parameters —
/// nothing here touches an engine's process path — so these tests lock the table instead: the released
/// rows as literals (a name stands for a sound), unique names, Default first, every value in its
/// parameter's range, the dark tone rule on every non-Default row (wet HIGH CUT pinned ≤ 0.55, in-loop
/// Damping ≥ 0.55), and that every value reaches the control of its name on both engines.
/// </summary>
public class ReverbPresetTests
{
    [Fact]
    public void The_Rows_Are_The_Released_Ones()
    {
        // Written by the released 1.2.0, the values in the order of ParamId.
        string[] released =
        [
            "Default: 0.3 0.5 0.5 1 10 0 0 0.5 0.2 0.5 1 0 0.75 0",
            "Cathedral: 0.35 0.95 0.6 1 45 0 0 0.65 0.3 0.35 0.4 0.25 0.85 1",
            "Hall: 0.3 0.8 0.55 1 25 0 0 0.6 0.25 0.45 0.5 0.2 0.8 0",
            "Long chamber: 0.28 0.7 0.65 0.9 15 0 0 0.55 0.2 0.5 0.45 0.3 0.9 1",
            "Rich chamber: 0.3 0.6 0.55 1 12 0 0 0.7 0.35 0.4 0.55 0.2 1 0",
            "Short ambience: 0.22 0.25 0.6 1 5 0 0 0.4 0.15 0.55 0.55 0.35 0.85 1",
        ];

        Assert.Equal(released, ReverbPresets.All.Select(preset => $"{preset.Name}: {string.Join(' ', ParameterTable.All.Select(info => preset.ValueOf(info.Id).ToString(CultureInfo.InvariantCulture)))}"));
        Assert.Equal(released.Length, ReverbPresets.All.Select(preset => preset.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Every_Value_Is_In_Its_Parameter_Range()
    {
        foreach (var p in ReverbPresets.All)
        {
            Assert.InRange(p.Mix, 0f, 1f);
            Assert.InRange(p.Size, 0f, 1f);
            Assert.InRange(p.Damping, 0f, 1f);
            Assert.InRange(p.Width, 0f, 1f);
            Assert.InRange(p.PreDelayMs, 0f, 200f);
            Assert.InRange(p.Bass, 0f, 1f);
            Assert.InRange(p.ModDepth, 0f, 1f);
            Assert.InRange(p.ModRate, 0f, 1f);
            Assert.InRange(p.HighCut, 0f, 1f);
            Assert.InRange(p.LowCut, 0f, 1f);
            Assert.InRange(p.Diffusion, 0f, 1f);
            Assert.False(p.Freeze, $"'{p.Name}' must not ship frozen");
            Assert.Equal(ReverbMode.Plate, p.Mode);
        }
    }

    [Fact]
    public void NonDefault_Rows_Obey_The_Dark_Tone_Rule()
    {
        for (var i = 1; i < ReverbPresets.All.Count; i++)
        {
            var p = ReverbPresets.All[i];
            Assert.True(p.HighCut <= 0.55f, $"'{p.Name}' HighCut {p.HighCut} breaks the dark rule (must be ≤ 0.55)");
            Assert.True(p.Damping >= 0.55f, $"'{p.Name}' Damping {p.Damping} breaks the dark rule (must be ≥ 0.55)");
        }
    }

    [Theory]
    [InlineData(ReverbMode.Plate)]
    [InlineData(ReverbMode.Freeverb)]
    public void A_Row_Turns_The_Controls_Of_Its_Names(ReverbMode engineMode)
    {
        foreach (var p in ReverbPresets.All)
        {
            ReverbEngine engine = engineMode == ReverbMode.Freeverb ? new FreeverbEngine() : new PlateReverbEngine();
            foreach (var info in ParameterTable.All)
                engine.Set(info.Id, p.ValueOf(info.Id));

            Assert.Equal(p.Mix, engine.Mix);
            Assert.Equal(p.Size, engine.Size);
            Assert.Equal(p.Damping, engine.Damping);
            Assert.Equal(p.Width, engine.Width);
            Assert.Equal(p.PreDelayMs, engine.PreDelayMs);
            Assert.Equal(p.Bass, engine.Bass);
            Assert.Equal(p.ModDepth, engine.ModDepth);
            Assert.Equal(p.ModRate, engine.ModRate);
            Assert.Equal(p.HighCut, engine.HighCut);
            Assert.Equal(p.LowCut, engine.LowCut);
            Assert.Equal(p.Diffusion, engine.Diffusion);
            Assert.Equal(p.ModDrift, engine.ModDrift);
            Assert.Equal(p.Freeze, engine.Freeze);
        }
    }

    [Fact]
    public void Find_Is_Case_Insensitive_And_Null_On_Miss()
    {
        Assert.Equal("Cathedral", ReverbPresets.Find("cathedral")?.Name);
        Assert.Equal("Short ambience", ReverbPresets.Find("SHORT AMBIENCE")?.Name);
        Assert.Null(ReverbPresets.Find("Nonexistent"));
    }
}
