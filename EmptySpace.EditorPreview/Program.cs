namespace EmptySpace.EditorPreview;

/// <summary>
/// Runs the shared editor in a plain window for GUI iteration in the IDE — no DAW, no plugin. The
/// panel is bound to <see cref="PreviewParameters"/>, an in-memory store seeded with every
/// parameter's default, and embedded through the same <c>PluginEditorHost</c> path both plugins use.
/// Set breakpoints in <c>EmptySpace.Ui</c> and Run/Debug this project. <c>--smoke</c> is for scripts:
/// nobody looks, and the exit code says whether the panel works (<see cref="Smoke"/>).
/// </summary>
internal static class Program
{
    private const int SmokeMs = 2500;
    private const int PatienceMs = 30_000;

    [STAThread]
    private static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.SystemAware);

        switch (args)
        {
            case []:
                using (var window = new PreviewForm(new PreviewEditor(new PreviewParameters())))
                    Application.Run(window);

                return 0;
            case ["--smoke"]:
                using (new System.Threading.Timer(_ => Environment.Exit(Fail("The panel hangs.", 1)), null, PatienceMs, Timeout.Infinite))
                    return Smoke.Run(new PreviewParameters(), SmokeMs) is { } problem ? Fail(problem, 1) : 0;
            default:
                return Fail($"Not understood: {string.Join(" ", args)}. There is one option, --smoke, which opens the panel for a moment and returns 0 if it works.", 2);
        }
    }

    private static int Fail(string message, int exitCode)
    {
        Console.Error.WriteLine(message);

        return exitCode;
    }
}
