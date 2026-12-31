using EmptySpace.Dsp.Parameters;

namespace EmptySpace.Ui;

/// <summary>
/// The editor's only view of the plugin: plain parameter values by <see cref="ParamId"/>, in
/// <see cref="ParameterTable"/> units. Each format implements it over its own parameter model — the
/// VST2 plugin over VST.NET's parameter managers, the VST3 module over its controller's parameters —
/// so the panel knows neither. A gesture is one edit (<see cref="BeginEdit"/> … <see cref="EndEdit"/>),
/// which a host records as one touch; a <see cref="Set"/> outside an edit is a one-off change the
/// implementation reports on its own. UI thread only.
///
/// The panel keeps to an order: an edit is ended after its begin has come back, never twice, and none
/// is begun inside another of the same parameter — also where the host runs its message loop inside one
/// of these calls, and the next gesture, or the end of the editor, arrives in there.
/// </summary>
internal interface IEditorParameters
{
    float Get(ParamId id);

    void BeginEdit(ParamId id);

    void Set(ParamId id, float value);

    void EndEdit(ParamId id);

    /// <summary>The edits from here to <see cref="EndGroup"/> are one step: a preset picked on the panel. VST2 has no word for it.</summary>
    void BeginGroup() { }

    void EndGroup() { }
}
