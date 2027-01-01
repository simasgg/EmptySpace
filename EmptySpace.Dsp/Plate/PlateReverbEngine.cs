using EmptySpace.Dsp.Shared;

namespace EmptySpace.Dsp.Plate;

/// <summary>
/// A stereo plate reverb after Jon Dattorro's "Effect Design, Part 1" (1997): a mono, pre-delayed,
/// bandwidth-limited input runs through four series diffusers into a figure-8 "tank" — two cross-fed
/// halves, each a modulated all-pass → delay → HF-damping low-pass → all-pass → delay. Stereo L/R
/// are read from a fixed set of taps inside the tank. Delay tunings are Dattorro's (specified at
/// 29761 Hz) scaled to the real sample rate. The controls and the way out are <see cref="ReverbEngine"/>'s.
///
/// Four things are not as the paper has them, and saved projects sound like it. The input is the sum of
/// left and right, not half of it, which makes the plate 6 dB louder. The others are hardly to be heard:
/// the input diffusers and the tank's second all-pass have the signs the paper gives only to the first
/// one, every all-pass is one sample longer, and so is the way from the right half to the left.
///
/// The modulated tank all-passes give the tail its slow movement. <see cref="ReverbEngine.ModDepth"/> and
/// <see cref="ReverbEngine.ModRate"/> set how far it goes and how fast; their defaults, 0.40 ms and
/// 1.00 Hz, are what used to be hard-wired. <see cref="ReverbEngine.ModDrift"/> switches its shape from
/// two sines to a random wander that never repeats (seeded sample-and-hold targets, ramped over one RATE
/// period). Both always run, and a glided blend fades between them, so a switch never steps the tap and
/// the SINE default stays bit-exact. The sines of left and right are not in quadrature, as the paper's
/// are: one is a little faster on purpose, so they drift apart and meet again every 1337 periods.
/// </summary>
public sealed class PlateReverbEngine : ReverbEngine
{
    private const double RefRate = 29761.0;   // Dattorro's reference sample rate

    // Delay-line tunings (samples @ RefRate).
    private static readonly int[] InputDiffusionLen = [142, 107, 379, 277];
    private static readonly float[] InputDiffusionGain = [0.75f, 0.75f, 0.625f, 0.625f];
    private const int TankApf1L = 672, TankDelay1L = 4453, TankApf2L = 1800, TankDelay2L = 3720;
    private const int TankApf1R = 908, TankDelay1R = 4217, TankApf2R = 2656, TankDelay2R = 3163;
    private const float DecayDiffusion1 = 0.70f;
    private const float DecayDiffusion2 = 0.50f;
    private const float MaxInputDiffusionGain = 0.9f;

    // Stereo output taps (samples @ RefRate): r is the right half of the tank and l the left, d1 and d2 its delays, a2 its
    // second all-pass.
    private static readonly int[] OutputTaps =
    [
        266, 2974, 1913, 1996, 1990, 187, 1066,   // left  out: +rd1 +rd1 -ra2 +rd2 -ld1 -la2 -ld2
        353, 3627, 1228, 2673, 2111, 335, 121     // right out: +ld1 +ld1 -la2 +ld2 -rd1 -ra2 -rd2
    ];

    private const float DecayMin = 0.40f, DecayRange = 0.54f;
    private const float TankDampAmount = 0.90f;
    private const float BandwidthDampAmount = 0.35f;
    private const float BassCrossoverHz = 500f;
    private const float DecaysPerHalf = 2f;   // how often the decay is applied on the way through one half of the tank
    private const float WetTrim = 0.6f;

    // Once round the tank is 21589 samples (@ RefRate), and the decay is applied four times on the way. The all-passes hold
    // some low tones for longer than that, by up to 1.43 times in 1500 random settings.
    private const double DecayStageSeconds = 21589 / RefRate / 4;
    private const double TailMargin = 1.5;

    // Distinct L/R xorshift32 seeds decorrelate the DRIFT wander per channel — the drift twin of the
    // sine pair's 6.2800/6.2847 detune. Reseeded in Reset so renders are deterministic.
    private const uint DriftSeedL = 0x9E3779B9u;
    private const uint DriftSeedR = 0x7F4A7C15u;

    private readonly OnePoleLowpass bandwidth = new();
    private readonly PlateAllpass[] inputDiffusers = new PlateAllpass[4];

    private readonly ModulatedAllpass apf1L = new();
    private readonly ModulatedAllpass apf1R = new();
    private readonly PlateDelay delay1L = new(), delay2L = new(), delay1R = new(), delay2R = new();
    private readonly PlateAllpass apf2L = new(), apf2R = new();
    private readonly OnePoleLowpass dampL = new(), dampR = new();
    private readonly LowShelf bassL = new(), bassR = new();

    private readonly int[] tap = new int[14];

    private double excPhase;
    private double excInc;

    private double driftPhase;
    private uint driftRandL, driftRandR;
    private float driftPrevL, driftTargetL, driftPrevR, driftTargetR;

    private Glide decay, lowDecay, bandwidthOpen, tankOpen, excDepth, driftBlend, moving;
    private float bassGain;
    private float restL, restR;

    public PlateReverbEngine()
    {
        for (var i = 0; i < inputDiffusers.Length; i++)
            inputDiffusers[i] = new PlateAllpass();

        Prepare(44100.0);
    }

    /// <summary>How long the plate rings at these settings, see <see cref="ReverbTail"/>.</summary>
    internal static double DecaySeconds(float size, float bass) => TailMargin * ReverbTail.DecaySeconds(DecayStageSeconds, DecayMin + size * DecayRange, bass);

    public override void Process(float[] left, float[] right, int offset, int count)
    {
        var end = offset + count;
        for (var i = offset; i < end; i++)
        {
            if (Gliding)
                StepGlides();

            var pre = bandwidth.Process(PreDelay.Process((left[i] + right[i]) * InputGain.Value));
            var split = inputDiffusers[3].Process(inputDiffusers[2].Process(inputDiffusers[1].Process(inputDiffusers[0].Process(pre))));

            var sineL = 1f + (float)Math.Cos(excPhase * 6.2800);
            var sineR = 1f + (float)Math.Sin(excPhase * 6.2847);
            excPhase += excInc;
            driftPhase += excInc;

            if (driftPhase >= 1.0)
            {
                driftPhase -= 1.0;
                driftPrevL = driftTargetL;
                driftTargetL = NextDriftTarget(ref driftRandL);
                driftPrevR = driftTargetR;
                driftTargetR = NextDriftTarget(ref driftRandR);
            }

            var driftT = (float)driftPhase;

            var driftL = driftPrevL + (driftTargetL - driftPrevL) * driftT;
            var driftR = driftPrevR + (driftTargetR - driftPrevR) * driftT;
            var excL = excDepth.Value * (sineL + driftBlend.Value * (driftL - sineL));
            var excR = excDepth.Value * (sineR + driftBlend.Value * (driftR - sineR));
            if (moving.Value == 1f)
            {
                restL = MathF.Round(excL);
                restR = MathF.Round(excR);
            }
            else
            {
                excL = restL + moving.Value * (excL - restL);
                excR = restR + moving.Value * (excR - restR);
            }

            var aL = apf1L.Process(split + decay.Value * delay2R.Tap(delay2R.Length), excL);
            var lpL = bassL.Process(dampL.Process(delay1L.Process(aL)));
            var a2L = apf2L.Process(decay.Value * lpL);
            delay2L.Process(a2L);

            var aR = apf1R.Process(split + decay.Value * delay2L.Tap(delay2L.Length), excR);
            var lpR = bassR.Process(dampR.Process(delay1R.Process(aR)));
            var a2R = apf2R.Process(decay.Value * lpR);
            delay2R.Process(a2R);

            var lo = delay1R.Tap(tap[0]) + delay1R.Tap(tap[1]) - apf2R.Tap(tap[2]) + delay2R.Tap(tap[3]) - delay1L.Tap(tap[4]) - apf2L.Tap(tap[5]) - delay2L.Tap(tap[6]);
            var ro = delay1L.Tap(tap[7]) + delay1L.Tap(tap[8]) - apf2L.Tap(tap[9]) + delay2L.Tap(tap[10]) - delay1R.Tap(tap[11]) - apf2R.Tap(tap[12]) - delay2R.Tap(tap[13]);

            Output(left, right, i, lo * WetTrim, ro * WetTrim);
        }
    }

    private protected override void SizeTank()
    {
        var maxExcursionSamples = DspHelper.MaxModDepthMs * (float)SampleRate / 1000f;
        var excursion = (int)(2f * maxExcursionSamples) + 2;

        for (var i = 0; i < inputDiffusers.Length; i++)
            inputDiffusers[i].SetSize(Scale(InputDiffusionLen[i], RefRate));

        apf1L.SetSize(Scale(TankApf1L, RefRate), excursion);
        apf1R.SetSize(Scale(TankApf1R, RefRate), excursion);
        apf1L.Gain = DecayDiffusion1;
        apf1R.Gain = DecayDiffusion1;
        apf2L.SetSize(Scale(TankApf2L, RefRate));
        apf2R.SetSize(Scale(TankApf2R, RefRate));
        apf2L.Gain = DecayDiffusion2;
        apf2R.Gain = DecayDiffusion2;

        delay1L.SetSize(Scale(TankDelay1L, RefRate));
        delay2L.SetSize(Scale(TankDelay2L, RefRate));
        delay1R.SetSize(Scale(TankDelay1R, RefRate));
        delay2R.SetSize(Scale(TankDelay2R, RefRate));

        for (var i = 0; i < tap.Length; i++)
            tap[i] = Scale(OutputTaps[i], RefRate);

        var bassCoeff = PoleCoeff(BassCrossoverHz);
        bassL.Cutoff = bassCoeff;
        bassR.Cutoff = bassCoeff;
    }

    private protected override void ClearTank()
    {
        bandwidth.Clear();
        for (var i = 0; i < inputDiffusers.Length; i++)
            inputDiffusers[i].Clear();

        apf1L.Clear();
        apf1R.Clear();
        apf2L.Clear();
        apf2R.Clear();
        delay1L.Clear();
        delay2L.Clear();
        delay1R.Clear();
        delay2R.Clear();
        dampL.Clear();
        dampR.Clear();
        bassL.Clear();
        bassR.Clear();
        excPhase = 0.0;
        restL = 0f;
        restR = 0f;

        driftPhase = 0.0;
        driftRandL = DriftSeedL;
        driftRandR = DriftSeedR;
        driftPrevL = NextDriftTarget(ref driftRandL);
        driftTargetL = NextDriftTarget(ref driftRandL);
        driftPrevR = NextDriftTarget(ref driftRandR);
        driftTargetR = NextDriftTarget(ref driftRandR);
    }

    private protected override void AimTank()
    {
        decay.Target = Freeze ? 1f : DecayMin + Size * DecayRange;
        bassGain = Freeze ? 1f : MathF.Pow(decay.Target, DecaysPerHalf * (1f / DspHelper.BassMultiplier(Bass) - 1f));
        lowDecay.Target = decay.Target * decay.Target * bassGain;
        bandwidthOpen.Target = 1f - Damping * BandwidthDampAmount;
        tankOpen.Target = Freeze ? 1f : 1f - Damping * TankDampAmount;

        excDepth.Target = DspHelper.ModDepthMs(ModDepth) * (float)SampleRate / 1000f;
        driftBlend.Target = ModDrift ? 1f : 0f;

        // Reading between two samples is a low-pass, and what is frozen would go through it for good. So the LFO stops, and
        // each moving tap comes to rest on the nearest whole sample. A longer way would bend the note that is held.
        moving.Target = Freeze ? 0f : 1f;

        // The LFO's speed is the one thing that changes at once: its phase goes on from where it is.
        excInc = Freeze ? 0.0 : DspHelper.ModRateHz(ModRate) / SampleRate;
    }

    private protected override void LandTank()
    {
        decay.Land();
        lowDecay.Land();
        bandwidthOpen.Land();
        tankOpen.Land();
        excDepth.Land();
        driftBlend.Land();
        moving.Land();
    }

    private protected override bool StepTank(float coeff) => decay.Step(coeff)
        | lowDecay.Step(coeff)
        | bandwidthOpen.Step(coeff)
        | tankOpen.Step(coeff)
        | excDepth.Step(coeff)
        | driftBlend.Step(coeff)
        | moving.Step(coeff);

    private protected override void TuneTank()
    {
        bandwidth.Coeff = bandwidthOpen.Value;
        dampL.Coeff = tankOpen.Value;
        dampR.Coeff = tankOpen.Value;

        // What glides is the gain of the lows on their way through one half of the tank, and the shelf follows from it. A
        // shelf that glides by itself would still be high while the decay already is, and a fast automation would make the
        // tail grow.
        var shelf = decay.AtTarget && lowDecay.AtTarget ? bassGain : lowDecay.Value / (decay.Value * decay.Value);
        bassL.Gain = shelf;
        bassR.Gain = shelf;

        for (var i = 0; i < inputDiffusers.Length; i++)
            inputDiffusers[i].Gain = MathF.Min(InputDiffusionGain[i] * DiffusionScale.Value, MaxInputDiffusionGain);
    }

    private static float NextDriftTarget(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;

        return (state >> 8) * (2f / 16777216f);
    }
}
