using System.Text;
using NPlug.Validator;
using Xunit.Abstractions;

namespace EmptySpace.Vst3.Tests;

/// <summary>
/// Steinberg's VST3 validator — the SDK's own conformance suite, shipped by NPlug.Validator with a
/// native proxy that hands it this assembly's factory — run over the module in process: bus scans,
/// parameter scans, units, state transitions, processing at every block size and sample rate it
/// tries, automation, flushes, silence and the tail. The whole report goes to the test output.
/// </summary>
public class ValidatorTests(ITestOutputHelper output)
{
    [PlainPathFact]
    public void The_Steinberg_Validator_Passes()
    {
        var log = new StringWriter(new StringBuilder());
        var errors = new StringWriter(new StringBuilder());

        var passed = AudioPluginValidator.Validate(() => EmptySpaceFactory.Create().Export(), log, errors);

        var report = log.ToString();
        output.WriteLine(report);
        output.WriteLine(errors.ToString());
        Assert.True(passed, "the validator reported failures; see the test output");
        Assert.Contains("0 tests failed", report);
        Assert.Contains("EmptySpace", report);
    }

    /// <summary>
    /// The validator gets the path of its proxy in the letters of the Windows code page and reads them in two ways, so below
    /// a folder with other letters than ASCII's it finds nothing. That says nothing about the plugin, which hosts load from there.
    /// </summary>
    private sealed class PlainPathFactAttribute : FactAttribute
    {
        public PlainPathFactAttribute()
        {
            if (!Ascii.IsValid(AppContext.BaseDirectory))
                Skip = $"Steinberg's validator cannot read the letters in this path: {AppContext.BaseDirectory}";
        }
    }
}
