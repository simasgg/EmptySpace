using System.Runtime.CompilerServices;
using EmptySpace.Dsp.Parameters;

namespace EmptySpace.Dsp.Shared;

/// <summary>
/// What both engines have in common, so that the plugin can swap them: the thirteen controls, the pre-delay in front of
/// the tank, and the way out behind it, with WIDTH, the two cuts and MIX. The tank is the engine's own.
///
/// A control does the same job in both, but not by the same amount: at the same DECAY the plate rings more than twice as
/// long. Freeverb has nothing to modulate, so <see cref="ModDepth"/>, <see cref="ModRate"/> and <see cref="ModDrift"/> do
/// nothing there. The cuts work on the wet sound alone, and at their ends (1 and 0, the defaults) it passes untouched.
/// <see cref="Diffusion"/> scales the plate's input diffusers and Freeverb's all-passes; its default, 0.75, leaves them
/// exactly as they were before there was a control.
///
/// Whatever a control sets glides there, sample by sample, with a time constant of 20 ms. A step in the loop gain or in a
/// filter would be a step in the sound that comes back, and a frozen tank would repeat it for good.
///
/// <see cref="Process(float[],float[],int,int)"/> runs on the audio thread and allocates nothing: every buffer gets its
/// size in <see cref="Prepare"/>.
/// </summary>
public abstract class ReverbEngine
{
    private const float MaxPreDelayMs = 250f;
    private const float SmoothTimeSeconds = 0.02f;

    // Plain values, by ParamId. ENGINE has its place among them and does nothing.
    private readonly float[] controls = ParameterTable.CreateDefaults();

    private readonly OnePoleLowpass highCutL = new(), highCutR = new();
    private readonly OnePoleHighpass lowCutL = new(), lowCutR = new();

    private Glide highCutCoeff, lowCutCoeff, wet1, wet2, dryGain, wetGain;
    private float smoothCoeff;

    private protected readonly PreDelayLine PreDelay = new();
    private protected Glide InputGain, DiffusionScale;

    private protected double SampleRate { get; private set; }

    /// <summary>Whether anything still glides: then <see cref="StepGlides"/> comes before the next sample.</summary>
    private protected bool Gliding { get; private set; }

    public float Mix
    {
        get => controls[(int)ParamId.Mix];
        set => Set(ParamId.Mix, value);
    }

    public float Size
    {
        get => controls[(int)ParamId.Size];
        set => Set(ParamId.Size, value);
    }

    public float Damping
    {
        get => controls[(int)ParamId.Damping];
        set => Set(ParamId.Damping, value);
    }

    public float Width
    {
        get => controls[(int)ParamId.Width];
        set => Set(ParamId.Width, value);
    }

    public float PreDelayMs
    {
        get => controls[(int)ParamId.PreDelay];
        set => Set(ParamId.PreDelay, value);
    }

    public bool Freeze
    {
        get => ParameterTable.SwitchOn(controls[(int)ParamId.Freeze]);
        set => Set(ParamId.Freeze, value ? 1f : 0f);
    }

    public float Bass
    {
        get => controls[(int)ParamId.Bass];
        set => Set(ParamId.Bass, value);
    }

    public float ModDepth
    {
        get => controls[(int)ParamId.ModDepth];
        set => Set(ParamId.ModDepth, value);
    }

    public float ModRate
    {
        get => controls[(int)ParamId.ModRate];
        set => Set(ParamId.ModRate, value);
    }

    public float HighCut
    {
        get => controls[(int)ParamId.HighCut];
        set => Set(ParamId.HighCut, value);
    }

    public float LowCut
    {
        get => controls[(int)ParamId.LowCut];
        set => Set(ParamId.LowCut, value);
    }

    public float Diffusion
    {
        get => controls[(int)ParamId.Diffusion];
        set => Set(ParamId.Diffusion, value);
    }

    public bool ModDrift
    {
        get => ParameterTable.SwitchOn(controls[(int)ParamId.ModShape]);
        set => Set(ParamId.ModShape, value ? 1f : 0f);
    }

    /// <summary>Turns one control to a plain value, held to its range. What it sets glides there.</summary>
    public void Set(ParamId id, float value)
    {
        controls[(int)id] = Math.Clamp(value, 0f, id == ParamId.PreDelay ? MaxPreDelayMs : 1f);
        Aim();
    }

    /// <summary>Gives every buffer its size for a sample rate and starts empty (off the audio thread; allocates).</summary>
    public void Prepare(double sampleRate)
    {
        SampleRate = sampleRate <= 0 ? 44100.0 : sampleRate;
        smoothCoeff = 1f - MathF.Exp(-1f / (SmoothTimeSeconds * (float)SampleRate));
        PreDelay.SetSampleRate(SampleRate, MaxPreDelayMs, SmoothTimeSeconds);
        SizeTank();
        Aim();
        Reset();
    }

    /// <summary>Empties the engine and puts every glide on its target. Allocation-free.</summary>
    public void Reset()
    {
        PreDelay.Clear();
        highCutL.Clear();
        highCutR.Clear();
        lowCutL.Clear();
        lowCutR.Clear();
        ClearTank();
        Land();
    }

    public void Process(float[] left, float[] right, int count) => Process(left, right, 0, count);

    /// <summary>Puts the reverb in place of the sound in both buffers, from <paramref name="offset"/> on.</summary>
    public abstract void Process(float[] left, float[] right, int offset, int count);

    /// <summary>Puts every glide on its target and leaves the tail alone.</summary>
    internal void Land()
    {
        PreDelay.Land();
        InputGain.Land();
        DiffusionScale.Land();
        highCutCoeff.Land();
        lowCutCoeff.Land();
        wet1.Land();
        wet2.Land();
        dryGain.Land();
        wetGain.Land();
        LandTank();
        Gliding = false;
        Tune();
    }

    private protected void StepGlides()
    {
        Gliding = InputGain.Step(smoothCoeff)
            | DiffusionScale.Step(smoothCoeff)
            | highCutCoeff.Step(smoothCoeff)
            | lowCutCoeff.Step(smoothCoeff)
            | wet1.Step(smoothCoeff)
            | wet2.Step(smoothCoeff)
            | dryGain.Step(smoothCoeff)
            | wetGain.Step(smoothCoeff)
            | StepTank(smoothCoeff);

        Tune();
    }

    /// <summary>What the tank gives, on its way out: WIDTH, the cuts, and MIX with the dry sound that still is in the buffers.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private protected void Output(float[] left, float[] right, int i, float tankL, float tankR)
    {
        float dryL = left[i], dryR = right[i];
        var wetL = lowCutL.Process(highCutL.Process(tankL * wet1.Value + tankR * wet2.Value));
        var wetR = lowCutR.Process(highCutR.Process(tankR * wet1.Value + tankL * wet2.Value));
        left[i] = wetL * wetGain.Value + dryL * dryGain.Value;
        right[i] = wetR * wetGain.Value + dryR * dryGain.Value;
    }

    /// <summary>A delay that is <paramref name="samples"/> long at <paramref name="rate"/>, at the engine's own sample rate.</summary>
    private protected int Scale(int samples, double rate) => Math.Max(1, (int)MathF.Round((float)(samples * SampleRate / rate)));

    /// <summary>The coefficient that a one-pole filter needs for a cutoff.</summary>
    private protected float PoleCoeff(float hz) => 1f - MathF.Exp(-2f * MathF.PI * hz / (float)SampleRate);

    private protected abstract void SizeTank();

    private protected abstract void ClearTank();

    /// <summary>Gives the tank's own glides their targets, from the controls.</summary>
    private protected abstract void AimTank();

    private protected abstract void LandTank();

    /// <summary>The tank's own glides, one sample further. False when none of them was on its way.</summary>
    private protected abstract bool StepTank(float coeff);

    /// <summary>Hands the tank's filters what the glides are at.</summary>
    private protected abstract void TuneTank();

    private void Aim()
    {
        InputGain.Target = Freeze ? 0f : 1f;
        DiffusionScale.Target = DspHelper.DiffusionScale(Diffusion);
        highCutCoeff.Target = HighCut >= 1f ? 1f : PoleCoeff(DspHelper.HighCutHz(HighCut));
        lowCutCoeff.Target = LowCut <= 0f ? 0f : PoleCoeff(DspHelper.LowCutHz(LowCut));
        wet1.Target = Width * 0.5f + 0.5f;
        wet2.Target = (1f - Width) * 0.5f;

        var angle = Mix * (MathF.PI * 0.5f);
        dryGain.Target = MathF.Cos(angle);
        wetGain.Target = MathF.Sin(angle);

        PreDelay.SetDelaySamples((float)(PreDelayMs * SampleRate / 1000.0));
        AimTank();
        Gliding = true;
    }

    private void Tune()
    {
        highCutL.Coeff = highCutCoeff.Value;
        highCutR.Coeff = highCutCoeff.Value;
        lowCutL.Coeff = lowCutCoeff.Value;
        lowCutR.Coeff = lowCutCoeff.Value;
        TuneTank();
    }
}
