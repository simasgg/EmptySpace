namespace EmptySpace.Ui;

/// <summary>
/// What the panel remembers while it is closed. It belongs to whatever lives as long as the plugin: a
/// VST3 host asks for a new view every time it opens the editor.
/// </summary>
internal sealed class PanelMemory
{
    /// <summary>The preset picked or recognized last, where the arrows go on from once a knob has made it Custom.</summary>
    public int LastPreset { get; set; }
}
