using EmptySpace.Ui;
using EmptySpace.Ui.Hosting;

namespace EmptySpace.EditorPreview;

/// <summary>
/// The panel's test for a script: opens it for a moment in a window outside the desktop, has it paint, and looks at what
/// came of it. The panel keeps an error to itself (<see cref="ReverbEditorControl.Fault"/>), so it is asked for one.
/// </summary>
internal static class Smoke
{
    // The panel has about 300 shades of grey. One that painted next to nothing has a handful.
    private const int EnoughColours = 100;

    /// <summary>Runs on an STA thread that has no window yet. Returns what is wrong, or null.</summary>
    public static string? Run(IEditorParameters parameters, int milliseconds)
    {
        // Or .NET would show an error in a window of its own and wait for somebody to close it.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);

        string? problem = null;
        var editor = new PreviewEditor(parameters);
        using var window = new PreviewForm(editor) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false };
        using var timer = new System.Windows.Forms.Timer { Interval = milliseconds };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            problem = Look(editor);
            window.Close();
        };
        timer.Start();
        try
        {
            Application.Run(window);
        }
        catch (Exception exception)
        {
            problem = exception.Message;
        }

        return problem;
    }

    private static string? Look(PluginEditorHost editor)
    {
        if (editor.Control is not { } panel)
            return "The panel is not open.";

        using var picture = new Bitmap(panel.Width, panel.Height);
        panel.DrawToBitmap(picture, panel.ClientRectangle);
        if (panel.Fault is { } fault)
            return $"The panel had an error: {fault}";

        var colours = new HashSet<Color>();
        for (var y = 0; y < picture.Height; y++)
            for (var x = 0; x < picture.Width; x++)
                colours.Add(picture.GetPixel(x, y));

        return colours.Count < EnoughColours ? $"The panel is nearly empty: {colours.Count} colours." : null;
    }
}
