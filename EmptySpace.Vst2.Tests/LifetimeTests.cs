using System.Runtime.InteropServices;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Tests;

namespace EmptySpace.Vst2.Tests;

/// <summary>
/// The end of a plugin, and what goes on around it in the host's process. VST.NET never lets go of a closed
/// plugin, so it has to give up by itself what is large and what is on the screen. The tests measure their
/// process, so they run alone.
/// </summary>
[Collection(nameof(LifetimeTests))]
[CollectionDefinition(nameof(LifetimeTests), DisableParallelization = true)]
public partial class LifetimeTests
{
    [Fact]
    public void A_Closed_Plugin_Leaves_Neither_Its_Panel_Nor_Its_Memory() => Sta.Run(() =>
    {
        using var window = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ClientSize = new Size(954, 430) };
        window.Show();
        var closed = new List<TestHost>();   // as the handle VST.NET never frees
        for (var i = 0; i < 5; i++)
            OpenPlayAndClose();

        var before = GC.GetTotalMemory(true);
        for (var i = 0; i < 100; i++)
            OpenPlayAndClose();

        var grown = (GC.GetTotalMemory(true) - before) / 1024;
        Assert.True(grown < 5 * 1024, $"100 closed plugins hold {grown} KB.");
        GC.KeepAlive(closed);

        void OpenPlayAndClose()
        {
            var host = new TestHost();
            var sound = new float[TestHost.Block];
            sound[0] = 1f;
            host.Play(sound, sound);
            Assert.True(host.Commands.EditorOpen(window.Handle));
            Application.DoEvents();
            Assert.NotEqual(0, FirstChild(window.Handle));

            host.Commands.Close();

            Assert.Equal(0, FirstChild(window.Handle));
            closed.Add(host);
        }
    });

    [Fact]
    public void A_Block_That_Comes_After_The_End_Passes_Its_Input_On()
    {
        var host = new TestHost();
        float[] left = new float[TestHost.Block], right = new float[TestHost.Block];
        left[3] = 0.5f;
        right[4] = -0.25f;
        host.Play(left, right);
        var processor = host.Processor;
        host.Commands.Close();

        PassesOn();
        processor.SampleRate = 96000f;
        processor.BlockSize = 4096;
        Assert.True(processor.TailSize > 0);
        PassesOn();

        void PassesOn()
        {
            var (outLeft, outRight) = host.Play(left, right);
            Assert.Equal(left, outLeft);
            Assert.Equal(right, outRight);
        }
    }

    /// <summary>The host's automation and the hand on the panel may write one parameter at the same moment, from two threads.</summary>
    [Fact]
    public void What_Is_Heard_Is_What_The_Host_Reads_Also_When_Two_Write_At_Once()
    {
        const int index = (int)ParamId.Mix;
        var host = new TestHost();
        using var meeting = new Barrier(2);
        var silence = new float[1];
        var apart = 0;
        const int rounds = 20000;
        var other = new Thread(() =>
        {
            for (var i = 0; i < rounds; i++)
            {
                meeting.SignalAndWait();
                host.Commands.SetParameter(index, i % 2 == 0 ? 0.2f : 0.3f);
                meeting.SignalAndWait();
            }
        });
        other.Start();
        for (var i = 0; i < rounds; i++)
        {
            meeting.SignalAndWait();
            host.Commands.SetParameter(index, i % 2 == 0 ? 0.7f : 0.8f);
            meeting.SignalAndWait();
            host.Play(silence, silence);
            if (host.Core.Get(ParamId.Mix) != host.Commands.GetParameter(index))
                apart++;
        }

        other.Join();
        Assert.Equal(0, apart);
    }

    /// <summary>Other .NET code in the host may forbid collections for a moment. The runtime then answers a wish for another mode with an exception.</summary>
    [Fact]
    public void Code_That_Forbids_Collections_Does_Not_Stop_The_Plugin()
    {
        Assert.True(GC.TryStartNoGCRegion(20_000_000));
        var host = new TestHost();
        GC.EndNoGCRegion();

        var sound = new float[TestHost.Block];
        sound[0] = 1f;
        Assert.NotEqual(0f, host.Play(sound, sound).Left[0]);
    }

    private static nint FirstChild(nint window) => GetWindow(window, 5);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint window, uint which);
}
