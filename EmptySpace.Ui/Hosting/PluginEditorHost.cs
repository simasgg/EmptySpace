using System.Runtime.InteropServices;

namespace EmptySpace.Ui.Hosting;

/// <summary>
/// Hosts the editor inside a window a plugin host provides, for either format: the control is created
/// on the host's UI thread, reparented onto the host's handle with <c>SetParent</c>, shown, and
/// disposed again on close — a host opens and closes the editor many times in a session. It replaces
/// VST.NET's <c>WinFormsControlWrapper</c>, so the VST2 plugin, the VST3 module and the EditorPreview
/// share one embedding path; each format adds only its own editor interface on top.
/// <paramref name="formatLabel"/> is the info block's second line ("EmptySpace VST3").
/// </summary>
internal abstract partial class PluginEditorHost(IEditorParameters parameters, string formatLabel)
{
    private ReverbEditorControl? control;

    /// <summary>The panel's size in pixels; it is fixed — the editor does not scale.</summary>
    public static Size PanelSize => new(ReverbEditorControl.EditorWidth, ReverbEditorControl.EditorHeight);

    /// <summary>The hosted control while the editor is open.</summary>
    internal ReverbEditorControl? Control => control;

    /// <summary>
    /// Opens the panel in a window, and tells whether it is there. A host may hand over a handle that is no window,
    /// and Windows does not let every window into one of another DPI mode: the panel would then stand on the desktop, or nowhere.
    /// </summary>
    public bool Open(nint parent)
    {
        Close();
        if (!IsWindow(parent))
            return false;

        var editor = new ReverbEditorControl { Location = Point.Empty };
        editor.Initialize(parameters, formatLabel);
        SetParent(editor.Handle, parent);
        if ((int)GetParent(editor.Handle) != (int)parent)   // a handle has 32 bits; what a host has in the upper half does not count
        {
            editor.Dispose();
            return false;
        }

        editor.Show();
        control = editor;

        return true;
    }

    public void Close()
    {
        if (control is null)
            return;

        control.Dispose();
        control = null;
    }

    [LibraryImport("user32.dll")]
    private static partial nint SetParent(nint child, nint parent);

    [LibraryImport("user32.dll")]
    private static partial nint GetParent(nint child);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(nint window);
}
