namespace EmptySpace.Dsp.Shared;

/// <summary>
/// A value on its way to a target, a little less far with every sample. It gets there: where the steps would become too
/// small to be heard, or to move the number at all, it takes the rest at once.
/// </summary>
internal struct Glide
{
    private const float Landed = 1e-5f;

    public float Value;
    public float Target;

    public readonly bool AtTarget => Value == Target;

    /// <summary>Ends the glide.</summary>
    public void Land() => Value = Target;

    /// <summary>One sample further. False when there was nothing left to do.</summary>
    public bool Step(float coeff)
    {
        if (Value == Target)
            return false;

        var next = Value + (Target - Value) * coeff;
        Value = next == Value || MathF.Abs(Target - next) < Landed ? Target : next;

        return true;
    }
}
