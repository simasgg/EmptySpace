using System.Globalization;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;
using EmptySpace.TestHarness;

namespace EmptySpace.Tests;

/// <summary>
/// The offline harness as a user runs it, in a folder of its own: what it writes and prints, and what it does with a command
/// line, a file or a value that is wrong.
/// </summary>
public sealed class HarnessTests : IDisposable
{
    private const int Rate = 8000;

    private readonly string folder = Directory.CreateTempSubdirectory("emptyspace harness ").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private sealed record Outcome(int ExitCode, string Output, string Error);

    private Outcome Run(params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exitCode = Harness.Run(args, folder, output, error);

        return new Outcome(exitCode, output.ToString(), error.ToString());
    }

    private string[] Files() => [.. Directory.GetFileSystemEntries(folder).Select(path => Path.GetFileName(path)).Order()];

    private WavFile Read(string name) => WavFile.Read(Path.Combine(folder, name));

    /// <summary>Writes an input file: noise of this length, or what is given.</summary>
    private void Put(string name, float[]? left = null, float[]? right = null, int rate = Rate)
    {
        var random = new Random(1);
        left ??= [.. Enumerable.Range(0, rate / 4).Select(_ => random.NextSingle() - 0.5f)];
        using var file = File.Create(Path.Combine(folder, name));
        new WavFile { SampleRate = rate, Left = left, Right = right ?? [.. left.Reverse()] }.Write(file);
    }

    private static string FlagOf(ParamId id) => $"--{id.ToString().ToLowerInvariant()}";

    private static void AssertRefused(Outcome outcome, int exitCode, string reason)
    {
        Assert.Equal(exitCode, outcome.ExitCode);
        Assert.Contains(reason, outcome.Error);
        Assert.Single(outcome.Error.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
        Assert.Empty(outcome.Output);
    }

    [Fact]
    public void Without_Arguments_It_Renders_Its_Own_Signal()
    {
        var outcome = Run();

        Assert.Equal((0, ""), (outcome.ExitCode, outcome.Error));
        Assert.Equal(["emptyspace_dry.wav", "emptyspace_out.wav"], Files());
        var dry = Read("emptyspace_dry.wav");
        Assert.Equal(2 * dry.SampleRate, dry.Length);
        Assert.NotEqual(dry.Left, dry.Right);
        Assert.True(Read("emptyspace_out.wav").Length > dry.Length);
    }

    [Fact]
    public void Help_Names_Every_Parameter_And_Preset_And_Writes_Nothing()
    {
        foreach (var flag in new[] { "--help", "-h", "-?", "--HELP" })
        {
            var outcome = Run("in.wav", flag, "--nonsense");
            Assert.Equal((0, ""), (outcome.ExitCode, outcome.Error));
            Assert.All(ParameterTable.All, info => Assert.Contains($"  {FlagOf(info.Id)} <", outcome.Output));
            Assert.All(ReverbPresets.All, preset => Assert.Contains(preset.Name, outcome.Output));
        }

        Assert.Empty(Files());
    }

    /// <summary>Each of these used to be a file name, or a render with other settings than were typed, and exit code 0.</summary>
    [Theory]
    [InlineData("no option '--freze'", "in.wav", "--freze", "1", "out.wav")]
    [InlineData("no option '--version'", "--version")]
    [InlineData("no option '--mix=0.5'", "in.wav", "--mix=0.5")]
    [InlineData("no option '-mix'", "in.wav", "-mix", "0.5")]
    [InlineData("no option '--'", "in.wav", "--")]
    [InlineData("--mix needs a value", "in.wav", "out.wav", "--mix")]
    [InlineData("--mix needs a value", "in.wav", "--mix", "--size", "0.5")]
    [InlineData("--preset needs a value", "in.wav", "--preset")]
    [InlineData("--out needs a value", "in.wav", "--out", "--freeverb")]
    [InlineData("no preset 'Cathedrale'. There are Default, Cathedral, Hall, \"Long chamber\"", "in.wav", "--preset", "Cathedrale")]
    [InlineData("--mix: '0,5' is no number", "in.wav", "--mix", "0,5")]
    [InlineData("--predelay: '12,5' is no number", "in.wav", "--predelay", "12,5")]
    [InlineData("--predelay: '30ms' is no number", "in.wav", "--predelay", "30ms")]
    [InlineData("--mix: '50%' is no number", "in.wav", "--mix", "50%")]
    [InlineData("--mix: '' is no number", "in.wav", "--mix", "")]
    [InlineData("--mix goes from 0 to 1, not to 50", "in.wav", "--mix", "50")]
    [InlineData("--mix goes from 0 to 1, not to -0.5", "in.wav", "--mix", "-0.5")]
    [InlineData("--mix goes from 0 to 1, not to 1e400", "in.wav", "--mix", "1e400")]
    [InlineData("--highcut goes from 0 to 1, not to NaN", "in.wav", "--highcut", "NaN")]
    [InlineData("--predelay goes from 0 to 200, not to 250", "in.wav", "--predelay", "250")]
    [InlineData("--tail goes from 0 to 600, not to -1", "in.wav", "--tail", "-1")]
    [InlineData("--modshape is Sine or Drift, not 'wobble'", "in.wav", "--modshape", "wobble")]
    [InlineData("--freeze is Off or On, not '0.5'", "in.wav", "--freeze", "0.5")]
    [InlineData("what is 'three.wav'?", "in.wav", "two.wav", "three.wav")]
    [InlineData("two outputs, 'two.wav' and 'three.wav'", "in.wav", "two.wav", "--out", "three.wav")]
    [InlineData("file name is empty", "")]
    [InlineData("file name is empty", "in.wav", "")]
    [InlineData("take the place of the input", "in.wav", "in.wav")]
    [InlineData("take the place of the input", "in.wav", "--out", "./IN.WAV")]
    public void A_Command_Line_That_Cannot_Be_Meant_Is_Refused(string reason, params string[] args)
    {
        Put("in.wav");

        AssertRefused(Run(args), Harness.BadCommandLine, reason);
        Assert.Equal(["in.wav"], Files());
    }

    /// <summary>A misspelled input used to become the output, with the test signal in it.</summary>
    [Fact]
    public void Files_That_Cannot_Be_Used_Are_Refused_Before_The_Render()
    {
        Put("in.wav");
        Put("locked.wav");
        Put("readonly.wav");
        File.WriteAllText(Path.Combine(folder, "text.wav"), "no sound at all");
        Directory.CreateDirectory(Path.Combine(folder, "folder.wav"));
        Directory.CreateDirectory(Path.Combine(folder, Harness.DryOutput));
        File.SetAttributes(Path.Combine(folder, "readonly.wav"), FileAttributes.ReadOnly);
        var before = Files();
        try
        {
            using var locked = File.Open(Path.Combine(folder, "locked.wav"), FileMode.Open, FileAccess.Read, FileShare.None);

            AssertRefused(Run("inn.wav"), Harness.FileTrouble, "inn.wav");
            AssertRefused(Run("text.wav"), Harness.FileTrouble, "text.wav: This is no WAV file.");
            AssertRefused(Run("locked.wav"), Harness.FileTrouble, "locked.wav");
            AssertRefused(Run("folder.wav"), Harness.FileTrouble, "folder.wav");
            AssertRefused(Run("in.wav", "locked.wav"), Harness.FileTrouble, "locked.wav");
            AssertRefused(Run("in.wav", "readonly.wav"), Harness.FileTrouble, "readonly.wav");
            AssertRefused(Run("in.wav", "folder.wav"), Harness.FileTrouble, "This is a folder");
            AssertRefused(Run("in.wav", Path.Combine("missing", "out.wav")), Harness.FileTrouble, "missing");

            // The first of its two outputs is begun by then.
            AssertRefused(Run("--out", "out.wav"), Harness.FileTrouble, "This is a folder");
        }
        finally
        {
            File.SetAttributes(Path.Combine(folder, "readonly.wav"), FileAttributes.Normal);
        }

        Assert.Equal(before, Files());
    }

    /// <summary>One flag for each, that changes this one value and nothing else, and wins over the preset wherever it stands.</summary>
    [Fact]
    public void Every_Parameter_Has_A_Flag()
    {
        foreach (var info in ParameterTable.All)
        {
            var value = info.Kind == ParamKind.Continuous ? info.Min + info.Range * 0.375f : 1f - info.Default;
            var text = info.Kind == ParamKind.Continuous ? value.ToString(CultureInfo.InvariantCulture) : info.Items[(int)value];
            var plain = ParameterTable.CreateDefaults();
            plain[info.Index] = value;
            Assert.Equal(plain, Options.Parse([FlagOf(info.Id), text]).Values);

            var hall = ParameterTable.All.Select(row => row.Id == info.Id ? value : ReverbPresets.Find("Hall")!.ValueOf(row.Id));
            Assert.Equal(hall, Options.Parse([FlagOf(info.Id).ToUpperInvariant(), text, "--preset", "hall"]).Values);
        }

        Assert.Equal(1f, Options.Parse(["--freeverb"]).Values[(int)ParamId.Mode]);
        Assert.Equal(0f, Options.Parse(["--mode", "1", "--plate"]).Values[(int)ParamId.Mode]);
        Assert.Equal(ParameterTable.CreateDefaults(), Options.Parse([]).Values);
    }

    /// <summary>What the plugins play, to the last bit: the settings are there from the first sample, and block sizes do not matter.</summary>
    [Fact]
    public void It_Renders_What_The_Plugins_Play()
    {
        Put("in.wav");
        var input = Read("in.wav");
        foreach (var preset in ReverbPresets.All)
        {
            foreach (var engine in new[] { "--plate", "--freeverb" })
            {
                Assert.Equal(0, Run("in.wav", "out.wav", "--preset", preset.Name, engine).ExitCode);
                var sound = Read("out.wav");

                var core = new ReverbCore();
                core.Prepare(Rate);
                foreach (var info in ParameterTable.All)
                    core.Set(info.Id, preset.ValueOf(info.Id));

                core.Set(ParamId.Mode, engine == "--plate" ? 0f : 1f);
                float[] left = [.. input.Left, .. new float[sound.Length - input.Length]], right = [.. input.Right, .. new float[sound.Length - input.Length]];
                for (var start = 0; start < left.Length; start += 77)
                {
                    var count = Math.Min(77, left.Length - start);
                    core.Process(left.AsSpan(start, count), right.AsSpan(start, count), left.AsSpan(start, count), right.AsSpan(start, count));
                }

                Assert.Equal(left, sound.Left);
                Assert.Equal(right, sound.Right);
            }
        }
    }

    /// <summary>A hit on the first sample used to come out dry and with another pre-delay.</summary>
    [Theory]
    [InlineData("--plate")]
    [InlineData("--freeverb")]
    public void The_First_Sample_Sounds_Like_A_Later_One(string engine)
    {
        var hit = new float[Rate];
        hit[0] = 1f;
        hit[Rate / 2] = 1f;
        Put("in.wav", hit, hit);
        Run("in.wav", "out.wav", engine, "--mix", "1", "--predelay", "20", "--tail", "0");

        var sound = Read("out.wav");
        var first = Array.FindIndex(sound.Left, sample => MathF.Abs(sample) > 1e-4f);
        Assert.InRange(first, 0.02 * Rate, 0.06 * Rate);
        Assert.True(MathF.Abs(sound.Left[Rate / 2]) < 0.1f, "There is dry signal in a wet-only render.");
    }

    /// <summary>At MIX 0, a 16-bit file comes out exactly as it went in: every one of its values.</summary>
    [Fact]
    public void What_The_Reverb_Leaves_Alone_Comes_Out_Unchanged()
    {
        var values = Enumerable.Range(short.MinValue, 65536).Select(value => (short)value).ToArray();
        File.WriteAllBytes(Path.Combine(folder, "in.wav"), WavBytes.Riff(WavBytes.Fmt(1, 16), WavBytes.Chunk("data", WavBytes.Pcm16(values))));
        Run("in.wav", "out.wav", "--mix", "0", "--tail", "0");

        var sound = Read("out.wav");
        Assert.Equal(values.Where((_, i) => i % 2 == 0), sound.Left.Select(sample => (short)(sample * 32768f)));
        Assert.Equal(values.Where((_, i) => i % 2 == 1), sound.Right.Select(sample => (short)(sample * 32768f)));
    }

    /// <summary>16-bit output clipped a chord at -6 dBFS that neither plugin clips.</summary>
    [Fact]
    public void Loud_Sound_Is_Not_Clipped()
    {
        Put("in.wav", [.. Enumerable.Range(0, Rate).Select(i => 0.9f * MathF.Sin(i * 0.35f))], [.. Enumerable.Range(0, Rate).Select(i => 0.9f * MathF.Sin(i * 0.35f))]);
        Run("in.wav", "out.wav", "--mix", "0.5");

        Assert.True(Read("out.wav").Left.Max() > 1.1f);
    }

    public static TheoryData<string[]> Settings() => new(ReverbPresets.All.Select(preset => new[] { "--preset", preset.Name })
        .Append(["--size", "1"]).Append(["--freeverb", "--size", "1"]).Append(["--mix", "0"]).Append(["--mix", "1", "--predelay", "200"]));

    [Theory]
    [MemberData(nameof(Settings))]
    public void It_Goes_On_Until_The_Reverb_Has_Died_Away(string[] settings)
    {
        Put("in.wav");
        var outcome = Run(["in.wav", "out.wav", .. settings]);

        var sound = Read("out.wav");
        var peak = Math.Max(sound.Left.Max(MathF.Abs), sound.Right.Max(MathF.Abs));
        var end = Math.Max(sound.Left[^(Rate / 4)..].Max(MathF.Abs), sound.Right[^(Rate / 4)..].Max(MathF.Abs));
        Assert.True(end <= peak * 3.17e-5f, $"It ends at {20 * Math.Log10(end / peak):0.0} dB.");
        Assert.DoesNotContain("cut at", outcome.Output);
        Assert.InRange(sound.Length, Rate / 2, 60 * Rate);
    }

    [Fact]
    public void A_Tail_That_Is_Cut_Is_Announced()
    {
        Put("in.wav");
        Put("long.wav", [.. Enumerable.Range(0, 3 * Rate).Select(i => MathF.Sin(i * i * 0.001f))]);
        var frozen = Run("long.wav", "frozen.wav", "--freeze", "on");
        Assert.Contains("Tail  : 60.0 s, cut at ", frozen.Output);
        Assert.DoesNotContain("never held", frozen.Output);
        Assert.Equal(3 * Rate + 60 * Rate, Read("frozen.wav").Length);

        var brief = Run("in.wav", "short.wav", "--preset", "Cathedral", "--tail", "1.5");
        Assert.Contains("Tail  : 1.5 s, cut at -", brief.Output);
        Assert.Equal(Rate / 4 + Rate * 3 / 2, Read("short.wav").Length);

        Assert.DoesNotContain("cut at", Run("in.wav", "whole.wav", "--preset", "Short ambience", "--tail", "20").Output);
        Assert.Equal(Rate / 4 + 20 * Rate, Read("whole.wav").Length);
    }

    /// <summary>An empty reverb takes in two seconds of sound before it holds them, in the plugins too. A shorter input just rings out.</summary>
    [Fact]
    public void A_Freeze_That_Never_Came_Is_Announced()
    {
        Put("in.wav");
        var outcome = Run("in.wav", "out.wav", "--freeze", "on");

        Assert.Equal(0, outcome.ExitCode);
        Assert.Contains("Freeze: never held anything.", outcome.Output);
        Assert.DoesNotContain("Freeze:", Run("in.wav", "out.wav").Output);
    }

    /// <summary>What it prints can be typed in again, in a Windows that writes 0,5 as well.</summary>
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("lt-LT")]
    public void The_Settings_It_Prints_Give_The_Same_Render(string culture)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(culture);
        try
        {
            Put("in.wav");
            var outcome = Run("in.wav", "first.wav", "--preset", "Long chamber", "--mix", "0.123456789", "--predelay", "12.5");
            var printed = outcome.Output.Split(Environment.NewLine).Single(line => line.StartsWith("Reverb: "))["Reverb: ".Length..];
            Assert.DoesNotContain(',', printed);

            Run(["in.wav", "second.wav", .. printed.Split(' ')]);
            Assert.Equal(File.ReadAllBytes(Path.Combine(folder, "first.wav")), File.ReadAllBytes(Path.Combine(folder, "second.wav")));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    /// <summary>One such sample used to silence the rest of the file, with exit code 0.</summary>
    [Fact]
    public void Samples_That_Are_No_Numbers_Are_Reported()
    {
        var left = Enumerable.Repeat(0.1f, Rate).ToArray();
        left[100] = float.NaN;
        left[200] = float.PositiveInfinity;
        Put("in.wav", left, new float[Rate]);
        var outcome = Run("in.wav", "out.wav");

        Assert.Equal(Harness.Doubtful, outcome.ExitCode);
        Assert.StartsWith("2 samples of the input are no numbers.", outcome.Error);
        Assert.Contains("finite=True", outcome.Output);
        Assert.True(Read("out.wav").Left[Rate / 2] > 0.05f, "The sound after it is gone.");

        left[200] = 0.1f;
        Put("in.wav", left, new float[Rate]);
        Assert.StartsWith("1 sample of the input is no number.", Run("in.wav", "out.wav").Error);
    }

    [Fact]
    public void An_Output_That_Is_There_Is_Replaced()
    {
        Put("in.wav");
        File.WriteAllText(Path.Combine(folder, "out.wav"), "an older one");
        Assert.Equal(0, Run("in.wav", "out.wav").ExitCode);

        Assert.Equal(["in.wav", "out.wav"], Files());
        Assert.True(Read("out.wav").Length > 0);
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(384000)]
    public void The_Lowest_And_The_Highest_Rate_Are_Played(int rate)
    {
        Put("in.wav", rate: rate);
        Assert.Equal(0, Run("in.wav", "out.wav").ExitCode);

        Assert.Equal(rate, Read("out.wav").SampleRate);
        Assert.True(Read("out.wav").Left.Max() > 0.1f);
    }
}
