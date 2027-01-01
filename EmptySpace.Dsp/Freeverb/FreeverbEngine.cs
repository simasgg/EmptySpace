using EmptySpace.Dsp.Shared;

namespace EmptySpace.Dsp.Freeverb;

/// <summary>
/// A stereo algorithmic reverb (Freeverb / Schroeder-Moorer): 8 parallel lowpass-feedback comb
/// filters per channel feeding 4 series all-pass diffusers, driven by a mono-summed, optionally
/// pre-delayed input. The controls and the way out are <see cref="ReverbEngine"/>'s.
/// </summary>
public sealed class FreeverbEngine : ReverbEngine
{
    private const int NumCombs = 8;
    private const int NumAllPasses = 4;

    // Freeverb delay-line tunings in samples at 44.1 kHz; scaled to the real sample rate in Prepare.
    private const double TuningRate = 44100.0;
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
    private const double TailMargin = 1.1;

    private readonly CombFilter[] combL = new CombFilter[NumCombs];
    private readonly CombFilter[] combR = new CombFilter[NumCombs];
    private readonly AllpassFilter[] apL = new AllpassFilter[NumAllPasses];
    private readonly AllpassFilter[] apR = new AllpassFilter[NumAllPasses];

    private Glide feedback, lowFeedback, damp1;
    private float bassGain;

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

        Prepare(TuningRate);
    }

    /// <summary>How long Freeverb rings at these settings, see <see cref="ReverbTail"/>: as long as its longest comb.</summary>
    internal static double DecaySeconds(float size, float bass) => TailMargin * ReverbTail.DecaySeconds((CombTuning[^1] + StereoSpread) / TuningRate, size * ScaleRoom + OffsetRoom, bass);

    public override void Process(float[] left, float[] right, int offset, int count)
    {
        var end = offset + count;
        for (var i = offset; i < end; i++)
        {
            if (Gliding)
                StepGlides();

            var tankIn = PreDelay.Process((left[i] + right[i]) * FixedGain * InputGain.Value);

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

            Output(left, right, i, outL, outR);
        }
    }

    private protected override void SizeTank()
    {
        var bassCoeff = PoleCoeff(BassCrossoverHz);
        for (var c = 0; c < NumCombs; c++)
        {
            var sizeL = Scale(CombTuning[c], TuningRate);
            combL[c].SetSize(sizeL);
            combR[c].SetSize(sizeL + StereoSpread);
            combL[c].BassCutoff = bassCoeff;
            combR[c].BassCutoff = bassCoeff;
        }

        for (var a = 0; a < NumAllPasses; a++)
        {
            var sizeL = Scale(AllPassTuning[a], TuningRate);
            apL[a].SetSize(sizeL);
            apR[a].SetSize(sizeL + StereoSpread);
        }
    }

    private protected override void ClearTank()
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
    }

    private protected override void AimTank()
    {
        feedback.Target = Freeze ? 1f : Size * ScaleRoom + OffsetRoom;
        bassGain = Freeze ? 1f : MathF.Pow(feedback.Target, 1f / DspHelper.BassMultiplier(Bass) - 1f);
        lowFeedback.Target = feedback.Target * bassGain;
        damp1.Target = Freeze ? 0f : Damping * ScaleDamp;
    }

    private protected override void LandTank()
    {
        feedback.Land();
        lowFeedback.Land();
        damp1.Land();
    }

    private protected override bool StepTank(float coeff) => feedback.Step(coeff) | lowFeedback.Step(coeff) | damp1.Step(coeff);

    private protected override void TuneTank()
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

        var allpass = MathF.Min(AllpassFeedback * DiffusionScale.Value, MaxAllpassFeedback);
        for (var a = 0; a < NumAllPasses; a++)
        {
            apL[a].Feedback = allpass;
            apR[a].Feedback = allpass;
        }
    }
}
