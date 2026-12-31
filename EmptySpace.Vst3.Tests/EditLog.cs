namespace EmptySpace.Tests;

/// <summary>
/// What a host hears of the panel's edits, in order, and whether it can follow: an edit has one begin and one end, a
/// value comes in between, and nothing comes while the host is still inside another call. The VST2's tests use it as well.
/// </summary>
internal sealed class EditLog
{
    private readonly HashSet<int> open = [];
    private bool inGroup;
    private bool inCall;

    /// <summary>"begin 4", "perform 4", "end 4", "start group", "finish group".</summary>
    public List<string> Calls { get; } = [];

    /// <summary>The value of each "perform", from 0 to 1, in the same order.</summary>
    public List<(int Id, double Value)> Performed { get; } = [];

    /// <summary>What was out of order, with the calls that led to it.</summary>
    public List<string> Faults { get; } = [];

    /// <summary>What the host does inside a call before it comes back, given what is called: "begin", "perform", "end" …</summary>
    public Action<string>? During { get; set; }

    /// <summary>Whether every edit and every group had its end.</summary>
    public bool IsClosed => open.Count == 0 && !inGroup;

    /// <summary>What a whole edit looks like in <see cref="Calls"/>.</summary>
    public static string[] Edit(int id, int performs = 1) => [$"begin {id}", .. Enumerable.Repeat($"perform {id}", performs), $"end {id}"];

    public void Begin(int id) => Hear("begin", $" {id}", open.Add(id));

    public void Perform(int id, double value)
    {
        Performed.Add((id, value));
        Hear("perform", $" {id}", open.Contains(id) && value is >= 0 and <= 1);
    }

    public void End(int id) => Hear("end", $" {id}", open.Remove(id));

    public void StartGroup()
    {
        var inOrder = !inGroup;
        inGroup = true;
        Hear("start group", "", inOrder);
    }

    public void FinishGroup()
    {
        var inOrder = inGroup;
        inGroup = false;
        Hear("finish group", "", inOrder);
    }

    private void Hear(string call, string id, bool inOrder)
    {
        Calls.Add(call + id);
        if (!inOrder || inCall)
            Faults.Add($"{string.Join(", ", Calls.TakeLast(6))}{(inCall ? " (inside another call)" : "")}");

        var outer = inCall;
        inCall = true;
        try
        {
            During?.Invoke(call);
        }
        finally
        {
            inCall = outer;
        }
    }
}
