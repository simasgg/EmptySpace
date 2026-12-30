using EmptySpace.Dsp.Parameters;
using Jacobi.Vst.Plugin.Framework;

namespace EmptySpace.Vst2.Parameters;

/// <summary>
/// Declares the reverb's VST parameters from <see cref="ParameterTable"/>, in its order and under its frozen host names, so
/// the host-facing list is that of 1.1. The host sees a value from 0 to 1; here it is in the parameter's
/// own range (0..1, or milliseconds for pre-delay) — the table's plain value.
/// </summary>
internal sealed class ReverbParameters
{
    private const string CategoryName = "Reverb";

    private readonly VstParameterManager[] managers;

    public ReverbParameters(PluginParameters parameters)
    {
        var category = parameters.GetParameterCategory(CategoryName);
        managers = new VstParameterManager[ParameterTable.Count];
        foreach (var row in ParameterTable.All)
        {
            var info = new VstParameterInfo
            {
                Category = category,
                CanBeAutomated = true,
                Name = row.HostName,
                DefaultValue = row.Default,
                NormalizationInfo = new VstParameterNormalizationInfo { ScaleFactor = row.Range, NullOffset = -row.Min },
            };
            managers[row.Index] = info.ToManager();
            parameters.ParameterInfos.Add(info);
        }
    }

    public int Count => managers.Length;

    /// <summary>The parameter the host's and the panel's writes go to. There is none before the program is there.</summary>
    public VstParameter? this[ParamId id] => managers[(int)id].ActiveParameter;

    /// <summary>
    /// The present plain value. It is not the manager's <c>CurrentValue</c>, which follows by an event: when the host and the
    /// panel write at the same moment, from two threads, an older value can stay in there.
    /// </summary>
    public float Value(ParamId id) => this[id]?.Value ?? ParameterTable.Get(id).Default;
}
