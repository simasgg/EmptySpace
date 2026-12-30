using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using EmptySpace.Dsp.Freeverb;
using EmptySpace.Dsp.Parameters;
using EmptySpace.Dsp.Plate;

namespace EmptySpace.Dsp.Shared;

/// <summary>
/// The plugin's whole audio path, shared by the VST2 and VST3 wrappers so the two can never drift
/// apart. Both engines (Freeverb and the Dattorro plate) run every block and their outputs are
/// crossfaded by <c>modeMix</c>, which glides ~40 ms when <see cref="ParamId.Mode"/> switches — an
/// engine A/B is click-free and both keep a live tail (a little CPU traded for an instant, seamless
/// switch). Parameters arrive as plain values through <see cref="Set"/> and reach the engines at the
/// start of the next <see cref="Process"/> call, change-detected, so an unchanged value costs nothing.
///
/// <see cref="Bypass"/> is a soft bypass: a ~20 ms glide towards the dry input while the engines keep
/// running, so switching it never clicks and the tail is current when it comes back. At rest it is
/// exact — not bypassed, the processed signal passes untouched; fully bypassed, the input does.
///
/// The first block after a preparation or a reset starts on the values it finds, without a glide.
///
/// FREEZE holds what sounds and lets nothing in. An empty reverb, as in a project that was saved with it on, takes in two
/// seconds of sound first.
///
/// Whatever the host sends, what comes out is finite: a sample that is no number, or far beyond any
/// sound, counts as silence (bypassed as well), a parameter value that is no number is ignored, and
/// if an engine goes bad all the same, the block is silent and both engines start again empty.
///
/// <see cref="Process"/> is allocation-free once <see cref="EnsureCapacity"/> has seen the block size
/// (a larger block than announced grows the scratch once).
/// </summary>
public sealed class ReverbCore
{
    private const float ModeSmoothTimeSeconds = 0.04f;
    private const float BypassSmoothTimeSeconds = 0.02f;
    private const float BypassSnap = 1e-4f;

    // Beyond what any host works with. The buffers grow with both.
    private const float SampleRateLimit = 1e6f;
    private const int BlockSizeLimit = 1 << 20;

    // +60 dBFS: nothing above it is sound, and the feedback would hold it for minutes, NaN for good.
    private const float InputLimit = 1e3f;

    // What builds up most is a constant offset. At the input limit, with the longest decay, it settles at 0.73 million.
    private const float OutputLimit = 1e6f;

    // What an empty reverb takes in before FREEZE holds it, and the level that counts as sound (-80 dBFS).
    private const float FillSeconds = 2f;
    private const float SoundLevel = 1e-4f;

    private readonly FreeverbEngine freeverb = new();
    private readonly PlateReverbEngine plate = new();
    private readonly float[] values = ParameterTable.CreateDefaults();

    private float[] fvL = new float[512], fvR = new float[512];
    private float[] plL = new float[512], plR = new float[512];
    private float[] dryL = new float[512], dryR = new float[512];

    // Engine crossfade: 0 = Freeverb, 1 = Plate. Glides toward the target on a Mode switch.
    private Glide modeMix = new() { Value = 1f, Target = 1f };
    private float modeSmoothCoeff = 0.001f;

    // Bypass blend: 0 = processed, 1 = dry. Glides toward the target and snaps onto it once within
    // -80 dB or once the step no longer moves the float (an exponential glide stalls a few ULPs short
    // of its target, further at higher rates), so both ends are reached exactly at any sample rate.
    private float bypassMix;
    private float bypassTarget;
    private float bypassSmoothCoeff = 0.001f;

    private float lastMix = -1f, lastSize = -1f, lastDamping = -1f, lastBass = -1f, lastWidth = -1f, lastPreDelay = -1f;
    private float lastModDepth = -1f, lastModRate = -1f;
    private float lastHighCut = -1f, lastLowCut = -1f;
    private float lastDiffusion = -1f;
    private bool lastFreeze;
    private bool lastModDrift;

    // The next block is the first one after a preparation or a reset.
    private bool starting = true;

    // The samples of sound that came in since the reverb was last empty. It counts no further than to a full reverb.
    private int heard;
    private int full = (int)(FillSeconds * 44100f);
    private bool filling;

    public bool Bypass
    {
        get => bypassTarget > 0f;
        set => bypassTarget = value ? 1f : 0f;
    }

    public float Get(ParamId id) => values[(int)id];

    /// <summary>A plain value for the next block. One that is no number is ignored: it would get into the engines' feedback.</summary>
    public void Set(ParamId id, float value)
    {
        if (float.IsFinite(value))
            values[(int)id] = value;
    }

    /// <summary>Prepares both engines for a sample rate (off the audio thread; allocates). One that is none changes nothing.</summary>
    public void Prepare(float sampleRate)
    {
        if (!IsSampleRate(sampleRate))
            return;

        freeverb.Prepare(sampleRate, fvL.Length);
        plate.Prepare(sampleRate, plL.Length);
        modeSmoothCoeff = 1f - MathF.Exp(-1f / (ModeSmoothTimeSeconds * sampleRate));
        bypassSmoothCoeff = 1f - MathF.Exp(-1f / (BypassSmoothTimeSeconds * sampleRate));
        full = Math.Max(1, (int)(FillSeconds * sampleRate));
        heard = 0;
        lastMix = -1f;
        starting = true;
    }

    public static bool IsSampleRate(float sampleRate) => sampleRate is > 0f and <= SampleRateLimit;

    /// <summary>Whether a block size a host announces can be meant. A larger block is played all the same.</summary>
    public static bool IsBlockSize(int count) => count is > 0 and <= BlockSizeLimit;

    /// <summary>Empties both engines: the next block starts without a tail, on the values it finds. Allocation-free.</summary>
    public void Reset()
    {
        Empty();
        starting = true;
    }

    /// <summary>Sizes the scratch buffers for blocks of up to <paramref name="count"/> samples (off the audio thread).</summary>
    public void EnsureCapacity(int count)
    {
        if (fvL.Length >= count)
            return;

        fvL = new float[count];
        fvR = new float[count];
        plL = new float[count];
        plR = new float[count];
        dryL = new float[count];
        dryR = new float[count];
    }

    /// <summary>
    /// Renders <c>outLeft.Length</c> samples. The input is copied before anything is written, so the
    /// output may alias it (in-place host buffers).
    /// </summary>
    public void Process(ReadOnlySpan<float> inLeft, ReadOnlySpan<float> inRight, Span<float> outLeft, Span<float> outRight)
    {
        var count = outLeft.Length;
        EnsureCapacity(count);
        ApplyParameters();
        if (starting && count > 0)
            Start();

        var untilFull = count;
        for (var i = 0; i < count; i++)
        {
            float xl = Sane(inLeft[i]), xr = Sane(inRight[i]);
            if (heard < full && MathF.Abs(xl) + MathF.Abs(xr) >= SoundLevel && ++heard == full)
                untilFull = i + 1;

            fvL[i] = xl;
            fvR[i] = xr;
            plL[i] = xl;
            plR[i] = xr;
            dryL[i] = xl;
            dryR[i] = xr;
        }

        var first = filling ? untilFull : count;
        freeverb.Process(fvL, fvR, first);
        plate.Process(plL, plR, first);
        if (first < count)
        {
            Freeze(true);
            freeverb.Process(fvL, fvR, first, count - first);
            plate.Process(plL, plR, first, count - first);
        }

        // Both engines are looked at, not their mix: there, a huge value of the unheard one cancels the other.
        var sane = true;
        for (var i = 0; i < count; i++)
        {
            modeMix.Step(modeSmoothCoeff);
            outLeft[i] = fvL[i] + (plL[i] - fvL[i]) * modeMix.Value;
            outRight[i] = fvR[i] + (plR[i] - fvR[i]) * modeMix.Value;
            sane &= MathF.Abs(fvL[i]) + MathF.Abs(fvR[i]) + MathF.Abs(plL[i]) + MathF.Abs(plR[i]) <= OutputLimit;
        }

        if (!sane)
        {
            outLeft.Clear();
            outRight.Clear();
            Empty();
        }

        if (bypassMix != 0f || bypassTarget != 0f)
            ApplyBypass(outLeft, outRight, count);
    }

    /// <summary>
    /// One channel of a block that could not be rendered: the input as it came, and silence where the host gave none.
    /// It throws nothing, whatever the host left out.
    /// </summary>
    public static void PassInput(ReadOnlySpan<float> input, Span<float> output)
    {
        if (IsMissing(output))
            return;

        if (input.Length < output.Length || IsMissing(input))
        {
            output.Clear();
            return;
        }

        for (var i = 0; i < output.Length; i++)
            output[i] = Sane(input[i]);
    }

    /// <summary>Whether a channel is only a length: some hosts give no memory for a bus that is switched off.</summary>
    private static bool IsMissing(ReadOnlySpan<float> channel) => Unsafe.IsNullRef(in MemoryMarshal.GetReference(channel));

    /// <summary>The sample, or silence for what is no sound. The comparison is false for NaN, too.</summary>
    private static float Sane(float sample) => MathF.Abs(sample) <= InputLimit ? sample : 0f;

    private void Empty()
    {
        freeverb.Reset();
        plate.Reset();
        heard = 0;
    }

    private void Freeze(bool freeze)
    {
        if (freeze == lastFreeze)
            return;

        freeverb.Freeze = freeze;
        plate.Freeze = freeze;
        lastFreeze = freeze;
    }

    /// <summary>
    /// Puts the glides on the values of the first block. A host hands them over only after the preparation: until then
    /// the engines stand on the defaults, or on what the last project left.
    /// </summary>
    private void Start()
    {
        freeverb.Land();
        plate.Land();
        modeMix.Land();
        bypassMix = bypassTarget;
        starting = false;
    }

    private void ApplyBypass(Span<float> outLeft, Span<float> outRight, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var next = bypassMix + (bypassTarget - bypassMix) * bypassSmoothCoeff;
            bypassMix = next == bypassMix || MathF.Abs(bypassTarget - next) < BypassSnap ? bypassTarget : next;

            if (bypassMix >= 1f)
            {
                outLeft[i] = dryL[i];
                outRight[i] = dryR[i];
                continue;
            }

            outLeft[i] += (dryL[i] - outLeft[i]) * bypassMix;
            outRight[i] += (dryR[i] - outRight[i]) * bypassMix;
        }
    }

    private void ApplyParameters()
    {
        var mix = values[(int)ParamId.Mix];
        var size = values[(int)ParamId.Size];
        var damping = values[(int)ParamId.Damping];
        var bass = values[(int)ParamId.Bass];
        var width = values[(int)ParamId.Width];
        var preDelay = values[(int)ParamId.PreDelay];
        var freeze = ParameterTable.SwitchOn(values[(int)ParamId.Freeze]);
        var modDepth = values[(int)ParamId.ModDepth];
        var modRate = values[(int)ParamId.ModRate];
        var highCut = values[(int)ParamId.HighCut];
        var lowCut = values[(int)ParamId.LowCut];
        var diffusion = values[(int)ParamId.Diffusion];
        var modDrift = ParameterTable.SwitchOn(values[(int)ParamId.ModShape]);

        if (mix != lastMix)
        {
            freeverb.Mix = mix;
            plate.Mix = mix;
            lastMix = mix;
        }

        if (size != lastSize)
        {
            freeverb.Size = size;
            plate.Size = size;
            lastSize = size;
        }

        if (damping != lastDamping)
        {
            freeverb.Damping = damping;
            plate.Damping = damping;
            lastDamping = damping;
        }

        if (bass != lastBass)
        {
            freeverb.Bass = bass;
            plate.Bass = bass;
            lastBass = bass;
        }

        if (width != lastWidth)
        {
            freeverb.Width = width;
            plate.Width = width;
            lastWidth = width;
        }

        if (preDelay != lastPreDelay)
        {
            freeverb.PreDelayMs = preDelay;
            plate.PreDelayMs = preDelay;
            lastPreDelay = preDelay;
        }

        // An empty reverb has nothing to hold yet. Frozen, it would let nothing in and stay silent.
        filling = freeze && (heard == 0 || (filling && heard < full));
        Freeze(freeze && !filling);

        if (modDepth != lastModDepth)
        {
            freeverb.ModDepth = modDepth;
            plate.ModDepth = modDepth;
            lastModDepth = modDepth;
        }

        if (modRate != lastModRate)
        {
            freeverb.ModRate = modRate;
            plate.ModRate = modRate;
            lastModRate = modRate;
        }

        if (highCut != lastHighCut)
        {
            freeverb.HighCut = highCut;
            plate.HighCut = highCut;
            lastHighCut = highCut;
        }

        if (lowCut != lastLowCut)
        {
            freeverb.LowCut = lowCut;
            plate.LowCut = lowCut;
            lastLowCut = lowCut;
        }

        if (diffusion != lastDiffusion)
        {
            freeverb.Diffusion = diffusion;
            plate.Diffusion = diffusion;
            lastDiffusion = diffusion;
        }

        if (modDrift != lastModDrift)
        {
            freeverb.ModDrift = modDrift;
            plate.ModDrift = modDrift;
            lastModDrift = modDrift;
        }

        // Mode: 0 = Plate -> crossfade to 1, 1 = Freeverb -> crossfade to 0
        modeMix.Target = ParameterTable.SwitchOn(values[(int)ParamId.Mode]) ? 0f : 1f;
    }
}
