using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using EmptySpace.Tests;
using NPlug;
using NPlug.Backend;

namespace EmptySpace.Vst3.Tests;

/// <summary>A host's component handler that records what the controller tells it.</summary>
internal sealed class RecordingHandler : IAudioControllerHandler
{
    public EditLog Log { get; } = new();

    public List<string> Calls => Log.Calls;

    public List<(int Id, double Value)> Performed => Log.Performed;

    public bool IsAdvancedEditSupported => true;

    public bool IsCreateContextMenuSupported => false;

    public bool IsRequestBusActivationSupported => false;

    public bool IsProgressSupported => false;

    public bool IsUnitAndProgramListSupported => false;

    public void BeginEdit(AudioParameterId id) => Log.Begin(id.Value);

    public void PerformEdit(AudioParameterId id, double valueNormalized) => Log.Perform(id.Value, valueNormalized);

    public void EndEdit(AudioParameterId id) => Log.End(id.Value);

    public void RestartComponent(AudioRestartFlags flags) => Calls.Add($"restart {flags}");

    public void SetDirty(bool state)
    {
    }

    public void RequestOpenEditor(string name)
    {
    }

    public void StartGroupEdit() => Log.StartGroup();

    public void FinishGroupEdit() => Log.FinishGroup();

    public IAudioContextMenu CreateContextMenu(IAudioPluginView plugView, AudioParameterId paramID) => throw new NotSupportedException();

    public void RequestBusActivation(BusMediaType type, BusDirection dir, int index, bool state)
    {
    }

    public AudioProgressId StartProgress(AudioProgressType type, string? optionalDescription) => default;

    public void UpdateProgress(AudioProgressId id, double normValue)
    {
    }

    public void FinishProgress(AudioProgressId id)
    {
    }

    public void NotifyUnitSelection(AudioUnitId unitId)
    {
    }

    public void NotifyProgramListChange(AudioProgramListId listId, int programIndex)
    {
    }
}

/// <summary>
/// One audio bus in native memory, laid out as VST3's AudioBusBuffers (channel count, silence
/// flags, channel pointers), so a test can hand the processor exactly what a host does — also what it
/// leaves out.
/// </summary>
internal sealed unsafe class NativeBus : IDisposable
{
    private readonly byte* bus;
    private readonly float** channels;
    private readonly float*[] memory;
    private readonly int frames;

    public NativeBus(int channelCount, int frames)
    {
        this.frames = frames;
        bus = (byte*)NativeMemory.AllocZeroed(24);
        channels = (float**)NativeMemory.AllocZeroed((nuint)(channelCount * sizeof(float*)));
        memory = new float*[channelCount];
        for (var c = 0; c < channelCount; c++)
            memory[c] = (float*)NativeMemory.AllocZeroed((nuint)(frames * sizeof(float)));

        PutBack();
    }

    public AudioBusBuffers* Buffers => (AudioBusBuffers*)bus;

    /// <summary>What the bus says of itself.</summary>
    public int ChannelCount
    {
        get => *(int*)bus;
        set => *(int*)bus = value;
    }

    public ulong SilenceFlags
    {
        get => *(ulong*)(bus + 8);
        set => *(ulong*)(bus + 8) = value;
    }

    /// <summary>The memory of a channel, whether the plugin is given it or not.</summary>
    public Span<float> Channel(int channel) => new(memory[channel], frames);

    /// <summary>The channel is there, and its pointer is null.</summary>
    public void LeaveOut(int channel) => channels[channel] = null;

    /// <summary>The bus says that it has channels, and gives no list of them.</summary>
    public void LeaveOutTheList() => *(float***)(bus + 16) = null;

    public void PutBack()
    {
        ChannelCount = memory.Length;
        *(float***)(bus + 16) = channels;
        for (var c = 0; c < memory.Length; c++)
            channels[c] = memory[c];
    }

    public void Dispose()
    {
        foreach (var channel in memory)
            NativeMemory.Free(channel);

        NativeMemory.Free(channels);
        NativeMemory.Free(bus);
    }
}

/// <summary>The parameter points of one block as a host hands them over: a queue for each parameter, its points in order.</summary>
internal sealed class ParameterQueues(params (int Id, (int Offset, double Value)[] Points)[] queues) : IAudioParameterChangesBackend, IAudioParameterValueQueueBackend
{
    private int current;

    public AudioParameterChanges Changes => NewChanges(this, 1);

    public int GetParameterCount(in AudioParameterChanges changes) => queues.Length;

    public AudioParameterValueQueue GetParameterData(in AudioParameterChanges changes, int index)
    {
        current = index;

        return NewQueue(this, 1);
    }

    public AudioParameterValueQueue AddParameterData(in AudioParameterChanges changes, AudioParameterId id, out int index) => throw new NotSupportedException();

    public AudioParameterId GetParameterId(in AudioParameterValueQueue queue) => new(queues[current].Id);

    public int GetPointCount(in AudioParameterValueQueue queue) => queues[current].Points.Length;

    public double GetPoint(in AudioParameterValueQueue queue, int index, out int offset)
    {
        (offset, var value) = queues[current].Points[index];

        return value;
    }

    public int AddPoint(in AudioParameterValueQueue queue, int offset, double value) => throw new NotSupportedException();

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern AudioParameterChanges NewChanges(IAudioParameterChangesBackend backend, nint context);

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern AudioParameterValueQueue NewQueue(IAudioParameterValueQueueBackend backend, nint context);
}
