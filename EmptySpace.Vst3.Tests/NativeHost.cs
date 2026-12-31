using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using NPlug;
using NPlug.Backend;

namespace EmptySpace.Vst3.Tests;

/// <summary>
/// An object of the host as the plugin gets it: a pointer to a table of functions, of which COM's three come first.
/// It counts the references held to it.
/// </summary>
internal abstract unsafe class NativeObject : IDisposable
{
    private readonly GCHandle self;
    private readonly void** memory;

    protected NativeObject(int functions)
    {
        self = GCHandle.Alloc(this);
        memory = (void**)NativeMemory.AllocZeroed((nuint)((2 + functions) * sizeof(void*)));
        memory[0] = memory + 2;
        memory[1] = (void*)GCHandle.ToIntPtr(self);
        Table[0] = (delegate* unmanaged[MemberFunction]<void*, Guid*, void**, int>)&QueryInterface;
        Table[1] = (delegate* unmanaged[MemberFunction]<void*, uint>)&AddRef;
        Table[2] = (delegate* unmanaged[MemberFunction]<void*, uint>)&Release;
    }

    public void* Pointer => memory;

    /// <summary>The host's own one is not counted.</summary>
    public int References { get; private set; }

    protected void** Table => (void**)memory[0];

    public void Dispose()
    {
        NativeMemory.Free(memory);
        self.Free();
    }

    protected static T Of<T>(void* pointer)
        where T : NativeObject => (T)GCHandle.FromIntPtr((nint)((void**)pointer)[1]).Target!;

    /// <summary>What the plugin gets when it asks for another interface.</summary>
    protected virtual NativeObject? Find(Guid interfaceId) => null;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvMemberFunction)])]
    private static int QueryInterface(void* pointer, Guid* interfaceId, void** result)
    {
        var found = Of<NativeObject>(pointer).Find(*interfaceId);
        *result = found == null ? null : found.Pointer;
        if (found == null)
            return NativeInstance.NoInterface;

        found.References++;

        return NativeInstance.Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvMemberFunction)])]
    private static uint AddRef(void* pointer) => (uint)++Of<NativeObject>(pointer).References + 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvMemberFunction)])]
    private static uint Release(void* pointer) => (uint)--Of<NativeObject>(pointer).References + 1;
}

/// <summary>A host's IBStream over bytes in memory. It may hand them over in small pieces, and fail from a place on.</summary>
internal sealed unsafe class NativeStream : NativeObject
{
    private readonly int piece;
    private readonly int failsAt;
    private byte[] data;
    private int position;

    public NativeStream(byte[]? data = null, int position = 0, int piece = int.MaxValue, int failsAt = int.MaxValue)
        : base(7)
    {
        this.data = data ?? [];
        this.position = position;
        this.piece = piece;
        this.failsAt = failsAt;
        Table[3] = (delegate* unmanaged[MemberFunction]<void*, byte*, int, int*, int>)&Read;
        Table[4] = (delegate* unmanaged[MemberFunction]<void*, byte*, int, int*, int>)&Write;
        Table[5] = (delegate* unmanaged[MemberFunction]<void*, long, int, long*, int>)&Seek;
        Table[6] = (delegate* unmanaged[MemberFunction]<void*, long*, int>)&Tell;
    }

    public byte[] Data => data;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvMemberFunction)])]
    private static int Read(void* pointer, byte* buffer, int count, int* done)
    {
        var stream = Of<NativeStream>(pointer);
        var fails = stream.position >= stream.failsAt;
        var bytes = fails ? 0 : Math.Min(Math.Min(count, stream.piece), stream.data.Length - stream.position);
        stream.data.AsSpan(stream.position, bytes).CopyTo(new Span<byte>(buffer, bytes));
        stream.position += bytes;
        if (done != null)
            *done = bytes;

        return fails ? NativeInstance.InternalError : NativeInstance.Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvMemberFunction)])]
    private static int Write(void* pointer, byte* buffer, int count, int* done)
    {
        var stream = Of<NativeStream>(pointer);
        if (stream.data.Length < stream.position + count)
            Array.Resize(ref stream.data, stream.position + count);

        new ReadOnlySpan<byte>(buffer, count).CopyTo(stream.data.AsSpan(stream.position));
        stream.position += count;
        if (done != null)
            *done = count;

        return NativeInstance.Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvMemberFunction)])]
    private static int Seek(void* pointer, long offset, int origin, long* result)
    {
        var stream = Of<NativeStream>(pointer);
        stream.position = (int)Math.Clamp(offset + (origin == 0 ? 0 : origin == 1 ? stream.position : stream.data.Length), 0, stream.data.Length);
        if (result != null)
            *result = stream.position;

        return NativeInstance.Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvMemberFunction)])]
    private static int Tell(void* pointer, long* position)
    {
        *position = Of<NativeStream>(pointer).position;

        return NativeInstance.Ok;
    }
}

/// <summary>A host's IComponentHandler, which keeps what it is told. Not every host has the second one, which knows groups of edits.</summary>
internal sealed unsafe class NativeHandler : NativeObject
{
    private static readonly Guid ComponentHandler2 = new("F040B4B3-A360-45EC-ABCD-C045B4D5A2CC");

    private readonly NativeGroups? groups;

    public NativeHandler(bool knowsGroups = false)
        : base(7)
    {
        groups = knowsGroups ? new NativeGroups(Calls) : null;
        Table[3] = (delegate* unmanaged[MemberFunction]<void*, uint, int>)&BeginEdit;
        Table[4] = (delegate* unmanaged[MemberFunction]<void*, uint, double, int>)&PerformEdit;
        Table[5] = (delegate* unmanaged[MemberFunction]<void*, uint, int>)&EndEdit;
        Table[6] = (delegate* unmanaged[MemberFunction]<void*, int, int>)&RestartComponent;
    }

    public List<string> Calls { get; } = [];

    protected override NativeObject? Find(Guid interfaceId) => interfaceId == ComponentHandler2 ? groups : null;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvMemberFunction)])]
    private static int BeginEdit(void* pointer, uint id) => Keep(pointer, $"begin {id}");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvMemberFunction)])]
    private static int PerformEdit(void* pointer, uint id, double value) => Keep(pointer, FormattableString.Invariant($"perform {id} {value}"));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvMemberFunction)])]
    private static int EndEdit(void* pointer, uint id) => Keep(pointer, $"end {id}");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvMemberFunction)])]
    private static int RestartComponent(void* pointer, int flags) => Keep(pointer, $"restart {flags}");

    private static int Keep(void* pointer, string call)
    {
        Of<NativeHandler>(pointer).Calls.Add(call);

        return NativeInstance.Ok;
    }
}

/// <summary>A host's IComponentHandler2: the start and the end of a group. The memory stays, because NPlug keeps its reference.</summary>
internal sealed unsafe class NativeGroups : NativeObject
{
    private readonly List<string> calls;

    public NativeGroups(List<string> calls)
        : base(7)
    {
        this.calls = calls;
        Table[3] = (delegate* unmanaged[MemberFunction]<void*, byte, int>)&SetDirty;
        Table[4] = (delegate* unmanaged[MemberFunction]<void*, byte*, int>)&RequestOpenEditor;
        Table[5] = (delegate* unmanaged[MemberFunction]<void*, int>)&StartGroupEdit;
        Table[6] = (delegate* unmanaged[MemberFunction]<void*, int>)&FinishGroupEdit;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvMemberFunction)])]
    private static int SetDirty(void* pointer, byte state) => Keep(pointer, $"dirty {state}");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvMemberFunction)])]
    private static int RequestOpenEditor(void* pointer, byte* name) => Keep(pointer, "open editor");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvMemberFunction)])]
    private static int StartGroupEdit(void* pointer) => Keep(pointer, "start group");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvMemberFunction)])]
    private static int FinishGroupEdit(void* pointer) => Keep(pointer, "finish group");

    private static int Keep(void* pointer, string call)
    {
        Of<NativeGroups>(pointer).calls.Add(call);

        return NativeInstance.Ok;
    }
}

/// <summary>An object of the plugin as a host has it, called through its table of functions.</summary>
internal unsafe class NativeInstance(void* instance) : IDisposable
{
    public const int Ok = 0;
    public const int False = 1;
    public const int NoInterface = unchecked((int)0x80004002);
    public const int InternalError = unchecked((int)0x80004005);

    /// <summary>Lets go of it. How many references are left.</summary>
    public uint Release() => ((delegate* unmanaged[MemberFunction]<void*, uint>)Function(2))(instance);

    public void Dispose() => Release();

    protected static void* Create(Guid classId, Guid interfaceId, AudioPluginFactory? from = null)
    {
        var factory = (void*)(from ?? EmptySpaceFactory.Create()).Export();
        void* created = null;
        var result = ((delegate* unmanaged[MemberFunction]<void*, Guid*, Guid*, void**, int>)(*(void***)factory)[6])(factory, &classId, &interfaceId, &created);
        Assert.Equal(Ok, result);

        return created;
    }

    protected void* Instance => instance;

    protected void* Function(int index) => (*(void***)instance)[index];

    protected void* Query(Guid interfaceId)
    {
        void* found = null;
        var result = ((delegate* unmanaged[MemberFunction]<void*, Guid*, void**, int>)Function(0))(instance, &interfaceId, &found);
        Assert.Equal(Ok, result);

        return found;
    }

    protected int Call(int index, NativeStream stream) => ((delegate* unmanaged[MemberFunction]<void*, void*, int>)Function(index))(instance, stream.Pointer);
}

/// <summary>The processor's IComponent.</summary>
internal sealed unsafe class NativeProcessor() : NativeInstance(Create(PluginIdentity.ProcessorClassId, Component))
{
    private static readonly Guid Component = new("E831FF31-F2D5-4301-928E-BBEE25697802");
    private static readonly Guid UnitData = new("6C389611-D391-455D-B870-B83394A0EFDD");

    public int SetState(NativeStream stream) => Call(12, stream);

    public int SetState(byte[] state)
    {
        using var stream = new NativeStream(state);

        return SetState(stream);
    }

    public byte[] GetState()
    {
        using var stream = new NativeStream();
        Assert.Equal(Ok, Call(13, stream));

        return stream.Data;
    }

    /// <summary>IUnitData, the raw numbers of a unit: is it supported, what comes out, what happens to what goes in.</summary>
    public (int Supported, int Get, int Bytes, int Set) RawUnit(int unit, byte[] data)
    {
        using var units = new NativeUnits(Query(UnitData));
        using NativeStream output = new(), input = new(data);

        return (units.Supported(unit), units.Get(unit, output), output.Data.Length, units.Set(unit, input));
    }

    private sealed class NativeUnits(void* instance) : NativeInstance(instance)
    {
        public int Supported(int unit) => ((delegate* unmanaged[MemberFunction]<void*, int, int>)Function(3))(Instance, unit);

        public int Get(int unit, NativeStream stream) => ((delegate* unmanaged[MemberFunction]<void*, int, void*, int>)Function(4))(Instance, unit, stream.Pointer);

        public int Set(int unit, NativeStream stream) => ((delegate* unmanaged[MemberFunction]<void*, int, void*, int>)Function(5))(Instance, unit, stream.Pointer);
    }
}

/// <summary>The controller's IEditController: a new one, or the native side of <paramref name="controller"/>.</summary>
internal sealed unsafe class NativeController(EmptySpaceController? controller = null) : NativeInstance(Create(PluginIdentity.ControllerClassId, EditController, FactoryOf(controller)))
{
    private static readonly Guid EditController = new("DCD7BBE3-7742-448D-A874-AACC979C759E");
    private static readonly Guid UnitInfo = new("3D4BD6B5-913A-4FD2-A886-E768A5EB92C1");

    public int Terminate() => ((delegate* unmanaged[MemberFunction]<void*, int>)Function(4))(Instance);

    public int SetHandler(NativeHandler? handler) => ((delegate* unmanaged[MemberFunction]<void*, void*, int>)Function(16))(Instance, handler == null ? null : handler.Pointer);

    public NativeView CreateView()
    {
        fixed (byte* editor = "editor"u8)
        {
            var view = ((delegate* unmanaged[MemberFunction]<void*, byte*, void*>)Function(17))(Instance, editor);
            Assert.True(view != null);

            return new NativeView(view);
        }
    }

    public int SetComponentState(NativeStream stream) => Call(5, stream);

    public int SetComponentState(byte[] state)
    {
        using var stream = new NativeStream(state);

        return SetComponentState(stream);
    }

    /// <summary>What the host shows, by VST3 ID.</summary>
    public double this[int id]
    {
        get => ((delegate* unmanaged[MemberFunction]<void*, uint, double>)Function(14))(Instance, (uint)id);
        set => Assert.Equal(Ok, ((delegate* unmanaged[MemberFunction]<void*, uint, double, int>)Function(15))(Instance, (uint)id, value));
    }

    /// <summary>IEditController::normalizedParamToPlain.</summary>
    public double ToPlain(int id, double normalized) => ((delegate* unmanaged[MemberFunction]<void*, uint, double, double>)Function(12))(Instance, (uint)id, normalized);

    /// <summary>IEditController::plainParamToNormalized.</summary>
    public double ToNormalized(int id, double plain) => ((delegate* unmanaged[MemberFunction]<void*, uint, double, double>)Function(13))(Instance, (uint)id, plain);

    /// <summary>IUnitInfo::setUnitProgramData, with the raw numbers of a unit.</summary>
    public int SetRawUnit(int unit, byte[] data)
    {
        using var units = new NativeUnits(Query(UnitInfo));
        using var input = new NativeStream(data);

        return units.SetData(unit, input);
    }

    private static AudioPluginFactory? FactoryOf(EmptySpaceController? controller)
    {
        if (controller is null)
            return null;

        var factory = new AudioPluginFactory(new AudioPluginFactoryInfo("Tests", "", ""));
        factory.RegisterPlugin(new AudioControllerClassInfo(PluginIdentity.ControllerClassId, "Tests"), () => controller);

        return factory;
    }

    private sealed class NativeUnits(void* instance) : NativeInstance(instance)
    {
        public int SetData(int unit, NativeStream stream) => ((delegate* unmanaged[MemberFunction]<void*, int, int, void*, int>)Function(14))(Instance, unit, -1, stream.Pointer);
    }
}

/// <summary>The editor's IPlugView.</summary>
internal sealed unsafe class NativeView(void* instance) : NativeInstance(instance)
{
    public bool Supports(string type)
    {
        fixed (byte* name = Encoding.UTF8.GetBytes(type + '\0'))
            return ((delegate* unmanaged[MemberFunction]<void*, byte*, int>)Function(3))(Instance, name) == Ok;
    }

    public int Attached(nint parent, string type)
    {
        fixed (byte* name = Encoding.UTF8.GetBytes(type + '\0'))
            return ((delegate* unmanaged[MemberFunction]<void*, nint, byte*, int>)Function(4))(Instance, parent, name);
    }

    public int Removed() => ((delegate* unmanaged[MemberFunction]<void*, int>)Function(5))(Instance);
}
