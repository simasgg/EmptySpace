namespace EmptySpace.TestHarness;

internal static class SignalGen
{
    private const int SampleRate = 44100;

    /// <summary>
    /// Two seconds of dry sound that make a reverb tail easy to hear and to measure: a click on both sides, one on the left, one
    /// on the right, and a short tone, a third higher on the right. A fault that mixes up the sides shows.
    /// </summary>
    public static WavFile TestSignal()
    {
        var left = new float[2 * SampleRate];
        var right = new float[2 * SampleRate];
        left[At(0.10)] = 0.8f;
        right[At(0.10)] = 0.8f;
        left[At(0.55)] = 0.8f;
        right[At(1.05)] = 0.8f;

        var start = At(1.35);
        var length = At(0.20);
        for (var i = 0; i < length; i++)
        {
            var level = 0.6f * MathF.Exp(-3f * i / length);
            left[start + i] = level * MathF.Sin(2f * MathF.PI * 440f * i / SampleRate);
            right[start + i] = level * MathF.Sin(2f * MathF.PI * 550f * i / SampleRate);
        }

        return new WavFile { SampleRate = SampleRate, Left = left, Right = right };
    }

    private static int At(double seconds) => (int)(seconds * SampleRate);
}
