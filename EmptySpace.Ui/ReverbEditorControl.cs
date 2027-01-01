using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Reflection;
using System.Runtime.InteropServices;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Ui.Hosting;

namespace EmptySpace.Ui;

/// <summary>
/// The plugin's custom editor surface, a monochrome dark instrument panel: the big ringed DECAY knob
/// leading, a MIX / PREDELAY knob column beside it, then the DAMPING / SHAPE / EQ / MOD cards — four
/// equal columns of two stacked knobs, each ruled in its section's grey — a bottom row of ENGINE /
/// LFO / FREEZE selectors, and a two-line description strip explaining the current engine + LFO
/// shape. The PRESET ◀ name ▶ item rides the top strip between the wordmark and the info block,
/// and its factory-voicing list drops below it. Everything is bound to the plugin's parameters
/// through <see cref="IEditorParameters"/> (so the same panel serves the VST2 and the VST3 plugin): a
/// timer polls them so host automation is reflected live; user gestures write straight back to the
/// host. This runs on the UI thread only — it never touches the audio path, so there are no real-time
/// constraints here.
///
/// <b>A gesture is one edit</b>, a single touch to the host: a press until its release, or a turn of the
/// wheel until it rests. It ends whatever interrupts it: the mouse goes to a message box or to another
/// button, a Mode flip gates the widget, the window goes. A host may also run its message loop inside a
/// call the panel makes (<see cref="Tell"/>), and the release, the next press or the end of the editor
/// then arrives before the call is back.
///
/// The keyboard stays the host's (<see cref="HostKeyboard"/>), and an exception stays here
/// (<see cref="Note"/>): Windows Forms would open .NET's own error window over the host for it, and after
/// one in a paint it would never paint the panel again.
///
/// Widgets the Freeverb engine ignores carry <see cref="Widget.PlateOnly"/>, which alone drives both
/// the scrim and the gate — this control holds no list of them. A repaint is clipped to the widget
/// whose value moved. The whole panel is painted again when Mode or the LFO shape changes, since those
/// also redraw the description strip and the scrims, and when the preset list opens or closes.
/// </summary>
internal sealed partial class ReverbEditorControl : Control
{
    public const int EditorWidth = 954;
    public const int EditorHeight = 430;

    // Windows wakes a timer in steps of 15.6 ms: 30 is two of them, 33 would be three.
    private const int PollMs = 30;
    private const int WheelRestMs = 500;
    private const float WheelNotch = 120f;

    private const float SideMargin = 24f;
    private const float TitleX = 22f;
    private const float TitleY = 12f;
    private const float MarkWidth = 5f;
    private const float MarkHeight = 30f;
    private const float TitleTextX = TitleX + MarkWidth + 12f;
    private const float InfoTop = 14f;
    private const float InfoLineHeight = 15f;
    private const float AccentRuleHeight = 3f;
    private const float CardRadius = 10f;
    private const float PresetStripTop = 16f;
    private const float PresetStripWidth = 330f;
    private const float PresetStripHeight = 26f;
    private const float ContentTop = 88f;
    private const float ContentBottom = 318f;
    private const float NarrowBoxWidth = 124f;
    private const float BoxGap = 26f;
    private const float BoxColumns = 4f;
    private const float BoxStride = NarrowBoxWidth + BoxGap;
    private const float DampingBoxLeft = EditorWidth - SideMargin - BoxColumns * NarrowBoxWidth - (BoxColumns - 1f) * BoxGap;
    private const float ShapeBoxLeft = DampingBoxLeft + BoxStride;
    private const float EqBoxLeft = ShapeBoxLeft + BoxStride;
    private const float ModBoxLeft = EqBoxLeft + BoxStride;
    private const float DecayCellLeft = 14f;
    private const float DecayCellWidth = 176f;
    private const float DecayOuterRadius = 74f;
    private const float LeftCellLeft = DecayCellLeft + DecayCellWidth + BoxGap;
    private const float LeftCellWidth = 100f;
    private const float LeftCellHeight = 106f;
    private const float MixCellTop = 92f;
    private const float PreDelayCellTop = ContentBottom - LeftCellHeight;
    private const float SmallKnobRadius = 25f;
    private const float BoxTitleHeight = 26f;
    private const float BoxInnerPadding = 10f;
    private const float GroupRowGap = 14f;
    private const float GroupKnobRadius = 21f;
    private const float GroupKnobTop = ContentTop + BoxTitleHeight;
    private const float GroupCellHeight = (ContentBottom - GroupKnobTop - BoxInnerPadding - GroupRowGap) / 2f;
    private const float GroupRow2Top = GroupKnobTop + GroupCellHeight + GroupRowGap;
    private const float BarY = 332f;
    private const float BarHeight = 26f;
    private const float LfoItemLeft = 300f;
    private const float FreezeItemLeft = 470f;
    private const float DescriptionLine1Y = 372f;
    private const float DescriptionLine2Y = 394f;
    private const float FaultY = 408f;
    private const float FaultHeight = 18f;

    private const string PlateDescription = "Plate: fast-building Dattorro tank, dense chorused tail, dark lush tone";
    private const string FreeverbDescription = "Freeverb: classic Schroeder comb bank, looser grain, airier vintage tone";
    private const string SineDescription = "Sine: cyclic dual-sine tank modulation, the classic chorused plate movement";
    private const string DriftDescription = "Drift: seeded random wander modulation, non-cyclic and less pitchy";

    private static readonly string VersionLine = $"Version {ReadVersion()}";

    private readonly EditorTheme theme = new();
    private readonly List<Widget> widgets = [];
    private readonly System.Windows.Forms.Timer syncTimer;
    private readonly LinearGradientBrush background;
    private readonly (string Title, RectangleF Bounds, GraphicsPath Path, KnobPalette Palette)[] sectionCards;

    private IEditorParameters? parameters;
    private string formatLabel = "";
    private PresetBarWidget? presetBar;
    private string? fault;

    // The gesture there is: the widget a press holds, or the one the wheel is turning. Never both.
    private Widget? active;
    private Widget? turned;
    private long turnedAt;
    private float dragStartY;
    private bool dragged;
    private bool draggedBefore;

    // What the host knows of it: the widget whose edit is open, and whether the host is inside a call right now.
    private Widget? edited;
    private bool telling;

    private bool hostWasActive;
    private float titleSplitX = -1f;
    private bool lastFreeverbActive;
    private bool lastDriftActive;
    private bool initialized;

    private bool FreeverbActive => parameters != null && ParameterTable.SwitchOn(parameters.Get(ParamId.Mode));

    private bool DriftActive => parameters != null && ParameterTable.SwitchOn(parameters.Get(ParamId.ModShape));

    public ReverbEditorControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        DoubleBuffered = true;
        TabStop = false;
        Size = new Size(EditorWidth, EditorHeight);
        BackColor = theme.BackgroundBottom;
        background = new LinearGradientBrush(new RectangleF(0f, 0f, EditorWidth, EditorHeight), theme.BackgroundTop, theme.BackgroundBottom, 90f);
        sectionCards =
        [
            Card("DAMPING", DampingBoxLeft, theme.DampingPalette),
            Card("SHAPE", ShapeBoxLeft, theme.ShapePalette),
            Card("EQ", EqBoxLeft, theme.EqPalette),
            Card("MOD", ModBoxLeft, theme.ModPalette),
        ];

        syncTimer = new System.Windows.Forms.Timer { Interval = PollMs };
        syncTimer.Tick += OnSyncTick;
    }

    /// <summary>Whether a click takes the keyboard: only where the wheel would not come here otherwise.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool TakesFocus { get; set; } = HostKeyboard.WheelNeedsFocus;

    /// <summary>For the tests, as the next two: they ask the panel itself where things are.</summary>
    internal IReadOnlyList<Widget> Widgets => widgets;

    internal PresetBarWidget? PresetBar => presetBar;

    /// <summary>What <see cref="Note"/> was told first.</summary>
    internal string? Fault => fault;

    /// <summary>Binds the panel to <paramref name="parameters"/>; <paramref name="label"/> is the info block's format line.</summary>
    public void Initialize(IEditorParameters parameters, string label, PanelMemory memory)
    {
        if (initialized)
            return;

        initialized = true;
        this.parameters = parameters;
        formatLabel = label;

        widgets.Add(new DecayKnobWidget("DECAY", parameters, ParamId.Size, new RectangleF(DecayCellLeft, ContentTop, DecayCellWidth, ContentBottom - ContentTop), DecayOuterRadius));
        widgets.Add(new KnobWidget("MIX", parameters, ParamId.Mix, new RectangleF(LeftCellLeft, MixCellTop, LeftCellWidth, LeftCellHeight), SmallKnobRadius, theme.MixPalette, headline: true));
        widgets.Add(new KnobWidget("PREDELAY", parameters, ParamId.PreDelay, new RectangleF(LeftCellLeft, PreDelayCellTop, LeftCellWidth, LeftCellHeight), SmallKnobRadius, theme.MixPalette, headline: true));

        widgets.Add(new KnobWidget("High", parameters, ParamId.Damping, new RectangleF(DampingBoxLeft, GroupKnobTop, NarrowBoxWidth, GroupCellHeight), GroupKnobRadius, theme.DampingPalette));
        widgets.Add(new KnobWidget("Bass", parameters, ParamId.Bass, new RectangleF(DampingBoxLeft, GroupRow2Top, NarrowBoxWidth, GroupCellHeight), GroupKnobRadius, theme.DampingPalette));

        widgets.Add(new KnobWidget("Diffuse", parameters, ParamId.Diffusion, new RectangleF(ShapeBoxLeft, GroupKnobTop, NarrowBoxWidth, GroupCellHeight), GroupKnobRadius, theme.ShapePalette));
        widgets.Add(new KnobWidget("Width", parameters, ParamId.Width, new RectangleF(ShapeBoxLeft, GroupRow2Top, NarrowBoxWidth, GroupCellHeight), GroupKnobRadius, theme.ShapePalette));

        widgets.Add(new KnobWidget("HighCut", parameters, ParamId.HighCut, new RectangleF(EqBoxLeft, GroupKnobTop, NarrowBoxWidth, GroupCellHeight), GroupKnobRadius, theme.EqPalette));
        widgets.Add(new KnobWidget("LowCut", parameters, ParamId.LowCut, new RectangleF(EqBoxLeft, GroupRow2Top, NarrowBoxWidth, GroupCellHeight), GroupKnobRadius, theme.EqPalette));

        widgets.Add(new KnobWidget("Rate", parameters, ParamId.ModRate, new RectangleF(ModBoxLeft, GroupKnobTop, NarrowBoxWidth, GroupCellHeight), GroupKnobRadius, theme.ModPalette) { PlateOnly = true });
        widgets.Add(new KnobWidget("Depth", parameters, ParamId.ModDepth, new RectangleF(ModBoxLeft, GroupRow2Top, NarrowBoxWidth, GroupCellHeight), GroupKnobRadius, theme.ModPalette) { PlateOnly = true });

        widgets.Add(new BarSelectorWidget("ENGINE", parameters, ParamId.Mode, new RectangleF(SideMargin, BarY, 240f, BarHeight)));
        widgets.Add(new BarSelectorWidget("LFO", parameters, ParamId.ModShape, new RectangleF(LfoItemLeft, BarY, 150f, BarHeight)) { PlateOnly = true });
        widgets.Add(new BarSelectorWidget("FREEZE", parameters, ParamId.Freeze, new RectangleF(FreezeItemLeft, BarY, 150f, BarHeight), emphasizeOn: true));

        presetBar = new PresetBarWidget(parameters, memory, new RectangleF(DampingBoxLeft, PresetStripTop, PresetStripWidth, PresetStripHeight));

        lastFreeverbActive = FreeverbActive;
        lastDriftActive = DriftActive;

        syncTimer.Start();
        Invalidate();
    }

    /// <summary>What fails stays unpainted. Windows Forms must not hear of it: it would show a red cross from then on.</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        try
        {
            PaintPanel(e.Graphics);
        }
        catch (Exception exception)
        {
            Note(exception);
        }
    }

    private void PaintPanel(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        g.FillRectangle(background, ClientRectangle);
        g.FillRectangle(theme.TitleBrush, TitleX, TitleY + 2f, MarkWidth, MarkHeight);
        if (titleSplitX < 0f)
            titleSplitX = TitleTextX + g.MeasureString("EMPTY", theme.TitleLightFont, int.MaxValue, theme.TitleFormat).Width;

        g.DrawString("EMPTY", theme.TitleLightFont, theme.TitleDimBrush, new PointF(TitleTextX, TitleY), theme.TitleFormat);
        g.DrawString("SPACE", theme.TitleFont, theme.TitleBrush, new PointF(titleSplitX, TitleY), theme.TitleFormat);

        g.DrawString(VersionLine, theme.InfoFont, theme.InfoBrush, new PointF(EditorWidth - SideMargin + 2f, InfoTop), theme.RightFormat);
        g.DrawString(formatLabel, theme.InfoFont, theme.InfoBrush, new PointF(EditorWidth - SideMargin + 2f, InfoTop + InfoLineHeight), theme.RightFormat);

        // Before what may have failed, or it would not be seen.
        if (fault != null)
            g.DrawString($"This panel had an error and goes on: {fault}", theme.DescriptionFont, theme.TextBrightBrush, new RectangleF(SideMargin, FaultY, EditorWidth - 2f * SideMargin, FaultHeight), theme.RowFormat);

        var clip = g.ClipBounds;
        foreach (var (title, card, path, palette) in sectionCards)
        {
            g.FillPath(theme.CardBrush, path);

            g.SetClip(path, CombineMode.Intersect);
            g.FillRectangle(palette.Marker, card.Left, card.Top, card.Width, AccentRuleHeight);
            g.SetClip(clip);

            EditorDraw.DrawCentered(g, theme, title, theme.SectionFont, theme.TextBrightBrush, new RectangleF(card.Left, card.Top + AccentRuleHeight, card.Width, BoxTitleHeight - AccentRuleHeight));
        }

        var freeverb = FreeverbActive;
        foreach (var widget in widgets)
            widget.Paint(g, theme, freeverb, widget == active);

        presetBar?.Paint(g, theme);

        g.DrawString(freeverb ? FreeverbDescription : PlateDescription, theme.DescriptionFont, theme.TextBrightBrush, SideMargin, DescriptionLine1Y);
        g.DrawString(DriftActive ? DriftDescription : SineDescription, theme.DescriptionFont, freeverb ? theme.TextDimBrush : theme.TextBrightBrush, SideMargin, DescriptionLine2Y);

        presetBar?.PaintOverlay(g, theme);
    }

    private static (string, RectangleF, GraphicsPath, KnobPalette) Card(string title, float left, KnobPalette palette)
    {
        var bounds = new RectangleF(left, ContentTop, NarrowBoxWidth, ContentBottom - ContentTop);

        return (title, bounds, EditorDraw.RoundedRectangle(bounds, CardRadius), palette);
    }

    protected override void WndProc(ref Message m)
    {
        try
        {
            if (HostKeyboard.IsPressOf(Keys.Escape, m) && presetBar?.CloseList() == true)
            {
                Invalidate();
                return;
            }

            if (!HostKeyboard.PassOn(m))
                base.WndProc(ref m);
        }
        catch (Exception exception)
        {
            Note(exception);
            GiveUpGesture();
        }
    }

    /// <summary>In a host that is a .NET program itself, no key is one for moving about in a form.</summary>
    protected override bool IsInputKey(Keys keyData) => true;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (telling)
            return;

        if (TakesFocus)
            Focus();

        // A turn of the wheel; a press whose release never came; or a drag, which another button cuts short.
        EndGesture();
        if (!Capture)
            return;   // the host took its time over it: this press is over by now, or the editor is

        if (e.Button != MouseButtons.Left)
        {
            if (presetBar?.OnOtherPress(e.Location) == true)
                Invalidate();

            return;
        }

        draggedBefore = dragged;
        dragged = false;
        var taken = false;
        Tell(() => taken = presetBar?.OnPress(e.Location, e.Clicks) == true);
        if (taken)
        {
            hostWasActive = GetActiveWindow() != 0;
            Invalidate();

            return;
        }

        if (Find(e.Location) is not { } widget)
            return;

        widget.Sync();   // the host may have moved it since the last poll
        if (!widget.WantsPress(e.Location))
            return;

        active = widget;
        dragStartY = e.Y;
        BeginEdit(widget);
        if (active == widget)
            Tell(() => widget.OnPress(e.Location));

        InvalidateWidget(widget.HitBounds);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (presetBar?.OnMove(e.Location) == true)
            InvalidateWidget(presetBar.ListBounds);

        if (telling || active is not { } held)
            return;

        if ((e.Button & MouseButtons.Left) == 0 || held.IsGated(FreeverbActive))
        {
            EndGesture();
            return;
        }

        // A hand that shakes by a pixel still double-clicks.
        dragged |= Math.Abs(e.Y - dragStartY) > 1f;
        Tell(() => held.OnDrag(e.Y - dragStartY, (ModifierKeys & Keys.Shift) == Keys.Shift));
        InvalidateWidget(held.HitBounds);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left)
            return;

        EndGesture();
        if (telling)
            return;

        var chosen = false;
        Tell(() => chosen = presetBar?.OnRelease(e.Location) == true);
        if (chosen)
            Invalidate();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);

        // This comes with the second release, wherever the pointer is by then. What was pressed is the active widget, its
        // edit still open, and after a drag in either press it is no double-click.
        if (e.Button != MouseButtons.Left || telling || active is not { } held || dragged || draggedBefore)
            return;

        Tell(held.OnReset);
        InvalidateWidget(held.HitBounds);
    }

    /// <summary>The mouse went elsewhere, to a message box for one: no release will come. After a release it is over already.</summary>
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (Capture)
            return;

        presetBar?.OnCancel();
        EndGesture();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (presetBar?.OnMove(new PointF(-1f, -1f)) == true)
            InvalidateWidget(presetBar.ListBounds);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);

        // While something is held the wheel is not for the knob under the pointer, and the open list has no use for it.
        var taken = telling || active != null || presetBar?.OverlayOpen == true;
        var knob = taken ? null : Find(e.Location) as RotaryWidget;

        // What is not handled Windows offers to the window around the panel, which would scroll along.
        if (e is HandledMouseEventArgs wheel)
            wheel.Handled = taken || knob != null;

        if (knob == null || e.Delta == 0)
            return;

        knob.Sync();
        if (knob.IsAtEnd(e.Delta > 0))
            return;

        turnedAt = Environment.TickCount64;
        if (turned != knob)
        {
            EndGesture();
            if (!IsHandleCreated)
                return;

            turned = knob;
            BeginEdit(knob);
        }

        if (turned == knob)
            Tell(() => knob.OnWheel(e.Delta / WheelNotch, (ModifierKeys & Keys.Shift) == Keys.Shift));

        InvalidateWidget(knob.HitBounds);
    }

    /// <summary>The end of the panel. A host may also take its window away, and the panel with it, without closing the editor.</summary>
    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (!RecreatingHandle)
        {
            syncTimer.Stop();
            GiveUpGesture();
        }

        base.OnHandleDestroyed(e);
    }

    /// <summary>Opens the edit of the gesture that has just begun.</summary>
    private void BeginEdit(Widget widget)
    {
        edited = widget;
        Tell(() => parameters!.BeginEdit(widget.Id));
    }

    /// <summary>The gesture is over, if there is one; its edit ends with it.</summary>
    private void EndGesture()
    {
        if ((active ?? turned) is not { } ended)
            return;

        active = null;
        turned = null;
        InvalidateWidget(ended.HitBounds);
        EndEdit();
    }

    /// <summary>The same where nothing may fail any more.</summary>
    private void GiveUpGesture()
    {
        try
        {
            EndGesture();
        }
        catch (Exception exception)
        {
            Note(exception);
        }
    }

    /// <summary>Ends the edit whose gesture is over, but not while the host is inside another call: that one does it when it is back.</summary>
    private void EndEdit()
    {
        if (telling || edited is not { } ended || ended == active || ended == turned)
            return;

        edited = null;
        Tell(() => parameters!.EndEdit(ended.Id));
    }

    /// <summary>
    /// Everything that may call the host goes through here. The host can run its message loop in there, or close the
    /// editor, so whoever comes back from it looks at what is still true. Until then the panel does not call the host
    /// again: a press or a move that comes in is dropped, and a gesture that ends gets the end of its edit afterwards.
    /// </summary>
    private void Tell(Action action)
    {
        telling = true;
        try
        {
            action();
        }
        finally
        {
            telling = false;
            EndEdit();
        }
    }

    /// <summary>Something in here threw. The panel says so, once: what a timer or a paint does may fail many times a second.</summary>
    private void Note(Exception exception)
    {
        if (fault != null)
            return;

        fault = exception.Message;
        Invalidate();
    }

    private void OnSyncTick(object? sender, EventArgs e) => Poll(Environment.TickCount64);

    /// <summary>What the timer does at <paramref name="now"/>, in milliseconds.</summary>
    internal void Poll(long now)
    {
        try
        {
            FollowValues(now);
        }
        catch (Exception exception)
        {
            Note(exception);
            GiveUpGesture();
        }
    }

    private void FollowValues(long now)
    {
        var freeverb = FreeverbActive;
        if (active?.IsGated(freeverb) == true || turned?.IsGated(freeverb) == true || turned != null && now - turnedAt >= WheelRestMs)
            EndGesture();

        if (!IsHandleCreated)
            return;

        if (IsUserElsewhere() && presetBar?.CloseList() == true)
            Invalidate();

        foreach (var widget in widgets)
        {
            var changed = widget != active && widget.Sync();
            if (widget.Animate(now) || changed)
                InvalidateWidget(widget.HitBounds);
        }

        if (presetBar?.Sync() == true)
        {
            InvalidateWidget(presetBar.NameBounds);
            if (presetBar.OverlayOpen)
                InvalidateWidget(presetBar.ListBounds);
        }

        var drift = DriftActive;
        if (freeverb == lastFreeverbActive && drift == lastDriftActive)
            return;

        lastFreeverbActive = freeverb;
        lastDriftActive = drift;
        Invalidate();
    }

    /// <summary>A mouse button is down that did not go down here, or the host is no longer the program the user is in: what closes a menu.</summary>
    private bool IsUserElsewhere() => MouseButtons != MouseButtons.None && !Capture || hostWasActive && GetActiveWindow() == 0;

    private void InvalidateWidget(RectangleF bounds)
    {
        var region = Rectangle.Ceiling(bounds);
        region.Inflate(2, 2);

        Invalidate(region);
    }

    private Widget? Find(Point point)
    {
        PointF p = point;
        var freeverb = FreeverbActive;
        for (var i = 0; i < widgets.Count; i++)
            if (widgets[i].HitTest(p, freeverb))
                return widgets[i];

        return null;
    }

    /// <summary>
    /// The version the panel shows is its assembly's own, which comes from Directory.Build.props, so the
    /// editor cannot print a number that has drifted from the build it ships in.
    /// </summary>
    private static string ReadVersion()
    {
        var assembly = typeof(ReverbEditorControl).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrEmpty(informational))
            return assembly.GetName().Version?.ToString(3) ?? "0.0.0";

        var plus = informational.IndexOf('+');

        return plus < 0 ? informational : informational[..plus];
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            syncTimer.Dispose();
            background.Dispose();
            foreach (var card in sectionCards)
                card.Path.Dispose();

            theme.Dispose();
        }

        base.Dispose(disposing);
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetActiveWindow();
}
