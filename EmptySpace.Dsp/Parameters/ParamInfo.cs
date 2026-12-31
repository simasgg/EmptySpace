using System.Globalization;
using System.Text.RegularExpressions;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Dsp.Parameters;

/// <summary>How a parameter behaves for a host: a continuous range, an on/off toggle, or a list of named choices.</summary>
public enum ParamKind
{
    Continuous,
    Toggle,
    Choice,
}

/// <summary>The panel section a parameter belongs to; the VST3 module groups its parameters into units by it.</summary>
public enum ParamGroup
{
    Main,
    Damping,
    Shape,
    Eq,
    Mod,
}

/// <summary>How a parameter's value reads as text — the editor's readout and the host's display alike.</summary>
public enum ParamDisplay
{
    Percent,
    Milliseconds,
    BassMultiplier,
    ModDepth,
    ModRate,
    HighCut,
    LowCut,
    Items,
}

/// <summary>
/// One row of <see cref="ParameterTable"/>: everything every layer needs to know about a parameter.
/// The VST2 host name is frozen, because some hosts save settings under it, and a host shows seven
/// letters of it; the VST3 title is free, so it is the panel's word spelled out. Values are
/// <b>plain</b>, in the parameter's own units (0..1 for most, milliseconds for Pre-Delay, 0/1 for the
/// switches) — exactly what the engines take — and map linearly onto a host's normalized 0..1, the
/// same mapping VST.NET's <c>Normalize()</c> applies, so a normalized value means the same thing in
/// both formats. <see cref="Format"/> is the text the editor and the hosts show;
/// <see cref="TryParse"/> reads typed text back.
/// </summary>
public sealed class ParamInfo
{
    /// <summary>
    /// The cuts are Off at one end of their range, and beside it they start with a frequency. One that is
    /// typed stays this far from the end, so "20 Hz" is 20 Hz and not Off.
    /// </summary>
    private const float BesideOff = 1e-6f;

    public required ParamId Id { get; init; }

    public int Index => (int)Id;

    public required string HostName { get; init; }

    public required string Title { get; init; }

    public required string ShortTitle { get; init; }

    public required ParamGroup Group { get; init; }

    public ParamKind Kind { get; init; } = ParamKind.Continuous;

    public required ParamDisplay Display { get; init; }

    public float Min { get; init; }

    public float Max { get; init; } = 1f;

    public required float Default { get; init; }

    /// <summary>The choice names of a toggle or a list, in value order; empty for a continuous parameter.</summary>
    public IReadOnlyList<string> Items { get; init; } = [];

    /// <summary>The same in the seven letters VST2 has room for.</summary>
    public IReadOnlyList<string> HostItems { get => field ?? Items; init; }

    public float Range => Max - Min;

    /// <summary>VST3's step count: 0 for a continuous parameter, the number of choices minus one otherwise.</summary>
    public int StepCount => Kind == ParamKind.Continuous ? 0 : Items.Count - 1;

    /// <summary>The value held to the range; the default for one that is no number.</summary>
    public float Clamp(float value) => float.IsNaN(value) ? Default : Math.Clamp(value, Min, Max);

    public float ToNormalized(float value) => Math.Clamp((value - Min) / Range, 0f, 1f);

    /// <summary>The plain value of a host's 0..1, held to that range; the default for one that is no number.</summary>
    public float FromNormalized(float normalized) => float.IsNaN(normalized) ? Default : Min + Math.Clamp(normalized, 0f, 1f) * Range;

    public string Format(float value) => Display switch
    {
        ParamDisplay.Percent => FormattableString.Invariant($"{value * 100f:0.0} %"),
        ParamDisplay.Milliseconds => value < 100f ? FormattableString.Invariant($"{value:0.#} ms") : FormatInteger(value, " ms"),
        ParamDisplay.BassMultiplier => FormattableString.Invariant($"{DspHelper.BassMultiplier(value):0.00} X"),
        ParamDisplay.ModDepth => FormattableString.Invariant($"{DspHelper.ModDepthMs(value):0.00} ms"),
        ParamDisplay.ModRate => FormattableString.Invariant($"{DspHelper.ModRateHz(value):0.00} Hz"),
        ParamDisplay.HighCut => value >= 1f ? "Off" : FormatInteger(DspHelper.HighCutHz(value), " Hz"),
        ParamDisplay.LowCut => value <= 0f ? "Off" : FormatInteger(DspHelper.LowCutHz(value), " Hz"),
        _ => Items[ParameterTable.SwitchIndex(value, Items.Count)],
    };

    /// <summary>The readout as VST2 shows it: the number, or a word, and the unit apart, with room for seven letters in each.</summary>
    public (string Text, string Unit) FormatForHost(float value)
    {
        if (Kind != ParamKind.Continuous)
            return (HostItems[ParameterTable.SwitchIndex(value, Items.Count)], "");

        var parts = Format(value).Split(' ');

        return (parts[0], parts.Length > 1 ? parts[1] : "");
    }

    /// <summary>
    /// Reads typed text into a plain value, held to the range: a number alone or with a unit of the readout's
    /// kind ("45 %", "30 ms", "0.03 s", "1.5x", "4.5 kHz"), "Off" for a cut, a choice's name or number, "on" and
    /// "off". A comma is a decimal point, whatever language Windows speaks; in the Hz of a cut it may also set
    /// the thousands apart, and so may a space. False for anything else, a unit of another kind included.
    /// </summary>
    public bool TryParse(string text, out float value)
    {
        value = Default;
        var trimmed = text.Trim();
        if (Kind != ParamKind.Continuous)
            return TryParseChoice(trimmed, out value);

        if (Display is ParamDisplay.HighCut or ParamDisplay.LowCut && trimmed.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            value = Display == ParamDisplay.HighCut ? Max : Min;
            return true;
        }

        if (!TryReadNumber(trimmed, out var number))
            return false;

        var plain = (float)(Display switch
        {
            ParamDisplay.Percent => number / 100,
            ParamDisplay.Milliseconds => number,
            ParamDisplay.BassMultiplier => (Math.Log(number, 4) + 1) / 2,
            ParamDisplay.ModDepth => number / DspHelper.MaxModDepthMs,
            ParamDisplay.ModRate => number == 0 ? Min : (Math.Log10(number) + 1) / 2,
            ParamDisplay.HighCut => Math.Min(Math.Log(number / 1000, 20), Max - BesideOff),
            ParamDisplay.LowCut => number == 0 ? Min : Math.Max(Math.Log(number / 20, 50), Min + BesideOff),
            _ => double.NaN,
        });
        if (!float.IsFinite(plain))
            return false;

        value = Clamp(plain);

        return true;
    }

    private bool TryParseChoice(string text, out float value)
    {
        value = Default;
        for (var i = 0; i < Items.Count; i++)
        {
            if (!Items[i].Equals(text, StringComparison.OrdinalIgnoreCase) && !HostItems[i].Equals(text, StringComparison.OrdinalIgnoreCase))
                continue;

            value = i;
            return true;
        }

        if (Kind == ParamKind.Toggle && (text.Equals("true", StringComparison.OrdinalIgnoreCase) || text.Equals("false", StringComparison.OrdinalIgnoreCase)))
        {
            value = text.Equals("true", StringComparison.OrdinalIgnoreCase) ? 1f : 0f;
            return true;
        }

        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) || index < 0 || index >= Items.Count)
            return false;

        value = index;

        return true;
    }

    /// <summary>The number in a typed text, in the unit the readout is in.</summary>
    private bool TryReadNumber(string text, out double number)
    {
        number = 0;
        var end = text.LastIndexOfAny(['0', '1', '2', '3', '4', '5', '6', '7', '8', '9']) + 1;
        if (!TryReadUnit(text[end..].Trim(), out var factor))
            return false;

        var digits = text[..end];
        if (Display is ParamDisplay.HighCut or ParamDisplay.LowCut && factor == 1)
            digits = Regex.Replace(digits, @"^[1-9][0-9]{0,2}([, \u00a0\u202f])[0-9]{3}(\1[0-9]{3})*(?![^.,])", groups => groups.Value.Replace(groups.Groups[1].Value, ""));

        if (!double.TryParse(digits.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out number))
            return false;

        number *= factor;

        return true;
    }

    /// <summary>How many of the readout's units one of <paramref name="unit"/> is. No unit is the readout's own.</summary>
    private bool TryReadUnit(string unit, out double factor)
    {
        factor = (Display, unit.ToLowerInvariant()) switch
        {
            (_, "") => 1,
            (ParamDisplay.Percent, "%") => 1,
            (ParamDisplay.Milliseconds or ParamDisplay.ModDepth, "ms") => 1,
            (ParamDisplay.Milliseconds or ParamDisplay.ModDepth, "s" or "sec") => 1000,
            (ParamDisplay.BassMultiplier, "x" or "×") => 1,
            (ParamDisplay.ModRate or ParamDisplay.HighCut or ParamDisplay.LowCut, "hz") => 1,
            (ParamDisplay.ModRate or ParamDisplay.HighCut or ParamDisplay.LowCut, "khz" or "k") => 1000,
            _ => 0,
        };

        return factor != 0;
    }

    private static string FormatInteger(float value, string unit) => FormattableString.Invariant($"{(int)MathF.Round(value)}{unit}");
}
