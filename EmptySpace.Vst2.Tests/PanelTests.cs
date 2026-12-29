using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using EmptySpace.Dsp.Parameters;

namespace EmptySpace.Vst2.Tests;

/// <summary>
/// The panel in a VST2 host's window, opened by the editor opcodes and driven with the mouse messages a hand makes.
/// </summary>
public partial class PanelTests
{
    private const int MouseMove = 0x0200;
    private const int LeftDown = 0x0201;
    private const int LeftUp = 0x0202;
    private const int LeftDownAgain = 0x0203;
    private const int LeftButton = 1;
    private const int ShiftKey = 0x10;
    private const int Child = 5;
    private const int Attempts = 20;

    // Every mouse button (3 is Ctrl+Break), and Shift.
    private static readonly int[] WatchedKeys = [LeftButton, 2, 4, 5, 6, ShiftKey];

    private static readonly Size PanelSize = new(954, 430);

    /// <summary>
    /// Far outside the desktop, and a place of this process's own: Windows Forms raises a double-click only in the window
    /// that is on top there, which would be another run's if two shared a place.
    /// </summary>
    private static readonly Point Place = new(-4000 - Environment.ProcessId / 4 % 28 * 1000, -4000 - Environment.ProcessId / 112 % 40 * 500);

    /// <summary>Takes no focus from whoever works on the machine.</summary>
    private sealed class HostWindow : Form
    {
        public HostWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Location = Place;
            ClientSize = PanelSize;
        }

        protected override bool ShowWithoutActivation => true;

        /// <summary>The window the plugin put into this one, or 0.</summary>
        public nint Panel => GetWindow(Handle, Child);
    }

    /// <summary>Somebody clicked or pressed Shift at this machine while a message was on its way.</summary>
    private sealed class DisturbedException : Exception;

    /// <summary>Runs a test on a thread like a host's UI thread, with a window of the host's on the screen; once more if it was disturbed.</summary>
    private static void OnUiThread(Action<TestHost, HostWindow> test, bool answersEdits = true)
    {
        var failure = Run(test, answersEdits);
        for (var i = 1; i < Attempts && failure?.SourceException is DisturbedException; i++)
            failure = Run(test, answersEdits);

        failure?.Throw();
    }

    private static ExceptionDispatchInfo? Run(Action<TestHost, HostWindow> test, bool answersEdits)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var window = new HostWindow();
                window.Show();
                test(new TestHost { AnswersEdits = answersEdits }, window);
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        return failure;
    }

    /// <summary>A hand on the mouse, and on Shift. Every message tells what is held at that moment.</summary>
    private sealed class Hand(nint panel, Point at)
    {
        private bool holds;

        public bool Shift { get; set; }

        public void Press()
        {
            holds = true;
            Send(LeftDown);
        }

        /// <summary>The second press of a double-click, at the place of the first: Windows sends another message for it.</summary>
        public void PressAgain(Point place)
        {
            at = place;
            holds = true;
            Send(LeftDownAgain);
        }

        /// <summary>Pixel by pixel; a negative way goes down.</summary>
        public void MoveUp(int pixels)
        {
            for (var i = 0; i < Math.Abs(pixels); i++)
            {
                at.Y -= Math.Sign(pixels);
                Send(MouseMove);
            }
        }

        public void MoveRight(int pixels)
        {
            for (var i = 0; i < pixels; i++)
            {
                at.X++;
                Send(MouseMove);
            }
        }

        public void Release()
        {
            holds = false;
            Send(LeftUp);
        }

        public void Drag(int pixelsUp)
        {
            Press();
            MoveUp(pixelsUp);
            Release();
        }

        /// <summary>Two presses so close together in time and place that Windows calls it a double-click.</summary>
        public void DragTwice(int pixelsUp, int thenPixelsUp)
        {
            var place = at;
            Drag(pixelsUp);
            PressAgain(place);
            MoveUp(thenPixelsUp);
            Release();
        }

        private void Send(int message)
        {
            // Windows Forms takes the held buttons and keys from the thread's keyboard state, not from the message. What is
            // really pressed or let go at this machine gets into that state too: hence it is set before every message, and
            // looked at again after it.
            var keys = new byte[256];
            keys[LeftButton] = (byte)(holds ? 0x80 : 0);
            keys[ShiftKey] = (byte)(Shift ? 0x80 : 0);
            SetKeyboardState(keys);
            SendMessage(panel, message, holds ? LeftButton : 0, (at.Y << 16) | at.X);
            if (WatchedKeys.Any(key => GetKeyState(key) < 0 != keys[key] >= 0x80))
                throw new DisturbedException();
        }
    }

    [Fact]
    public void The_Panel_Opens_In_The_Hosts_Window_As_Often_As_Asked() => OnUiThread((host, window) =>
    {
        Assert.True(host.Commands.EditorGetRect(out var bounds));
        Assert.Equal(new Rectangle(Point.Empty, PanelSize), bounds);

        for (var i = 0; i < 3; i++)
        {
            Assert.True(host.Commands.EditorOpen(window.Handle));
            Assert.NotEqual(0, window.Panel);
            Assert.True(GetWindowRect(window.Panel, out var area));
            Assert.Equal(window.RectangleToScreen(bounds), Rectangle.FromLTRB(area.Left, area.Top, area.Right, area.Bottom));

            host.Commands.EditorClose();
            Assert.Equal(0, window.Panel);
        }
    });

    // The dials' centres; 200 pixels are a dial's whole range.
    [Theory]
    [InlineData(ParamId.Size, 102, 203, true)]
    [InlineData(ParamId.Size, 102, 203, false)]
    [InlineData(ParamId.PreDelay, 266, 265, true)]
    [InlineData(ParamId.PreDelay, 266, 265, false)]
    public void A_Drag_Moves_Its_Own_Parameter_In_One_Touch(ParamId id, int x, int y, bool hostAnswersEdits) => OnUiThread((host, window) =>
    {
        var before = Values(host);
        Assert.True(host.Commands.EditorOpen(window.Handle));

        new Hand(window.Panel, new Point(x, y)).Drag(50);
        host.Commands.EditorClose();

        // The host hears every step as it keeps the parameter, from 0 to 1, and an end, whatever it said to the begin.
        var index = (int)id;
        Assert.Equal([$"begin {index}", .. Enumerable.Repeat($"perform {index}", 50), $"end {index}"], host.Edits);
        for (var i = 0; i < 50; i++)
            Assert.Equal(before[index] + (i + 1) / 200f, host.Performed[i], 4);

        before[index] = host.Performed[^1];
        Assert.Equal(before, Values(host));
    }, hostAnswersEdits);

    [Fact]
    public void A_Drag_Past_The_End_Of_The_Range_Sends_Nothing_More() => OnUiThread((host, window) =>
    {
        const int size = (int)ParamId.Size;
        Assert.True(host.Commands.EditorOpen(window.Handle));

        new Hand(window.Panel, new Point(102, 203)).Drag(130);
        host.Commands.EditorClose();

        Assert.Equal([$"begin {size}", .. Enumerable.Repeat($"perform {size}", 100), $"end {size}"], host.Edits);
        Assert.Equal(1f, host.Performed[^1]);
    });

    [Theory]
    [InlineData(ParamId.Size, 102, 203)]
    [InlineData(ParamId.PreDelay, 266, 265)]
    public void Shift_Changes_The_Speed_Of_A_Drag_And_Not_The_Way_It_Has_Come(ParamId id, int x, int y) => OnUiThread((host, window) =>
    {
        var value = host.Commands.GetParameter((int)id);
        Assert.True(host.Commands.EditorOpen(window.Handle));
        var hand = new Hand(window.Panel, new Point(x, y));

        hand.Press();
        hand.MoveUp(60);
        hand.Shift = true;
        hand.MoveUp(20);
        hand.Shift = false;
        hand.MoveUp(10);
        hand.Release();
        host.Commands.EditorClose();

        // Half a percent for each pixel, a quarter of that with Shift.
        float[] steps = [.. Enumerable.Repeat(1 / 200f, 60), .. Enumerable.Repeat(1 / 800f, 20), .. Enumerable.Repeat(1 / 200f, 10)];
        Assert.Equal(steps.Length, host.Performed.Count);
        for (var i = 0; i < steps.Length; i++)
        {
            value += steps[i];
            Assert.Equal(value, host.Performed[i], 1e-5f);
        }
    });

    [Fact]
    public void Every_Drag_Starts_Afresh() => OnUiThread((host, window) =>
    {
        Assert.True(host.Commands.EditorOpen(window.Handle));
        var hand = new Hand(window.Panel, new Point(102, 203));

        hand.Press();
        hand.MoveUp(20);
        hand.Shift = true;
        hand.MoveUp(20);
        hand.Release();
        Assert.Equal(0.625f, Decay(), 1e-5f);

        hand.Shift = false;
        hand.Drag(-20);
        Assert.Equal(0.525f, Decay(), 1e-5f);

        hand.Shift = true;
        hand.Drag(-20);
        Assert.Equal(0.5f, Decay(), 1e-5f);
        host.Commands.EditorClose();

        float Decay() => host.Commands.GetParameter((int)ParamId.Size);
    });

    [Theory]
    [InlineData(5, 5)]
    [InlineData(5, 0)]
    [InlineData(0, 5)]
    [InlineData(1, 2)]
    public void Two_Quick_Drags_Are_No_Double_Click(int first, int second) => OnUiThread((host, window) =>
    {
        Assert.True(host.Commands.EditorOpen(window.Handle));

        new Hand(window.Panel, new Point(102, 203)).DragTwice(first, second);
        host.Commands.EditorClose();

        Assert.Equal(0.5f + (first + second) / 200f, host.Commands.GetParameter((int)ParamId.Size), 4);
    });

    [Fact]
    public void A_Quick_Drag_That_Ends_On_Another_Knob_Leaves_That_One_Alone() => OnUiThread((host, window) =>
    {
        const int mix = (int)ParamId.Mix, preDelay = (int)ParamId.PreDelay;
        host.Commands.SetParameter(preDelay, 0.9f);
        Assert.True(host.Commands.EditorOpen(window.Handle));

        new Hand(window.Panel, new Point(266, 145)).DragTwice(0, -120);
        host.Commands.EditorClose();

        Assert.Equal(0f, host.Commands.GetParameter(mix), 4);
        Assert.Equal(0.9f, host.Commands.GetParameter(preDelay));
        Assert.DoesNotContain($"begin {preDelay}", host.Edits);
    });

    [Fact]
    public void A_Double_Click_That_Slips_Onto_The_Next_Knob_Resets_The_One_Pressed() => OnUiThread((host, window) =>
    {
        const int damping = (int)ParamId.Damping, diffusion = (int)ParamId.Diffusion;
        host.Commands.SetParameter(damping, 0.9f);
        host.Commands.SetParameter(diffusion, 0.9f);
        Assert.True(host.Commands.EditorOpen(window.Handle));

        var place = new Point(418, 160);
        var hand = new Hand(window.Panel, place);
        hand.Drag(0);
        hand.PressAgain(place);
        hand.MoveRight(150);
        hand.Release();
        host.Commands.EditorClose();

        Assert.Equal(0.5f, host.Commands.GetParameter(damping));
        Assert.Equal(0.9f, host.Commands.GetParameter(diffusion));
        Assert.DoesNotContain($"begin {diffusion}", host.Edits);
    });

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(1, -1)]
    public void A_Double_Click_Resets_Also_From_A_Shaky_Hand(int first, int second) => OnUiThread((host, window) =>
    {
        const int size = (int)ParamId.Size;
        host.Commands.SetParameter(size, 0.9f);
        Assert.True(host.Commands.EditorOpen(window.Handle));

        new Hand(window.Panel, new Point(102, 203)).DragTwice(first, second);
        host.Commands.EditorClose();

        Assert.Equal(0.5f, host.Commands.GetParameter(size));
        Assert.Equal(2, host.Edits.Count(edit => edit == $"begin {size}"));
        Assert.Equal(2, host.Edits.Count(edit => edit == $"end {size}"));
    });

    [Fact]
    public void A_Value_That_Is_No_Number_Shows_As_The_Default() => OnUiThread((host, window) =>
    {
        const int size = (int)ParamId.Size;
        Assert.True(host.Commands.String2Parameter(size, "NaN"));   // the framework takes it
        Assert.True(host.Commands.EditorOpen(window.Handle));

        new Hand(window.Panel, new Point(102, 203)).Drag(50);
        host.Commands.EditorClose();

        Assert.Equal(0.75f, host.Commands.GetParameter(size), 4);
    });

    private static float[] Values(TestHost host) => [.. Enumerable.Range(0, host.Info.ParameterCount).Select(host.Commands.GetParameter)];

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Edges(int Left, int Top, int Right, int Bottom);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial nint SendMessage(nint window, int message, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetKeyboardState(byte[] keys);

    [LibraryImport("user32.dll")]
    private static partial short GetKeyState(int key);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint window, int which);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out Edges edges);
}
