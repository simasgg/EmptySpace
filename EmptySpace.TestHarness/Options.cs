using System.Globalization;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.TestHarness;

/// <summary>A command line that cannot be meant. The message is the one line the user gets.</summary>
internal sealed class UsageException(string message) : Exception(message);

/// <summary>
/// What a command line asks for. Every parameter has a flag, called as its <see cref="ParamId"/>, with the plain values of
/// <see cref="ParameterTable"/>. What is not understood is an error and never a file name: a misspelled flag would otherwise
/// be a render with the wrong settings.
/// </summary>
internal sealed class Options
{
    private const double MostTailSeconds = 600;

    private Options()
    {
    }

    public bool Help { get; private set; }

    /// <summary>The sound to render, or null for the built-in test signal.</summary>
    public string? Input { get; private set; }

    public string? Output { get; private set; }

    public ReverbPreset? Preset { get; private set; }

    /// <summary>How many seconds to go on after the input, or null for as long as the reverb is heard.</summary>
    public double? Tail { get; private set; }

    /// <summary>The plain values by <see cref="ParamId"/>: the defaults or the preset's, and what a flag says instead.</summary>
    public float[] Values { get; } = ParameterTable.CreateDefaults();

    public static Options Parse(IReadOnlyList<string> args)
    {
        var options = new Options();
        var values = new Dictionary<ParamId, float>();
        var paths = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            var flag = args[i];
            if (!flag.StartsWith('-'))
            {
                paths.Add(flag);
                continue;
            }

            switch (flag.ToLowerInvariant())
            {
                case "--help" or "-h" or "-?":
                    options.Help = true;
                    return options;
                case "--plate":
                    values[ParamId.Mode] = (float)ReverbMode.Plate;
                    break;
                case "--freeverb":
                    values[ParamId.Mode] = (float)ReverbMode.Freeverb;
                    break;
                case "--preset":
                    var name = ValueOf(args, ref i);
                    options.Preset = ReverbPresets.Find(name) ?? throw new UsageException($"There is no preset '{name}'. There are {PresetNames}.");
                    break;
                case "--tail":
                    options.Tail = ReadNumber(flag, ValueOf(args, ref i), 0, MostTailSeconds);
                    break;
                case "--out":
                    options.Output = ValueOf(args, ref i);
                    break;
                default:
                    var info = flag.StartsWith("--") ? ParameterTable.Find(flag[2..]) : null;
                    if (info is null)
                        throw new UsageException($"There is no option '{flag}'. --help lists them all.");

                    values[info.Id] = ReadParameter(info, flag, ValueOf(args, ref i));
                    break;
            }
        }

        options.TakePaths(paths);
        foreach (var info in ParameterTable.All)
            options.Values[info.Index] = values.TryGetValue(info.Id, out var value) ? value : options.Preset?.ValueOf(info.Id) ?? info.Default;

        return options;
    }

    /// <summary>The values as flags, in a form that can be typed in again under every Windows language.</summary>
    public string Settings() => string.Join(" ", ParameterTable.All.Select(info => $"{FlagOf(info)} {Describe(info, Values[info.Index])}"));

    public static string Usage()
    {
        var parameters = ParameterTable.All.Select(info =>
        {
            var range = info.Kind == ParamKind.Continuous ? FormattableString.Invariant($"{info.Min} to {info.Max}{(info.Display == ParamDisplay.Milliseconds ? " ms" : "")}") : string.Join(" or ", info.Items);

            return $"  {$"{FlagOf(info)} <{range}>",-34} {info.Title}, {Describe(info, info.Default)} if not given";
        });

        return $"""
            EmptySpace.TestHarness [<input.wav> [<output.wav>]] [options]

            Plays a WAV file through the reverb, on the audio path both plugins run, and writes what comes out as
            32-bit float. Without an input it takes a test signal of its own and writes that as well, to
            emptyspace_dry.wav beside the output.

              --out <file>                       where the result goes, {Harness.DefaultOutput} if not given
              --preset <name>                    starts from {PresetNames}
              --plate, --freeverb                the engine, short for --mode
              --tail <seconds>                   how long to go on after the input. If not given, until the reverb
                                                 is 90 dB down, but no longer than {OfflineRender.LongestTail} s
              --help                             this text

            The parameters. A flag wins over the preset:

            {string.Join(Environment.NewLine, parameters)}

            Exit code: 0 when all is well, {Harness.Doubtful} when the input or the output holds samples that are no numbers,
            {Harness.BadCommandLine} for a command line that cannot be meant, {Harness.FileTrouble} for a file that cannot be read or written.

            """;
    }

    private static string PresetNames => string.Join(", ", ReverbPresets.All.Select(preset => preset.Name.Contains(' ') ? $"\"{preset.Name}\"" : preset.Name));

    private static string FlagOf(ParamInfo info) => $"--{info.Id.ToString().ToLowerInvariant()}";

    private static string Describe(ParamInfo info, float value) => info.Kind == ParamKind.Continuous ? value.ToString(CultureInfo.InvariantCulture) : info.Format(value);

    private void TakePaths(List<string> paths)
    {
        if (paths.Count > 2)
            throw new UsageException($"One input and one output are enough: what is '{paths[2]}'?");

        if (paths.Count == 2 && Output != null)
            throw new UsageException($"There are two outputs, '{paths[1]}' and '{Output}'.");

        Input = paths.ElementAtOrDefault(0);
        Output = paths.ElementAtOrDefault(1) ?? Output;
        if (Input == "" || Output == "")
            throw new UsageException("A file name is empty.");
    }

    private static string ValueOf(IReadOnlyList<string> args, ref int i)
    {
        if (i + 1 >= args.Count || args[i + 1].StartsWith("--"))
            throw new UsageException($"{args[i]} needs a value behind it.");

        return args[++i];
    }

    private static float ReadParameter(ParamInfo info, string flag, string text)
    {
        if (info.Kind == ParamKind.Continuous)
            return (float)ReadNumber(flag, text, info.Min, info.Max);

        return info.TryParse(text, out var choice) ? choice : throw new UsageException($"{flag} is {string.Join(" or ", info.Items)}, not '{text}'.");
    }

    /// <summary>
    /// A decimal comma is refused: .NET would take it for one that sets thousands apart, and 0,5 for 5. The panel's own
    /// notation (<see cref="ParamInfo.TryParse"/>) is not understood here, because there 0.5 is half a percent.
    /// </summary>
    private static double ReadNumber(string flag, string text, double min, double max)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            throw new UsageException($"{flag}: '{text}' is no number. One is written like 0.5.");

        // False for NaN, too.
        return number >= min && number <= max ? number : throw new UsageException(FormattableString.Invariant($"{flag} goes from {min} to {max}, not to {text}."));
    }
}
