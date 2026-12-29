using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NPlug;
using NPlug.Backend;

namespace EmptySpace.Vst3.Tests;

/// <summary>A host's component handler that records what the controller tells it.</summary>
internal sealed class RecordingHandler : IAudioControllerHandler
{
    public List<string> Calls { get; } = [];

    public List<(int Id, double Value)> Performed { get; } = [];

    public bool IsAdvancedEditSupported => true;

    public bool IsCreateContextMenuSupported => false;

    public bool IsRequestBusActivationSupported => false;

    public bool IsProgressSupported => false;

    public bool IsUnitAndProgramListSupported => false;

    public void BeginEdit(AudioParameterId id) => Calls.Add($"begin {id.Value}");

    public void PerformEdit(AudioParameterId id, double valueNormalized)
    {
        Calls.Add($"perform {id.Value}");
        Performed.Add((id.Value, valueNormalized));
    }

    public void EndEdit(AudioParameterId id) => Calls.Add($"end {id.Value}");

    public void RestartComponent(AudioRestartFlags flags) => Calls.Add($"restart {flags}");

    public void SetDirty(bool state)
    {
    }

    public void RequestOpenEditor(string name)
    {
    }

    public void StartGroupEdit()
    {
    }

    public void FinishGroupEdit()
    {
    }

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
/// flags, channel pointers), so a test can hand the processor exactly what a host does.
/// </summary>
internal sealed unsafe class NativeBus : IDisposable
{
    private readonly byte* bus;
    private readonly float** channels;
    private readonly int channelCount;
    private readonly int frames;

    public NativeBus(int channelCount, int frames)
    {
        this.channelCount = channelCount;
        this.frames = frames;
        bus = (byte*)NativeMemory.AllocZeroed(24);
        channels = (float**)NativeMemory.AllocZeroed((nuint)(channelCount * sizeof(float*)));
        for (var c = 0; c < channelCount; c++)
            channels[c] = (float*)NativeMemory.AllocZeroed((nuint)(frames * sizeof(float)));

        *(int*)bus = channelCount;
        *(float***)(bus + 16) = channels;
    }

    public AudioBusBuffers* Buffers => (AudioBusBuffers*)bus;

    public ulong SilenceFlags
    {
        get => *(ulong*)(bus + 8);
        set => *(ulong*)(bus + 8) = value;
    }

    public Span<float> Channel(int channel) => new(channels[channel], frames);

    /// <summary>What a host does that has no memory for the bus: the channels are there, their pointers are null.</summary>
    public void LeaveOut()
    {
        for (var c = 0; c < channelCount; c++)
        {
            NativeMemory.Free(channels[c]);
            channels[c] = null;
        }
    }

    public void Dispose()
    {
        for (var c = 0; c < channelCount; c++)
            NativeMemory.Free(channels[c]);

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

/// <summary>The controller as a host has it: made by the exported factory and called through its table of functions.</summary>
internal sealed unsafe class NativeController : IDisposable
{
    private static readonly Guid EditController = new("DCD7BBE3-7742-448D-A874-AACC979C759E");

    private readonly void* controller;

    public NativeController()
    {
        var factory = (void*)EmptySpaceFactory.Create().Export();
        var classId = PluginIdentity.ControllerClassId;
        var interfaceId = EditController;
        void* created = null;
        var result = ((delegate* unmanaged[MemberFunction]<void*, Guid*, Guid*, void**, int>)Function(factory, 6))(factory, &classId, &interfaceId, &created);
        Assert.Equal(0, result);
        controller = created;
    }

    /// <summary>IEditController::normalizedParamToPlain.</summary>
    public double ToPlain(int id, double normalized) => ((delegate* unmanaged[MemberFunction]<void*, uint, double, double>)Function(controller, 12))(controller, (uint)id, normalized);

    /// <summary>IEditController::plainParamToNormalized.</summary>
    public double ToNormalized(int id, double plain) => ((delegate* unmanaged[MemberFunction]<void*, uint, double, double>)Function(controller, 13))(controller, (uint)id, plain);

    public void Dispose() => ((delegate* unmanaged[MemberFunction]<void*, uint>)Function(controller, 2))(controller);

    private static void* Function(void* instance, int index) => (*(void***)instance)[index];
}

/// <summary>Runs a piece of UI work on its own STA thread, as a host's UI thread is, and rethrows what it threw.</summary>
internal static class Sta
{
    public static void Run(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
