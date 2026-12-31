using EmptySpace.Dsp.Parameters;

namespace EmptySpace.Ui;

/// <summary>
/// Shared gesture plumbing for rotary controls: a vertical drag turns the knob, double-click resets
/// to default, the wheel nudges it (Shift = fine), by a part of a notch too, as touchpads and fine
/// wheels send it. The pointer sweeps 270° clockwise from the 7:30 position; subclasses only paint.
/// </summary>
internal abstract class RotaryWidget(string name, IEditorParameters parameters, ParamId id, RectangleF bounds) : Widget(name, parameters, id, bounds)
{
    protected const float StartAngle = 135f;   // 7:30 o'clock
    protected const float SweepAngle = 270f;   // clockwise to 4:30 o'clock
    private const float DragRange = 200f;      // pixels of travel for a full 0..1 sweep

    private float dragStart;
    private float dragOrigin;
    private float lastDelta;
    private bool wasFine;

    protected float IndicatorAngle => (StartAngle + SweepAngle * Position) * (float)(Math.PI / 180.0);

    public override void OnPress(PointF point)
    {
        dragStart = Position;
        dragOrigin = 0f;
        lastDelta = 0f;
        wasFine = false;
    }

    public override void OnDrag(float deltaY, bool fine)
    {
        // Windows also sends a move when something under the pointer has gone. The place is the same then, but the
        // value worked out from it need not be, to the last bit.
        if (deltaY == lastDelta && fine == wasFine)
            return;

        // Shift changes the speed from here on, not the way already travelled.
        if (fine != wasFine)
        {
            dragStart = Position;
            dragOrigin = lastDelta;
            wasFine = fine;
        }

        lastDelta = deltaY;
        var sensitivity = 1f / DragRange * (fine ? 0.25f : 1f);
        var position = dragStart - (deltaY - dragOrigin) * sensitivity;

        // What goes past an end is not a way to be walked back: the knob turns with the first pixel.
        if (position is < 0f or > 1f)
        {
            position = Math.Clamp(position, 0f, 1f);
            dragStart = position;
            dragOrigin = deltaY;
        }

        SetPosition(position);
    }

    /// <summary>Whether the knob cannot be turned any further.</summary>
    public bool IsAtEnd(bool up) => up ? Position >= 1f : Position <= 0f;

    public void OnWheel(float notches, bool fine) => SetPosition(Position + notches * (fine ? 0.005f : 0.02f));
}
