using System.Reflection;
using System.Runtime.InteropServices;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Ui;
using EmptySpace.Vst3.Editor;
using EmptySpace.Vst3.Parameters;
using NPlug;
using NPlug.IO;

namespace EmptySpace.Vst3;

/// <summary>
/// The VST3 edit controller. It publishes the parameter list (<see cref="EmptySpaceModel"/>), reads
/// the processor's state into the values the host displays, and creates the editor. There is no
/// shared session and no messaging with the processor: EmptySpace's whole state is its parameters,
/// so the panel reads this controller's values (the host keeps them current under automation) and
/// writes standard VST3 edits — begin, perform, end — which the host records as one touch per gesture
/// and forwards to the processor. All of it runs on the host's UI thread.
///
/// The host's handler, which takes the edits, is held until the host replaces it or is done with the
/// controller. NPlug keeps only its address: the panel would call into freed memory after a host that has let go of it.
/// </summary>
internal sealed class EmptySpaceController : AudioController<EmptySpaceModel>, IAudioController, IDisposable
{
    private static readonly PropertyInfo HandlerProperty = typeof(AudioController<EmptySpaceModel>).GetProperty(nameof(Handler))!;

    private nint heldHandler;
    private bool restoring;

    internal bool HasHandler => Handler is not null;

    /// <summary>For the views, of which the host asks for a new one each time.</summary>
    internal PanelMemory PanelMemory { get; } = new();

    internal EmptySpaceParameter Parameter(ParamId id) => Model.TableParameters[(int)id];

    void IAudioController.SetControllerHandler(IAudioControllerHandler? handler) => Hold(handler);

    protected override void Terminate() => Hold(null);

    /// <summary>With the host's last reference. Not every host terminates a controller before that.</summary>
    public void Dispose() => Hold(null);

    protected override IAudioPluginView? CreateView() => new EmptySpaceView(this);

    /// <summary>
    /// A host's change needs no echo; the panel's own change is sent as an edit when one is open. A
    /// restored state changes the displayed values silently, also those of a knob that is held — the host
    /// reads them back by itself after a load.
    /// </summary>
    protected override void OnParameterValueChanged(AudioParameter parameter, bool parameterValueChangedFromHost)
    {
        if (!parameterValueChangedFromHost && !restoring && IsEditingParameter(parameter) && Handler is { } handler)
            handler.PerformEdit(parameter.Id, parameter.NormalizedValue);
    }

    /// <summary>The processor's state: the values the host displays follow it (a parameter it lacks takes its default).</summary>
    protected override void RestoreComponentState(PortableBinaryReader reader)
    {
        restoring = true;
        try
        {
            PluginState.Load(reader.Stream, Model);
        }
        finally
        {
            restoring = false;
        }
    }

    /// <summary>Raw numbers of a unit, which the processor does not give out either.</summary>
    protected override void SetUnitData(AudioUnit unit, Stream input) => throw new NotImplementedException();

    private void Hold(IAudioControllerHandler? handler)
    {
        var native = NativeHandler(handler);
        if (native != 0)
            Marshal.AddRef(native);

        HandlerProperty.SetValue(this, handler);
        if (heldHandler != 0)
            Marshal.Release(heldHandler);

        heldHandler = native;
    }

    /// <summary>The host's object behind NPlug's, or 0 for one that has none.</summary>
    private static unsafe nint NativeHandler(IAudioControllerHandler? handler) => handler?.GetType().GetField("_handler", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(handler) is Pointer pointer ? (nint)Pointer.Unbox(pointer) : 0;
}
