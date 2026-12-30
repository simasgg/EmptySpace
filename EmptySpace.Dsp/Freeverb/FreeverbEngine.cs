using EmptySpace.Dsp.Shared;

namespace EmptySpace.Dsp.Freeverb;

/// <summary>
/// A stereo algorithmic reverb (Freeverb / Schroeder-Moorer): 8 parallel lowpass-feedback comb
/// filters per channel feeding 4 series all-pass diffusers, driven by a mono-summed, optionally
/// pre-delayed input. Host-agnostic and allocation-free in <see cref="Process(float[],float[],int,int)"/>
/// - every buffer is allocated in <see cref="Prepare"/>.
///
/// Everything the controls set glides to its target, sample by sample, with a time constant of 20 ms:
/// the gains at the output, and the feedback, the damping and the cuts as well. A step in one of those
/// would be a step in the sound that comes back.
/// </summary>
public sealed class FreeverbEngine : IReverbEngine
{
    private const int NumCombs = 8;
    private const int NumAllPasses = 4;

    // Freeverb delay-line tunings in samples at 44.1 kHz; scaled to the real sample rate in Prepare.
    private static readonly int[] CombTuning = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617];
    private static readonly int[] AllPassTuning = [556, 441, 341, 225];
    private const int StereoSpread = 23;     // right-channel delays are offset by this many samples
    private const float FixedGain = 0.015f;  // input attenuation into the tank
    private const float ScaleRoom = 0.28f;
    private const float OffsetRoom = 0.7f;   // Size 0..1 -> comb feedback 0.70..0.98
    private const float ScaleDamp = 0.4f;
    private const float AllpassFeedback = 0.5f;
    private const float MaxAllpassFeedback = 0.6f;
    private const float BassCrossoverHz = 500f;   // low/mid split for the Bass control
    private const float MaxPreDelayMs = 250f;
    private const float SmoothTimeSeconds = 0.02f;   // parameter glide time constant (~20 ms)
    private const double TailMargin = 1.1;

    private readonly CombFilter[] combL = new CombFilter[NumCombs];
    private readonly CombFilter[] combR = new CombFilter[NumCombs];
    private readonly AllpassFilter[] apL = new AllpassFilter[NumAllPasses];
    private readonly AllpassFilter[] apR = new AllpassFilter[NumAllPasses];

    private readonly PreDelayLine preDelay = new();
    private readonly OnePoleLowpass eqLpL = new(), eqLpR = new();
    private readonly OnePoleHighpass eqHpL = new(), eqHpR = new();

    private double sampleRate = 44100.0;
    private bool prepared;

    private float size = 0.5f;
    private float damping = 0.5f;
    private float bass = 0.5f;
    private float width = 1f;
    private float mix = 0.3f;
    private float preDelayMs;
    private float highCut = 1f;
    private float lowCut;
    private float diffusion = DspHelper.LegacyDiffusion;
    private bool freeze;

    private Glide feedback, lowFeedback, damp1, inputGain, highCutCoeff, lowCutCoeff;
    private Glide dryGain, wetGain, wet1, wet2, diffScale;
    private float bassGain;
    private bool gliding;
    private float smoothCoeff = 0.001f;

    public FreeverbEngine()
    {
        for (var c = 0; c < NumCombs; c++)
        {
            combL[c] = new CombFilter();
            combR[c] = new CombFilter();
        }

        for (var a = 0; a < NumAllPasses; a++)
        {
            apL[a] = new AllpassFilter();
            apR[a] = new AllpassFilter();
        }

        Prepare(44100.0, 512);
    }

    public float Size
    {
        get => size;
        set
        {
            size = Clamp01(value);
            UpdateDerived();
        }
    }

    public float Damping
    {
        get => damping;
        set
        {
            damping = Clamp01(value);
            UpdateDerived();
        }
    }

    public float Bass
    {
        get => bass;
        set
        {
            bass = Clamp01(value);
            UpdateDerived();
        }
    }

    public float Width
    {
        get => width;
        set
        {
            width = Clamp01(value);
            UpdateDerived();
        }
    }

    public float Mix
    {
        get => mix;
        set
        {
            mix = Clamp01(value);
            UpdateDerived();
        }
    }

    public float PreDelayMs
    {
        get => preDelayMs;
        set
        {
            preDelayMs = value < 0f ? 0f : value > MaxPreDelayMs ? MaxPreDelayMs : value;
            UpdateDerived();
        }
    }

    public bool Freeze
    {
        get => freeze;
        set
        {
            freeze = value;
            UpdateDerived();
        }
    }

    public float ModDepth { get; set; } = 0.2f;

    public float ModRate { get; set; } = 0.5f;

    public bool ModDrift { get; set; }

    public float HighCut
    {
        get => highCut;
        set
        {
            highCut = Clamp01(value);
            UpdateDerived();
        }
    }

    public float LowCut
    {
        get => lowCut;
        set
        {
            lowCut = Clamp01(value);
            UpdateDerived();
        }
    }

    public float Diffusion
    {
        get => diffusion;
        set
        {
            diffusion = Clamp01(value);
            UpdateDerived();
        }
    }

    /// <summary>How long Freeverb rings at these settings, see <see cref="ReverbTail"/>: as long as its longest comb.</summary>
    internal static double DecaySeconds(float size, float bass) => TailMargin * ReverbTail.DecaySeconds((CombTuning[^1] + StereoSpread) / 44100.0, size * ScaleRoom + OffsetRoom, bass);

    public void Prepare(double sampleRate, int maxBlockSize)
    {
        this.sampleRate = sampleRate <= 0 ? 44100.0 : sampleRate;

        var bassCoeff = 1f - MathF.Exp(-2f * MathF.PI * BassCrossoverHz / (float)this.sampleRate);
        for (var c = 0; c < NumCombs; c++)
        {
            var sizeL = ScaleTuning(CombTuning[c], this.sampleRate);
            combL[c].SetSize(sizeL);
            combR[c].SetSize(sizeL + StereoSpread);
            combL[c].BassCutoff = bassCoeff;
            combR[c].BassCutoff = bassCoeff;
        }
        for (var a = 0; a < NumAllPasses; a++)
        {
            var sizeL = ScaleTuning(AllPassTuning[a], this.sampleRate);
            apL[a].SetSize(sizeL);
            apR[a].SetSize(sizeL + StereoSpread);
        }

        preDelay.SetSampleRate(this.sampleRate, MaxPreDelayMs, SmoothTimeSeconds);

        smoothCoeff = 1f - MathF.Exp(-1f / (SmoothTimeSeconds * (float)this.sampleRate));

        prepared = true;
        UpdateDerived();
        Reset();
    }

    public void Reset()
    {
        for (var c = 0; c < NumCombs; c++)
        {
            combL[c].Clear();
            combR[c].Clear();
        }

        for (var a = 0; a < NumAllPasses; a++)
        {
            apL[a].Clear();
            apR[a].Clear();
        }
        preDelay.Clear();
        eqLpL.Clear();
        eqLpR.Clear();
        eqHpL.Clear();
        eqHpR.Clear();

        Land();
    }

    /// <summary>Puts every glide on its target and leaves the tail alone.</summary>
    internal void Land()
    {
        preDelay.Land();
        feedback.Land();
        lowFeedback.Land();
        damp1.Land();
        inputGain.Land();
        highCutCoeff.Land();
        lowCutCoeff.Land();
        dryGain.Land();
        wetGain.Land();
        wet1.Land();
        wet2.Land();
        diffScale.Land();
        gliding = false;
        ApplyGlides();
    }

    public void Process(float[] left, float[] right, int count) => Process(left, right, 0, count);

    public void Process(float[] left, float[] right, int offset, int count)
    {
        if (!prepared) return;

        var end = offset + count;
        for (var i = offset; i < end; i++)
        {
            if (gliding)
                StepGlides();

            var inL = left[i];
            var inR = right[i];

            var mono = (inL + inR) * FixedGain * inputGain.Value;
            var tankIn = preDelay.Process(mono);

            float outL = 0f, outR = 0f;
            for (var c = 0; c < NumCombs; c++)
            {
                outL += combL[c].Process(tankIn);
                outR += combR[c].Process(tankIn);
            }

            for (var a = 0; a < NumAllPasses; a++)
            {
                outL = apL[a].Process(outL);
                outR = apR[a].Process(outR);
            }

            var wetL = eqHpL.Process(eqLpL.Process(outL * wet1.Value + outR * wet2.Value));
            var wetR = eqHpR.Process(eqLpR.Process(outR * wet1.Value + outL * wet2.Value));
            left[i] = wetL * wetGain.Value + inL * dryGain.Value;
            right[i] = wetR * wetGain.Value + inR * dryGain.Value;
        }
    }

    private void StepGlides()
    {
        gliding = feedback.Step(smoothCoeff)
            | lowFeedback.Step(smoothCoeff)
            | damp1.Step(smoothCoeff)
            | inputGain.Step(smoothCoeff)
            | highCutCoeff.Step(smoothCoeff)
            | lowCutCoeff.Step(smoothCoeff)
            | dryGain.Step(smoothCoeff)
            | wetGain.Step(smoothCoeff)
            | wet1.Step(smoothCoeff)
            | wet2.Step(smoothCoeff)
            | diffScale.Step(smoothCoeff);

        ApplyGlides();
    }

    private void ApplyGlides()
    {
        var damp2 = 1f - damp1.Value;

        // What glides is the feedback of the lows, and the shelf follows from it, so that they never come back louder.
        var shelf = feedback.AtTarget && lowFeedback.AtTarget ? bassGain : lowFeedback.Value / feedback.Value;
        for (var c = 0; c < NumCombs; c++)
        {
            combL[c].Feedback = feedback.Value;
            combL[c].Damp1 = damp1.Value;
            combL[c].Damp2 = damp2;
            combL[c].BassGain = shelf;
            combR[c].Feedback = feedback.Value;
            combR[c].Damp1 = damp1.Value;
            combR[c].Damp2 = damp2;
            combR[c].BassGain = shelf;
        }

        eqLpL.Coeff = highCutCoeff.Value;
        eqLpR.Coeff = highCutCoeff.Value;
        eqHpL.Coeff = lowCutCoeff.Value;
        eqHpR.Coeff = lowCutCoeff.Value;

        var apFb = AllpassFeedback * diffScale.Value;
        if (apFb > MaxAllpassFeedback)
            apFb = MaxAllpassFeedback;

        for (var a = 0; a < NumAllPasses; a++)
        {
            apL[a].Feedback = apFb;
            apR[a].Feedback = apFb;
        }
    }

    private void UpdateDerived()
    {
        feedback.Target = freeze ? 1f : size * ScaleRoom + OffsetRoom;
        bassGain = freeze ? 1f : MathF.Pow(feedback.Target, 1f / DspHelper.BassMultiplier(bass) - 1f);
        lowFeedback.Target = feedback.Target * bassGain;
        damp1.Target = freeze ? 0f : damping * ScaleDamp;
        inputGain.Target = freeze ? 0f : 1f;
        highCutCoeff.Target = highCut >= 1f ? 1f : 1f - MathF.Exp(-2f * MathF.PI * DspHelper.HighCutHz(highCut) / (float)sampleRate);
        lowCutCoeff.Target = lowCut <= 0f ? 0f : 1f - MathF.Exp(-2f * MathF.PI * DspHelper.LowCutHz(lowCut) / (float)sampleRate);

        diffScale.Target = DspHelper.DiffusionScale(diffusion);

        wet1.Target = width * 0.5f + 0.5f;
        wet2.Target = (1f - width) * 0.5f;

        var angle = mix * (MathF.PI * 0.5f);
        dryGain.Target = MathF.Cos(angle);
        wetGain.Target = MathF.Sin(angle);
        gliding = true;

        preDelay.SetDelaySamples((float)(preDelayMs * sampleRate / 1000.0));
    }

    private static int ScaleTuning(int tuningAt44100, double sampleRate)
    {
        var n = (int)MathF.Round((float)(tuningAt44100 * sampleRate / 44100.0));

        return n < 1 ? 1 : n;
    }

    private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
}
