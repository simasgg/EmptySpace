using System.Globalization;
using EmptySpace.Dsp.Parameters;

namespace EmptySpace.TestHarness;

/// <summary>
/// The offline reverb: a WAV file in, a WAV file out, for judging the sound without a DAW. What a user gets wrong is one line
/// on the error stream and an exit code, and no file. <c>--help</c> says the rest.
/// </summary>
internal static class Harness
{
    public const int Doubtful = 1;
    public const int BadCommandLine = 2;
    public const int FileTrouble = 3;

    public const string DefaultOutput = "emptyspace_out.wav";
    public const string DryOutput = "emptyspace_dry.wav";

    private const double WindowSeconds = 0.25;

    /// <param name="folder">Where a relative path starts.</param>
    public static int Run(string[] args, string folder, TextWriter output, TextWriter error)
    {
        try
        {
            var options = Options.Parse(args);
            if (!options.Help)
                return Render(options, folder, output, error);

            output.Write(Options.Usage());

            return 0;
        }
        catch (UsageException exception)
        {
            error.WriteLine(exception.Message);

            return BadCommandLine;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            error.WriteLine(exception.Message.ReplaceLineEndings(" "));

            return FileTrouble;
        }
    }

    private static int Render(Options options, string folder, TextWriter output, TextWriter error)
    {
        var inputPath = options.Input is { } given ? Path.GetFullPath(given, folder) : null;
        var outputPath = Path.GetFullPath(options.Output ?? DefaultOutput, folder);
        if (string.Equals(inputPath, outputPath, StringComparison.OrdinalIgnoreCase))
            throw new UsageException($"The output would take the place of the input: {outputPath}");

        var input = inputPath is null ? SignalGen.TestSignal() : WavFile.Read(inputPath);

        // Whether they can be written is found out here and not after the render.
        using var result = new PendingFile(outputPath);
        using var dry = inputPath is null ? new PendingFile(Path.Combine(Path.GetDirectoryName(outputPath)!, DryOutput)) : null;

        output.WriteLine($"Input : {inputPath ?? "the built-in test signal"}  ({input.Length} frames @ {input.SampleRate} Hz{input.Description})");
        if (options.Preset is { } preset)
            output.WriteLine($"Preset: {preset.Name}");

        output.WriteLine($"Reverb: {options.Settings()}");

        var render = OfflineRender.Run(input, options.Values, options.Tail);
        var (tail, unfinished) = (FormattableString.Invariant($"{render.TailSeconds:0.0} s"), FormattableString.Invariant($"{render.EndLevel:0.0} dB"));
        output.WriteLine(render.IsCut ? $"Tail  : {tail}, cut at {unfinished}; --tail sets another length" : $"Tail  : {tail}");
        if (ParameterTable.SwitchOn(options.Values[(int)ParamId.Freeze]) && !render.IsFrozen)
            output.WriteLine("Freeze: never held anything. As in the plugins, it takes in two seconds of sound first, and the input has less.");

        var finite = Report(render.Sound, output);

        if (dry != null)
        {
            dry.Write(input);
            output.WriteLine($"Dry   : {dry.Path}");
        }

        result.Write(render.Sound);
        output.WriteLine($"Output: {result.Path}");

        var strange = input.CountStrangeSamples();
        if (strange > 0)
            error.WriteLine(strange == 1 ? "1 sample of the input is no number. The reverb takes it for silence." : $"{strange} samples of the input are no numbers. The reverb takes them for silence.");

        if (!finite)
            error.WriteLine("The output holds samples that are no numbers.");

        return finite && strange == 0 ? 0 : Doubtful;
    }

    /// <summary>Prints the levels, and tells whether every sample is a number.</summary>
    private static bool Report(WavFile sound, TextWriter output)
    {
        var peak = 0f;
        var sum = 0.0;
        for (var i = 0; i < sound.Length; i++)
        {
            peak = Math.Max(peak, Math.Max(MathF.Abs(sound.Left[i]), MathF.Abs(sound.Right[i])));
            sum += Power(sound, i);
        }

        var finite = sound.CountStrangeSamples() == 0;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Stats : peak={peak:F4}  rms={Math.Sqrt(sum / (2.0 * sound.Length)):F5}  finite={finite}"));

        var window = (int)(sound.SampleRate * WindowSeconds);
        var levels = new List<string>();
        for (var start = 0; start < sound.Length; start += window)
        {
            var end = Math.Min(start + window, sound.Length);
            var power = 0.0;
            for (var i = start; i < end; i++)
                power += Power(sound, i);

            levels.Add(Math.Sqrt(power / (2.0 * (end - start))).ToString("F4", CultureInfo.InvariantCulture));
        }

        output.WriteLine($"Decay : {string.Join(" ", levels)} (250 ms RMS windows)");

        return finite;
    }

    private static double Power(WavFile sound, int frame) => (double)sound.Left[frame] * sound.Left[frame] + (double)sound.Right[frame] * sound.Right[frame];
}
