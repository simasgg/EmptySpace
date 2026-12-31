using System.Drawing.Drawing2D;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Ui;

/// <summary>
/// The PRESET item in the editor's top strip: a dim caption, the current preset name in a field, and
/// ◀ ▶ step arrows at the item's right edge. A click on the name opens an owner-drawn list of the
/// factory voicings (<see cref="ReverbPresets.All"/>) that falls below the strip, or rises above it
/// wherever the strip has room overhead; the arrows step prev/next with wrap. Selecting a row is a UI
/// macro over the existing parameters: every value that changes is written through
/// <see cref="IEditorParameters"/> as an edit of its own, and all of them together are one group, a
/// single step to a host that knows groups. So automation records the moves, and the engines'
/// glide/crossfade machinery keeps the jump click-free. There is no host-facing preset state: the shown
/// name is <b>derived</b> each sync tick by matching the live values against the table (ε 0.0005 in
/// normalized space — Pre-Delay compared /200 — a tenth of what one pixel of a knob is, because a host's
/// normalize round-trip is not bit-exact), so a hand-tweak honestly reads Custom and a reloaded project
/// re-labels itself for free. The overlay is painted last and hit-tested first. Unlike the MOD widgets it
/// never dims — presets are engine-agnostic (selecting one may itself flip Mode).
///
/// The list behaves like a menu: a row is chosen where the button is let go, so a press can slide to
/// another row, or away from the list, which chooses nothing; and any press outside closes the list and
/// does nothing else. The editor closes it, too, when the user has gone elsewhere
/// (<see cref="CloseList"/>).
///
/// The bar owns whole click gestures rather than single presses: WinForms delivers Down(1), Up,
/// Down(2), DoubleClick for a double-click, so once a press here has acted, the rest of that gesture
/// must not reach the panel underneath — otherwise double-clicking a list row resets whichever knob
/// the overlay was covering, corrupting the preset just applied.
/// </summary>
internal sealed class PresetBarWidget
{
    private const string Caption = "PRESET";
    private const float MatchEpsilon = 0.0005f;
    private const float RoundingError = 1e-6f;
    private const float CaptionWidth = 100f;
    private const float ArrowWidth = 22f;
    private const float ArrowGap = 6f;
    private const float RowHeight = 22f;
    private const float RowIndent = 12f;
    private const float OverlayPadding = 4f;
    private const float OverlayWidth = 210f;
    private const float OverlayGap = 2f;
    private const float OverlayRadius = 10f;
    private const float OverlayRuleHeight = 2f;

    private readonly IEditorParameters parameters;
    private readonly PanelMemory memory;

    private RectangleF captionRect;   // empty until the first paint has measured the word
    private int current;
    private int hoverRow = -1;
    private bool gestureOwned;
    private bool choosing;

    public PresetBarWidget(IEditorParameters parameters, PanelMemory memory, RectangleF strip)
    {
        this.parameters = parameters;
        this.memory = memory;

        NextBounds = new RectangleF(strip.Right - ArrowWidth, strip.Top, ArrowWidth, strip.Height);
        PreviousBounds = new RectangleF(strip.Right - 2f * ArrowWidth - ArrowGap, strip.Top, ArrowWidth, strip.Height);
        NameBounds = new RectangleF(strip.Left + CaptionWidth, strip.Top, PreviousBounds.Left - 8f - strip.Left - CaptionWidth, strip.Height);
        captionRect = new RectangleF(strip.Left, strip.Top, 0f, strip.Height);

        var listHeight = ReverbPresets.All.Count * RowHeight + 2f * OverlayPadding;
        var listTop = strip.Top - OverlayGap - listHeight;
        if (listTop < 0f)
            listTop = strip.Bottom + OverlayGap;

        ListBounds = new RectangleF(MathF.Min(strip.Left, strip.Right - OverlayWidth), listTop, OverlayWidth, listHeight);

        current = Derive();
        if (current >= 0)
            memory.LastPreset = current;
    }

    public bool OverlayOpen
    {
        get;
        private set;
    }

    public RectangleF NameBounds { get; }

    public RectangleF PreviousBounds { get; }

    public RectangleF NextBounds { get; }

    public RectangleF ListBounds { get; }

    /// <summary>The name the field shows.</summary>
    public string Label => current >= 0 ? ReverbPresets.All[current].Name : "Custom";

    public bool Sync()
    {
        var derived = Derive();
        if (derived == current)
            return false;

        current = derived;
        if (derived >= 0)
            memory.LastPreset = derived;

        return true;
    }

    /// <summary>The left button went down; true if the press is the bar's.</summary>
    public bool OnPress(PointF point, int clicks)
    {
        var again = clicks > 1 && gestureOwned;
        gestureOwned = true;
        if (OverlayOpen)
        {
            choosing = ListBounds.Contains(point) || again && OpensList(point);   // a double-click on the name leaves the list open
            hoverRow = RowAt(point);
            if (!choosing)
                CloseList();

            return true;
        }

        if (PreviousBounds.Contains(point))
        {
            Step(-1);
            return true;
        }

        if (NextBounds.Contains(point))
        {
            Step(1);
            return true;
        }

        if (again)
            return true;

        if (!OpensList(point))
        {
            gestureOwned = false;
            return false;
        }

        OverlayOpen = true;
        choosing = true;

        return true;
    }

    /// <summary>Another button went down; true if that closed the list.</summary>
    public bool OnOtherPress(PointF point)
    {
        choosing = false;

        return !ListBounds.Contains(point) && CloseList();
    }

    /// <summary>The left button came up; true if that chose a row.</summary>
    public bool OnRelease(PointF point)
    {
        var row = choosing ? RowAt(point) : -1;
        choosing = false;
        if (row < 0 || !CloseList())
            return false;

        Apply(row);

        return true;
    }

    /// <summary>The press is over without a release.</summary>
    public void OnCancel() => choosing = false;

    public bool CloseList()
    {
        if (!OverlayOpen)
            return false;

        OverlayOpen = false;
        choosing = false;
        hoverRow = -1;

        return true;
    }

    public bool OnMove(PointF point)
    {
        if (!OverlayOpen)
            return false;

        var row = RowAt(point);
        if (row == hoverRow)
            return false;

        hoverRow = row;

        return true;
    }

    public void Paint(Graphics g, EditorTheme theme)
    {
        if (captionRect.Width == 0f)
            captionRect.Width = g.MeasureString(Caption, theme.LabelFont, int.MaxValue, theme.BarFormat).Width;

        g.DrawString(Caption, theme.LabelFont, theme.TextDimBrush, new RectangleF(captionRect.Left, captionRect.Top, CaptionWidth, captionRect.Height), theme.BarFormat);

        using (var field = EditorDraw.RoundedRectangle(NameBounds, NameBounds.Height / 2f))
            g.DrawPath(theme.PillPen, field);

        g.DrawString(Label, theme.BarFont, current >= 0 ? theme.ValueBrush : theme.TextDimBrush, NameBounds, theme.CenteredFormat);

        DrawArrow(g, theme, PreviousBounds, -1f);
        DrawArrow(g, theme, NextBounds, 1f);
    }

    public void PaintOverlay(Graphics g, EditorTheme theme)
    {
        if (!OverlayOpen)
            return;

        using var path = EditorDraw.RoundedRectangle(ListBounds, OverlayRadius);
        g.FillPath(theme.CardBrush, path);

        var clip = g.ClipBounds;
        g.SetClip(path, CombineMode.Intersect);
        g.FillRectangle(theme.ValueBrush, ListBounds.Left, ListBounds.Top, ListBounds.Width, OverlayRuleHeight);

        for (var i = 0; i < ReverbPresets.All.Count; i++)
        {
            var row = RowBounds(i);
            if (i == hoverRow)
            {
                using var hover = new SolidBrush(Color.FromArgb(0x30, theme.ValueBrush.Color));
                g.FillRectangle(hover, row);
            }

            var brush = i == current ? theme.ValueBrush : theme.TextBrightBrush;
            g.DrawString(ReverbPresets.All[i].Name, theme.ValueFont, brush, new RectangleF(row.Left + RowIndent, row.Top, row.Width - RowIndent, row.Height), theme.RowFormat);
        }

        g.SetClip(clip);
    }

    /// <summary>Writes the values in which the preset differs from what is set, all in one group. A begin that fails has begun all the same.</summary>
    private void Apply(int index)
    {
        var preset = ReverbPresets.All[index];
        ParamInfo[] changes = [.. ParameterTable.All.Where(info => Distance(info, preset) > RoundingError)];
        if (changes.Length > 0)
        {
            try
            {
                parameters.BeginGroup();
                foreach (var info in changes)
                    Write(info.Id, preset.ValueOf(info.Id));
            }
            finally
            {
                parameters.EndGroup();
            }
        }

        memory.LastPreset = index;
        current = Derive();
    }

    private void Write(ParamId id, float value)
    {
        try
        {
            parameters.BeginEdit(id);
            parameters.Set(id, value);
        }
        finally
        {
            parameters.EndEdit(id);
        }
    }

    private void Step(int direction)
    {
        Sync();   // the host may have moved a value since the last tick
        var count = ReverbPresets.All.Count;
        var anchor = current >= 0 ? current : memory.LastPreset;

        Apply(((anchor + direction) % count + count) % count);
    }

    private int Derive()
    {
        for (var i = 0; i < ReverbPresets.All.Count; i++)
            if (Matches(ReverbPresets.All[i]))
                return i;

        return -1;
    }

    private bool Matches(ReverbPreset preset)
    {
        foreach (var info in ParameterTable.All)
            if (Distance(info, preset) > MatchEpsilon)
                return false;

        return true;
    }

    /// <summary>How far a value is from the preset's, as a part of its range.</summary>
    private float Distance(ParamInfo info, ReverbPreset preset) => MathF.Abs(parameters.Get(info.Id) - preset.ValueOf(info.Id)) / info.Range;

    private bool OpensList(PointF point) => NameBounds.Contains(point) || captionRect.Contains(point);

    private int RowAt(PointF point)
    {
        if (!ListBounds.Contains(point))
            return -1;

        var row = (int)MathF.Floor((point.Y - ListBounds.Top - OverlayPadding) / RowHeight);

        return row >= 0 && row < ReverbPresets.All.Count ? row : -1;
    }

    public RectangleF RowBounds(int index) => new(ListBounds.Left + OverlayPadding, ListBounds.Top + OverlayPadding + index * RowHeight, ListBounds.Width - 2f * OverlayPadding, RowHeight);

    private static void DrawArrow(Graphics g, EditorTheme theme, RectangleF zone, float direction)
    {
        float cx = zone.Left + zone.Width / 2f, cy = zone.Top + zone.Height / 2f;
        PointF[] triangle =
        [
            new(cx - direction * 4f, cy - 6f),
            new(cx - direction * 4f, cy + 6f),
            new(cx + direction * 5f, cy),
        ];

        g.FillPolygon(theme.ValueBrush, triangle);
    }
}
