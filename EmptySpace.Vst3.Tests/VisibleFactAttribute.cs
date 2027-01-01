namespace EmptySpace.Tests;

/// <summary>
/// For what Windows does with a visible window only: a double-click, and the focus. A service has none, and so may a machine
/// that builds on every push: there the test is left out, and says so. The VST2's tests use it as well.
/// </summary>
internal sealed class VisibleFactAttribute : FactAttribute
{
    public const string Reason = "This process runs where no window is visible, as a service does.";

    public VisibleFactAttribute()
    {
        if (!Environment.UserInteractive)
            Skip = Reason;
    }
}

/// <inheritdoc cref="VisibleFactAttribute"/>
internal sealed class VisibleTheoryAttribute : TheoryAttribute
{
    public VisibleTheoryAttribute()
    {
        if (!Environment.UserInteractive)
            Skip = VisibleFactAttribute.Reason;
    }
}
