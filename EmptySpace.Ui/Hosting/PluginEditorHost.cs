using System.Runtime.InteropServices;

namespace EmptySpace.Ui.Hosting;

/// <summary>
/// Hosts the editor inside a window a plugin host provides, for either format: the control is created
/// on the host's UI thread, reparented onto the host's handle with <c>SetParent</c>, shown, and
/// disposed again on close — a host opens and closes the editor many times in a session. It replaces
/// VST.NET's <c>WinFormsControlWrapper</c>, so the VST2 plugin, the VST3 module and the EditorPreview
/// share one embedding path; each format adds only its own editor interface on top.
/// <paramref name="formatLabel"/> is the info block's second line ("EmptySpace VST3"). Where the format
/// makes a new host for each opening, it hands in the <paramref name="memory"/> that outlives them.
/// </summary>
internal abstract partial class PluginEditorHost(IEditorParameters parameters, string formatLabel, PanelMemory? memory = null)
{
    private readonly PanelMemory memory = memory ?? new PanelMemory();

    private ReverbEditorControl? control;

    /// <summary>The panel's size in pixels; it is fixed — the editor does not scale.</summary>
    public static Size PanelSize => new(ReverbEditorControl.EditorWidth, ReverbEditorControl.EditorHeight);

    /// <summary>The hosted control while the editor is open.</summary>
    internal ReverbEditorControl? Control => control;

    /// <summary>
    /// Opens the panel in a window, and tells whether it is there: a host may hand over a handle that is no window.
    /// Whatever goes wrong is a no, too, because VST.NET would show an exception in a message box.
    ///
    /// Windows lets a window into another one only if both deal with the scale of a display in the same way, and a window
    /// takes that from the thread that makes it. A host need not call from a thread like its window: so this one is, for the
    /// time it takes, as the window is.
    /// </summary>
    public bool Open(nint parent)
    {
        Close();
        if (!IsWindow(parent))
            return false;

        ReverbEditorControl? editor = null;
        var before = SetThreadDpiAwarenessContext(GetWindowDpiAwarenessContext(parent));
        try
        {
            editor = new ReverbEditorControl { Location = Point.Empty };
            editor.Initialize(parameters, formatLabel, memory);
            SetParent(editor.Handle, parent);
            if ((int)GetParent(editor.Handle) == (int)parent)   // a handle has 32 bits; what a host has in the upper half does not count
            {
                editor.Show();
                control = editor;
            }
        }
        catch (Exception)
        {
            // The panel is not there, and that is the answer.
        }
        finally
        {
            if (control is null)
                editor?.Dispose();

            SetThreadDpiAwarenessContext(before);
        }

        return control is not null;
    }

    public void Close()
    {
        var open = control;
        control = null;
        open?.Dispose();
    }

    [LibraryImport("user32.dll")]
    private static partial nint SetParent(nint child, nint parent);

    [LibraryImport("user32.dll")]
    private static partial nint GetParent(nint child);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindowDpiAwarenessContext(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint SetThreadDpiAwarenessContext(nint context);
}
