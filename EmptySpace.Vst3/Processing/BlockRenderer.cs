using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.Vst3.Processing;

/// <summary>
/// The audio thread's work for one host block, kept apart from NPlug's types so it can be driven
/// directly. The processor hands over every parameter point of the block with its sample offset. The
/// points of a parameter are a curve, a straight line from one to the next that begins at the value the
/// last block ended on. The block is cut at the points, and while a value is on its way also every
/// <see cref="StepFrames"/> samples, each piece with the value of its middle; the core glides over
/// these steps. A switch turns at its point. So automation lands on the sample the host placed it and
/// sounds the same in blocks of any size — the core is block-size-invariant, so a cut without a change
/// renders bit-identically to no cut.
///
/// Input is copied before anything is rendered, so in-place host buffers are fine. Everything is
/// preallocated in <see cref="Prepare"/> and steady state allocates nothing; a block larger than
/// announced grows the buffers once.
/// </summary>
internal sealed class BlockRenderer
{
    /// <summary>With the list full, the last point of a parameter makes room for its next one: the curve loses detail, not its end.</summary>
    public const int MaxPoints = 4096;

    private const int StepFrames = 16;
    private const int MinimumFrames = 1024;
    private const int None = -1;
    private const double DefaultSampleRate = 44100.0;

    // The last bit of a 24-bit file, -138 dBFS. The SDK's own limit is -78 dBFS, where a tail can still be heard.
    private const float SilenceLimit = 1.1920929e-7f;
    private const double SilenceSeconds = 0.1;

    private static readonly int Bypass = ParameterTable.Count;

    private readonly ReverbCore core = new();
    private readonly Lane[] lanes = new Lane[ParameterTable.Count + 1];
    private readonly Point[] points = new Point[MaxPoints + ParameterTable.Count + 1];   // every lane has room for one, whatever the others brought
    private readonly int[] quiet = new int[2];
    private float[] inputLeft = new float[MinimumFrames];
    private float[] inputRight = new float[MinimumFrames];
    private float[] outputLeft = new float[MinimumFrames];
    private float[] outputRight = new float[MinimumFrames];
    private int silenceFrames;
    private int pointCount;

    public BlockRenderer()
    {
        foreach (var info in ParameterTable.All)
            lanes[info.Index].Value = info.ToNormalized(info.Default);

        Prepare(DefaultSampleRate, MinimumFrames);
    }

    public double SampleRate { get; private set; }

    public int PendingPointCount => pointCount;

    /// <summary>VST3's setupProcessing: processing is stopped, so this may allocate. A sample rate that is none leaves the present one.</summary>
    public void Prepare(double sampleRate, int maxFrames)
    {
        if (ReverbCore.IsSampleRate((float)sampleRate))
            SampleRate = sampleRate;

        silenceFrames = (int)(SilenceSeconds * SampleRate);
        var frames = ReverbCore.IsBlockSize(maxFrames) ? Math.Max(maxFrames, MinimumFrames) : MinimumFrames;
        EnsureCapacity(frames);
        core.EnsureCapacity(frames);
        core.Prepare((float)SampleRate);
        Clear();
        Array.Fill(quiet, silenceFrames);
    }

    /// <summary>A value at the start of the block (the host's latest, or a restored state).</summary>
    public void Set(ParamId id, double normalized)
    {
        lanes[(int)id].Value = normalized;
        Apply((int)id, normalized);
    }

    public void SetBypass(bool bypass) => core.Bypass = bypass;

    /// <summary>A point of the block. Those of one parameter come in their order: one that lies before the last is taken where that one is.</summary>
    public void AddPoint(int offset, int vst3Id, double normalized)
    {
        var index = PluginIdentity.TryGetParamId(vst3Id, out var id) ? (int)id : vst3Id == PluginIdentity.BypassId ? Bypass : None;
        if (index == None)
            return;

        ref var lane = ref lanes[index];
        var point = new Point { Offset = offset, Value = normalized, Next = None };
        if (lane.Last == None)
        {
            lane.Next = pointCount;
        }
        else
        {
            ref var last = ref points[lane.Last];
            if (pointCount >= MaxPoints)
            {
                last = point;
                return;
            }

            last.Next = pointCount;
        }

        lane.Last = pointCount;
        points[pointCount++] = point;
    }

    /// <summary>A block without audio (VST3's parameter flush, or no output bus): every parameter goes to its last point.</summary>
    public void Flush()
    {
        Advance(0, 0);
        Clear();
    }

    /// <summary>
    /// Renders <paramref name="count"/> frames, and returns the silence flags of the bus. An empty input channel
    /// is silence. An empty output channel is left out, and the other then gets the mean of both, as on a mono track.
    /// </summary>
    public ulong Render(ReadOnlySpan<float> inLeft, ReadOnlySpan<float> inRight, Span<float> outLeft, Span<float> outRight, int count)
    {
        EnsureCapacity(count);
        Copy(inLeft, inputLeft.AsSpan(0, count));
        Copy(inRight, inputRight.AsSpan(0, count));
        for (var at = 0; at < count;)
        {
            var length = Advance(at, count) - at;
            core.Process(inputLeft.AsSpan(at, length), inputRight.AsSpan(at, length), outputLeft.AsSpan(at, length), outputRight.AsSpan(at, length));
            at += length;
        }

        Advance(count, count);
        Clear();

        return Write(outLeft, outRight, count);
    }

    /// <summary>A block that could not be rendered: its input goes out instead, by the same rules.</summary>
    public ulong PassInput(ReadOnlySpan<float> inLeft, ReadOnlySpan<float> inRight, Span<float> outLeft, Span<float> outRight, int count)
    {
        EnsureCapacity(count);
        ReverbCore.PassInput(inLeft, outputLeft.AsSpan(0, count));
        ReverbCore.PassInput(inRight, outputRight.AsSpan(0, count));

        return Write(outLeft, outRight, count);
    }

    /// <summary>After a stop, or an exception in a block: an empty core, and no points left for the next block.</summary>
    public void Reset()
    {
        Clear();
        core.Reset();
        Array.Fill(quiet, silenceFrames);
    }

    /// <summary>
    /// Takes the points that lie at <paramref name="at"/>, hands the core the values from there to the next cut, and returns
    /// where that is.
    /// </summary>
    private int Advance(int at, int count)
    {
        var end = count;
        for (var i = 0; i < lanes.Length; i++)
        {
            ref var lane = ref lanes[i];
            while (lane.Next != None && Math.Min(points[lane.Next].Offset, count) <= at)
            {
                lane.At = at;
                lane.Value = points[lane.Next].Value;
                lane.Next = points[lane.Next].Next;
            }

            if (lane.Next != None)
                end = Math.Min(end, IsMoving(i) ? Math.Min(points[lane.Next].Offset, at + StepFrames) : points[lane.Next].Offset);
        }

        var middle = (at + end - 1) * 0.5;
        for (var i = 0; i < lanes.Length; i++)
        {
            ref var lane = ref lanes[i];
            if (lane.Last != None)
                Apply(i, IsMoving(i) ? lane.Value + (points[lane.Next].Value - lane.Value) * (middle - lane.At) / (points[lane.Next].Offset - lane.At) : lane.Value);
        }

        return end;
    }

    /// <summary>Whether a value is on its way to another. A switch waits for its point.</summary>
    private bool IsMoving(int index) => index != Bypass && ParameterTable.All[index].Kind == ParamKind.Continuous && lanes[index].Next != None && points[lanes[index].Next].Value != lanes[index].Value;

    private void Apply(int index, double normalized)
    {
        if (index == Bypass)
            core.Bypass = ParameterTable.SwitchOn((float)normalized);
        else
            core.Set((ParamId)index, ParameterTable.All[index].FromNormalized((float)normalized));
    }

    private void Clear()
    {
        pointCount = 0;
        for (var i = 0; i < lanes.Length; i++)
        {
            lanes[i].Next = None;
            lanes[i].Last = None;
            lanes[i].At = -1;   // the end of the block before
        }
    }

    private ulong Write(Span<float> outLeft, Span<float> outRight, int count)
    {
        ReadOnlySpan<float> left = outputLeft.AsSpan(0, count), right = outputRight.AsSpan(0, count);
        if (!outLeft.IsEmpty && !outRight.IsEmpty)
        {
            left.CopyTo(outLeft);
            right.CopyTo(outRight);
        }
        else
        {
            var single = outLeft.IsEmpty ? outRight : outLeft;
            for (var i = 0; i < single.Length; i++)
                single[i] = (left[i] + right[i]) * 0.5f;
        }

        return (IsSilent(outLeft, ref quiet[0]) ? 1UL : 0UL) | (IsSilent(outRight, ref quiet[1]) ? 2UL : 0UL);
    }

    /// <summary>
    /// Whether a channel is silence, which it then is exactly: it has been below the limit for a while, longer than between two
    /// waves of a tail. A sample that is no number is not below it, and a channel that is not there is not silent.
    /// </summary>
    private bool IsSilent(Span<float> channel, ref int quietFrames)
    {
        if (channel.IsEmpty)
            return false;

        var loud = channel.Length - 1;
        while (loud >= 0 && MathF.Abs(channel[loud]) <= SilenceLimit)
            loud--;

        quietFrames = Math.Min(loud < 0 ? quietFrames + channel.Length : channel.Length - 1 - loud, silenceFrames);
        if (loud >= 0 || quietFrames < silenceFrames)
            return false;

        channel.Clear();

        return true;
    }

    private static void Copy(ReadOnlySpan<float> channel, Span<float> input)
    {
        if (channel.IsEmpty)
            input.Clear();
        else
            channel.CopyTo(input);
    }

    private void EnsureCapacity(int frames)
    {
        if (outputLeft.Length >= frames)
            return;

        inputLeft = new float[frames];
        inputRight = new float[frames];
        outputLeft = new float[frames];
        outputRight = new float[frames];
    }

    /// <summary>One point of a curve, and the place of the next one in the list.</summary>
    private struct Point
    {
        public int Offset;
        public double Value;
        public int Next;
    }

    /// <summary>The curve of a parameter in this block: its first point that is not reached yet and its last one, and where it was when it last had a value of its own.</summary>
    private struct Lane
    {
        public int Next;
        public int Last;
        public double At;
        public double Value;
    }
}
