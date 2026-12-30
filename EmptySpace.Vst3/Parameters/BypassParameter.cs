using EmptySpace.Dsp.Parameters;
using NPlug;

namespace EmptySpace.Vst3.Parameters;

/// <summary>
/// The parameter behind the host's bypass button. It reads and shows text as the table's on/off switch, FREEZE, does,
/// and like there the upper half is on, 0.5 included. NPlug's own kind answers with the present state whatever value it
/// is asked about, takes any unknown text for off, and is not on at 0.5.
/// </summary>
internal sealed class BypassParameter() : AudioParameter("Bypass", id: PluginIdentity.BypassId, stepCount: 1, flags: AudioParameterFlags.CanAutomate | AudioParameterFlags.IsBypass)
{
    private static readonly ParamInfo Switch = ParameterTable.Get(ParamId.Freeze);

    public bool Value
    {
        get => ParameterTable.SwitchOn((float)NormalizedValue);
        set => NormalizedValue = value ? 1.0 : 0.0;
    }

    public override string ToString(double valueNormalized) => Switch.Format((float)valueNormalized);

    public override double FromString(string plainValueAsString) =>
        Switch.TryParse(plainValueAsString, out var value) ? value : throw new ArgumentException($"'{plainValueAsString}' is neither on nor off.", nameof(plainValueAsString));
}
