using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Tests;

/// <summary>A plugin with its panel, whichever format it is, as the random hand needs it.</summary>
internal interface IPanelHost
{
    EditLog Log { get; }

    /// <summary>A value from 0 to 1 as the host has it, and sets it past the panel.</summary>
    float this[ParamId id] { get; set; }

    bool Open(nint window);

    void Close();
}

/// <summary>
/// A hand that does whatever a hand can do on the panel, in any order, and a host that does whatever a host can do: also
/// inside the calls the panel makes, where it runs its message loop, takes the mouse away or closes the editor. After every
/// step the edits must be in order, and none may be left open once hand and wheel rest or the editor is closed. A seed gives
/// the same steps each time. The VST2's tests use it as well.
/// </summary>
internal sealed class RandomHand
{
    private const int Depth = 2;

    private readonly Random random;
    private readonly HostWindow window;
    private readonly IPanelHost host;
    private readonly bool looks;
    private readonly List<string> steps = [];
    private Hand hand;
    private Point pressedAt;
    private int depth;

    private RandomHand(int seed, HostWindow window, IPanelHost host, bool looks)
    {
        random = new Random(seed);
        this.window = window;
        this.host = host;
        this.looks = looks;
        Assert.True(host.Open(window.Handle));
        hand = new Hand(window);
        host.Log.During = Interfere;
    }

    /// <param name="looks">Also looks at what the panel paints again: each step then takes two pictures.</param>
    public static void Run(int seed, int count, Func<IPanelHost> create, bool looks = false) => HostWindow.Run(window => new RandomHand(seed, window, create(), looks).Go(seed, count));

    private void Go(int seed, int count)
    {
        for (var i = 0; i < count && !window.WasDisturbed; i++)
        {
            if (looks && IsOpen)
                window.Changes(StepAndPoll);
            else
                Step();

            Check(host.Log.Faults.Count == 0, "is out of order");
            Check(IsOpen || host.Log.IsClosed, "is still open, and the editor is closed");
            if (random.Next(10) == 0)
                Rest();
        }

        Rest();
        host.Close();
        Check(host.Log.IsClosed, "is still open, and the editor is closed");

        void StepAndPoll()
        {
            Step();
            if (IsOpen)
                window.Panel.Poll(Environment.TickCount64);
        }

        void Check(bool good, string what)
        {
            var fault = hand.Fault;
            if (window.WasDisturbed || good && fault == null)
                return;

            Assert.Fail($"Seed {seed}: {fault ?? $"an edit {what}: {string.Join("; ", host.Log.Faults)}"}\nThe last steps: {string.Join(", ", steps.TakeLast(12))}\nThe last calls: {string.Join(", ", host.Log.Calls.TakeLast(12))}");
        }

        void Rest()
        {
            hand.Release();
            hand.ReleaseRight();
            Do("rest", () =>
            {
                if (IsOpen)
                    window.Panel.Poll(Environment.TickCount64 + 1000);
            });
            Check(host.Log.IsClosed, "is still open, and nothing is held");
            foreach (var info in ParameterTable.All)
                Check(host[info.Id] is >= 0f and <= 1f, $"has set {info.Id} to {host[info.Id]}");
        }
    }

    private bool IsOpen => window.PanelHandle != 0;

    /// <summary>The host is inside a call of the panel's and does something before it comes back.</summary>
    private void Interfere(string call)
    {
        if (depth >= Depth || random.Next(8) != 0)
            return;

        depth++;
        steps.Add($"[in {call}");
        for (var i = random.Next(1, 4); i > 0; i--)
            Step();

        steps.Add("]");
        depth--;
    }

    private void Step()
    {
        if (!IsOpen)
        {
            // While a call of the old panel has not come back yet no host opens the next one.
            if (depth == 0)
                Do("open", () =>
                {
                    host.Close();
                    Assert.True(host.Open(window.Handle));
                    hand = new Hand(window);
                });

            return;
        }

        switch (random.Next(100))
        {
            case < 22:
                Go(Anywhere());
                break;
            case < 40:
                Do("press", Press);
                break;
            case < 55:
                Do("release", hand.Release);
                break;
            case < 70:
                var way = new Point(hand.At.X + random.Next(-3, 4), hand.At.Y + random.Next(-40, 41));
                Do($"move to {way}", () => hand.MoveTo(way));
                break;
            case < 80:
                var delta = random.Next(4) == 0 ? random.Next(-200, 201) : random.Next(2) * 240 - 120;
                Do($"wheel {delta}", () => hand.Wheel(delta));
                break;
            case < 82:
                hand.Shift = !hand.Shift;
                break;
            case < 84:
                Do(hand.HoldsRight ? "release right" : "press right", hand.HoldsRight ? hand.ReleaseRight : hand.PressRight);
                break;
            case < 87:
                Do("the mouse goes elsewhere", hand.GoesElsewhere);
                break;
            case < 88:
                Do("the release gets lost", hand.LosesRelease);
                break;
            case < 91:
                Do("poll", () => window.Panel.Poll(Environment.TickCount64 + random.Next(2) * 1000));
                break;
            case < 93:
                Do("message loop", Application.DoEvents);
                break;
            case < 96:
                Automate();
                break;
            case < 98:
                Do("Esc", () => hand.Key(Keys.Escape));
                break;
            default:
                Do("close", host.Close);
                break;
        }
    }

    private void Do(string what, Action action)
    {
        steps.Add(what);
        action();
    }

    private void Press()
    {
        if (hand.HoldsLeft)
            return;

        // Every second time quickly enough for a double-click, if it is at the same place.
        var again = random.Next(2) == 0 && Math.Abs(hand.At.X - pressedAt.X) <= 1 && Math.Abs(hand.At.Y - pressedAt.Y) <= 1;
        pressedAt = again ? new Point(-1000, -1000) : hand.At;
        if (again)
            hand.PressAgain();
        else
            hand.Press();
    }

    private void Go(Point place) => Do($"go to {place}", () =>
    {
        var wasInside = hand.ReachesPanel;
        hand.MoveTo(place);
        if (wasInside && !hand.ReachesPanel)
            hand.Leave();
    });

    private Point Anywhere()
    {
        var bar = window.Panel.PresetBar!;
        switch (random.Next(12))
        {
            case 0:
                return Hand.MiddleOf(bar.NameBounds);
            case 1:
                return Hand.MiddleOf(random.Next(2) == 0 ? bar.PreviousBounds : bar.NextBounds);
            case 2 or 3:
                return Hand.MiddleOf(bar.RowBounds(random.Next(ReverbPresets.All.Count)));
            case 4:
                return new Point(random.Next(-100, window.Panel.Width + 100), random.Next(-100, window.Panel.Height + 100));
            default:
                var info = ParameterTable.All[random.Next(ParameterTable.Count)];

                return info.Kind == ParamKind.Continuous ? hand.PlaceOf(info.Id) : hand.PlaceOf(info.Id, random.Next(info.Items.Count));
        }
    }

    private void Automate()
    {
        var info = ParameterTable.All[random.Next(ParameterTable.Count)];
        var value = info.Kind == ParamKind.Continuous ? random.NextSingle() : random.Next(2);
        Do($"the host sets {info.Id} to {value}", () => host[info.Id] = value);
    }
}
