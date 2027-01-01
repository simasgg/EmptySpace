using System.Drawing.Drawing2D;

namespace EmptySpace.Ui;

/// <summary>
/// The resources in one section's grey — the arc a knob sweeps, the dot that rides its end, and the rule
/// across the top of the section card. There are only five of these greys in the layout, so
/// <see cref="EditorTheme"/> builds a palette for each once and everything paints straight from it.
/// </summary>
internal sealed class KnobPalette : IDisposable
{
    public const float ArcWidth = 3.6f;

    public const float ArcWidthHeld = 5.4f;

    public KnobPalette(Color tone)
    {
        Arc = Stroke(tone, ArcWidth);
        ArcHeld = Stroke(tone, ArcWidthHeld);
        Marker = new SolidBrush(tone);
    }

    public Pen Arc { get; }

    public Pen ArcHeld { get; }

    public SolidBrush Marker { get; }

    public static Pen Stroke(Color color, float width) => new(color, width)
    {
        StartCap = LineCap.Round,
        EndCap = LineCap.Round
    };

    public void Dispose()
    {
        Arc.Dispose();
        ArcHeld.Dispose();
        Marker.Dispose();
    }
}
