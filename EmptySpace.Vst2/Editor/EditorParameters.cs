using EmptySpace.Dsp.Parameters;
using EmptySpace.Ui;
using EmptySpace.Vst2.Parameters;
using Jacobi.Vst.Core;

namespace EmptySpace.Vst2.Editor;

/// <summary>
/// The shared panel's view of the VST2 parameters. A value reads from the manager's
/// <c>CurrentValue</c>; an edit writes <c>ActiveParameter.Value</c> and tells the host the new value from
/// 0 to 1, as VST2 has it (so automation records). An edit is bracketed by VST2's audioMasterBeginEdit
/// and EndEdit, so a host records a knob gesture as one touch. Every begin gets its end, whatever the
/// host answered to it: many answer 0 and wait for the end all the same. Before the plugin is opened
/// there is no host, and nothing is sent.
/// </summary>
internal sealed class EditorParameters(ReverbParameters parameters, EmptySpacePlugin plugin) : IEditorParameters
{
    private readonly bool[] open = new bool[ParameterTable.Count];

    private IVstHostCommands20? Host => plugin.Host?.GetInstance<IVstHostCommands20>();

    public float Get(ParamId id) => ParameterTable.Get(id).Clamp(parameters[id].CurrentValue);

    public void BeginEdit(ParamId id)
    {
        if (open[(int)id])
            return;

        open[(int)id] = true;
        Host?.BeginEdit((int)id);
    }

    public void Set(ParamId id, float value)
    {
        if (parameters[id].ActiveParameter is not { } parameter || parameter.Value == value)
            return;

        parameter.Value = value;
        Host?.SetParameterAutomated((int)id, parameter.NormalizedValue);
    }

    public void EndEdit(ParamId id)
    {
        if (!open[(int)id])
            return;

        open[(int)id] = false;
        Host?.EndEdit((int)id);
    }
}
