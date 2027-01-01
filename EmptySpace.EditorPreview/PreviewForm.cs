using EmptySpace.Ui.Hosting;

namespace EmptySpace.EditorPreview;

/// <summary>
/// A window with room for the editor and a frame that cannot be resized. On show it hands its window handle to the editor
/// (<see cref="PluginEditorHost.Open"/>), which reparents the panel into it — the same call a DAW's
/// plugin wrapper makes. Closing the window closes the editor.
/// </summary>
internal sealed class PreviewForm : Form
{
    private readonly PluginEditorHost editor;

    public PreviewForm(PluginEditorHost editor)
    {
        this.editor = editor;

        Text = "EmptySpace";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = PluginEditorHost.PanelSize;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (!editor.Open(Handle))
            throw new InvalidOperationException("The panel did not open.");
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        editor.Close();
        base.OnFormClosed(e);
    }
}
