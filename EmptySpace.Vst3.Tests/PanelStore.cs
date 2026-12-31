using EmptySpace.Dsp.Parameters;
using EmptySpace.Tests;
using EmptySpace.Ui;
using EmptySpace.Ui.Hosting;

namespace EmptySpace.Vst3.Tests;

/// <summary>
/// The panel's parameters without a plugin behind them: the values, and a log of the edits as a host would hear them. The numbers
/// in the log are the <see cref="ParamId"/>s.
/// </summary>
internal sealed class PanelStore : IEditorParameters
{
    private readonly float[] values = ParameterTable.CreateDefaults();

    public EditLog Log { get; } = new();

    /// <summary>How often the panel has asked for a value.</summary>
    public int Reads { get; private set; }

    /// <summary>What answers instead of the value, to make a read fail.</summary>
    public Action? OnRead { get; set; }

    /// <summary>A value from 0 to 1, as a host reads and writes it past the panel.</summary>
    public float this[ParamId id]
    {
        get => ParameterTable.Get(id).ToNormalized(values[(int)id]);
        set => values[(int)id] = ParameterTable.Get(id).FromNormalized(value);
    }

    public float[] Values => [.. values];

    /// <summary>Sets a value in the parameter's own unit, as a typed text does.</summary>
    public void Put(ParamId id, float value) => values[(int)id] = value;

    public float Get(ParamId id)
    {
        Reads++;
        OnRead?.Invoke();

        return values[(int)id];
    }

    public void BeginEdit(ParamId id) => Log.Begin((int)id);

    public void Set(ParamId id, float value)
    {
        if (values[(int)id] == value)
            return;

        values[(int)id] = value;
        Log.Perform((int)id, this[id]);
    }

    public void EndEdit(ParamId id) => Log.End((int)id);

    public void BeginGroup() => Log.StartGroup();

    public void EndGroup() => Log.FinishGroup();
}

/// <summary>The panel over a <see cref="PanelStore"/>, opened as both plugins open it.</summary>
internal sealed class StorePanel(PanelStore store) : PluginEditorHost(store, "Tests"), IPanelHost
{
    EditLog IPanelHost.Log => store.Log;

    float IPanelHost.this[ParamId id]
    {
        get => store[id];
        set => store[id] = value;
    }

    /// <summary>
    /// Opens the panel, runs a test on it and closes it. Whatever the test did, nothing has failed in the panel, and the
    /// host then has an end for every begin.
    /// </summary>
    public static void Run(Action<PanelStore, HostWindow, Hand> test) => HostWindow.Run(window =>
    {
        var store = new PanelStore();
        var host = new StorePanel(store);
        Assert.True(host.Open(window.Handle));
        var panel = window.Panel;

        test(store, window, new Hand(window));
        host.Close();

        Assert.Null(panel.Fault);
        Assert.Empty(store.Log.Faults);
        Assert.True(store.Log.IsClosed);
    });
}
