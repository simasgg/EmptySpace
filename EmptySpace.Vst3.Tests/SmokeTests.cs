using EmptySpace.Dsp.Parameters;
using EmptySpace.EditorPreview;
using EmptySpace.Tests;

namespace EmptySpace.Vst3.Tests;

/// <summary>
/// The preview's --smoke, which a release relies on: it used to return 0 whatever the panel did, or to wait for somebody
/// to close .NET's error window.
/// </summary>
public class SmokeTests
{
    private const int Moment = 400;

    private static string? Check(PanelStore store)
    {
        string? problem = null;
        Sta.Run(() => problem = Smoke.Run(store, Moment));

        return problem;
    }

    /// <summary>How often the panel asks for a value until it is open.</summary>
    private static int ReadsToOpen()
    {
        var store = new PanelStore();
        HostWindow.Run(window => Assert.True(new PreviewEditor(store).Open(window.Handle)));

        return store.Reads;
    }

    [Fact]
    public void A_Panel_That_Works_Passes() => Assert.Null(Check(new PanelStore()));

    [Fact]
    public void A_Panel_That_Does_Not_Open_Is_Reported()
    {
        var store = new PanelStore { OnRead = () => throw new InvalidOperationException("no values") };

        Assert.Equal("The panel did not open.", Check(store));
    }

    [Fact]
    public void An_Error_The_Panel_Keeps_To_Itself_Is_Reported()
    {
        var store = new PanelStore();
        var opening = ReadsToOpen();
        store.OnRead = () =>
        {
            if (store.Reads > opening)
                throw new InvalidOperationException("the values are gone");
        };

        // On a busy machine nothing may have been polled or painted by then, but the picture that is looked at asks, too.
        Assert.Equal("The panel had an error: the values are gone", Check(store));
        Assert.True(opening >= ParameterTable.Count);
    }
}
