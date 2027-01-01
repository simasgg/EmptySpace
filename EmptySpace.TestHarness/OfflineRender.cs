using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Shared;

namespace EmptySpace.TestHarness;

/// <param name="TailSeconds">How long the sound goes on after the input.</param>
/// <param name="IsCut">Whether the reverb was still to be heard at the end.</param>
/// <param name="EndLevel">The loudest of the last quarter of a second, in dB below the loudest of all.</param>
/// <param name="IsFrozen">Whether FREEZE held the sound in the end. It takes two seconds of it first.</param>
internal sealed record RenderResult(WavFile Sound, double TailSeconds, bool IsCut, double EndLevel, bool IsFrozen);

/// <summary>
/// Plays a sound through <see cref="ReverbCore"/> as a host does that exports a song: the settings are there before the first
/// sample, and after the last one it goes on until the reverb has died away.
/// </summary>
internal static class OfflineRender
{
    /// <summary>In seconds, when nobody asked for a length. Under FREEZE the reverb would never end.</summary>
    public const int LongestTail = 60;

    private const int BlockSize = 512;
    private const double QuietSeconds = 0.25;
    private const float QuietLevel = 3.1622777e-5f;   // -90 dB

    public static RenderResult Run(WavFile input, ReadOnlySpan<float> values, double? tailSeconds)
    {
        var core = new ReverbCore();
        core.Prepare(input.SampleRate);
        foreach (var info in ParameterTable.All)
            core.Set(info.Id, values[info.Index]);

        var longest = (int)Math.Min(WavFile.MostFrames, input.Length + (long)Math.Round((tailSeconds ?? LongestTail) * input.SampleRate));
        var left = new float[longest];
        var right = new float[longest];
        input.Left.CopyTo(left, 0);
        input.Right.CopyTo(right, 0);

        // What follows the input is silent until the pre-delay is over, and says nothing about the tail.
        var tailStart = input.Length + (int)(values[(int)ParamId.PreDelay] * input.SampleRate / 1000.0);
        var quiet = (int)(QuietSeconds * input.SampleRate);
        var loudest = 0f;
        var lastSound = -1;
        var end = 0;
        var died = false;
        while (end < longest && !died)
        {
            var count = Math.Min(BlockSize, longest - end);
            Span<float> blockLeft = left.AsSpan(end, count), blockRight = right.AsSpan(end, count);
            core.Process(blockLeft, blockRight, blockLeft, blockRight);
            for (var i = 0; i < count; i++)
            {
                var level = Math.Max(MathF.Abs(blockLeft[i]), MathF.Abs(blockRight[i]));
                loudest = Math.Max(loudest, level);
                if (level > loudest * QuietLevel)
                    lastSound = end + i;
            }

            end += count;
            died = tailSeconds is null && end - Math.Max(lastSound + 1, tailStart) >= quiet;
        }

        var last = 0f;
        for (var i = Math.Max(0, end - quiet); i < end; i++)
            last = Math.Max(last, Math.Max(MathF.Abs(left[i]), MathF.Abs(right[i])));

        var sound = new WavFile { SampleRate = input.SampleRate, Left = left[..end], Right = right[..end] };

        return new RenderResult(sound, (end - input.Length) / (double)input.SampleRate, last > loudest * QuietLevel, 20 * Math.Log10(last / loudest), core.IsFrozen);
    }
}
