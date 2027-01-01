<#
.SYNOPSIS
    Loads the built (or installed) plugins the way a native host does, without a DAW, and says whether
    they work: the VST2 through its bridge, the VST3 through NPlug's proxy and Steinberg's validator.

.DESCRIPTION
    First the files: one that is missing from the plugin's folder is a failure, named, before anything
    is loaded. -Exact makes a failure of one that does not belong there, too.

    VST2 (a .dll): LoadLibraryEx on the native bridge -> VSTPluginMain with a host's callback -> the
    'VstP' magic and all 14 parameters.

    VST3 (a .vst3 bundle folder, or the file in it): Steinberg's own validator (the VST3 SDK's
    conformance suite, as NPlug.Validator ships it in nplug_validator.dll) loads NPlug's proxy, lets it
    boot .NET and runs every test against the module. -Extensive runs its long suite too. The full
    report goes to -ReportFolder (%TEMP% by default).

    Then both play a quarter of a second of noise, have to leave a tail, and open their panel in a
    window outside the desktop. A plugin that is not EmptySpace only has to load.

    Every plugin gets a fresh process of **Windows PowerShell 5.1**, which is a .NET *Framework*
    program: CoreCLR is not in it yet, so the plugins' own loaders (VST.NET's ijwhost, NPlug's hostfxr
    proxy) have to find the runtime and boot it, exactly as FL Studio makes them. With -SameProcess the
    listed plugins load one after the other into one process, in the order given - the coexistence check
    for a DAW with both formats (or another .NET plugin, such as Noumenon) open at once. Two VST.NET
    bridges in one process deadlock (a VST.NET limitation), so such a list holds at most one VST2 .dll.

    Nothing waits for a click: VST.NET shows an error in a box, which ends the test with its text, and
    after -TimeLimit seconds a process that does not answer is stopped.

    Both loaders find the runtime through DOTNET_ROOT or the machine-wide install registered in
    HKLM\SOFTWARE\dotnet. On a machine with only a user-local SDK (%USERPROFILE%\.dotnet) the script
    sets DOTNET_ROOT to it for this process and says so: a DAW would need the .NET 10 Desktop
    Runtime installed.

    Exit code 0 when every plugin passed, otherwise 1.

.EXAMPLE
    .\tools\Test-PluginLoad.ps1                                    # the Release VST2 deploy folder and VST3 bundle
    .\tools\Test-PluginLoad.ps1 -Configuration Debug
    .\tools\Test-PluginLoad.ps1 -Dll "C:\Program Files\Common Files\VST2\EmptySpace\EmptySpace.Plugin.dll"
    .\tools\Test-PluginLoad.ps1 -Dll "C:\Program Files\Common Files\VST3\EmptySpace.vst3" -Extensive
    .\tools\Test-PluginLoad.ps1 -SameProcess                        # both formats in one process
#>
[CmdletBinding()]
param(
    [Alias('Plugin')]
    [string[]]$Dll,
    [string]$Configuration = 'Release',
    [string]$Validator,
    [switch]$Extensive,
    [switch]$SameProcess,
    [switch]$Exact,
    [string]$ReportFolder = $env:TEMP,
    [int]$TimeLimit = 60,
    [switch]$InThisProcess    # how the script starts itself
)

$ErrorActionPreference = 'Stop'

# What belongs to a plugin of this version. VST.NET puts up a box where one is missing, or the plugin plays on without it.
$vst3Files = 'EmptySpace.vst3', 'EmptySpace.dll', 'EmptySpace.deps.json', 'EmptySpace.runtimeconfig.json', 'EmptySpace.Dsp.dll', 'EmptySpace.Ui.dll', 'NPlug.dll'
$vst2Files = @('EmptySpace.Plugin.dll', 'EmptySpace.Plugin.net.vst2', 'EmptySpace.Plugin.runtimeconfig.json', 'EmptySpace.Dsp.dll', 'EmptySpace.Ui.dll', 'Ijwhost.dll', 'Jacobi.Vst.Core.dll', 'Jacobi.Vst.Plugin.Framework.dll') +
    @('Configuration', 'Configuration.Abstractions', 'Configuration.FileExtensions', 'Configuration.Json', 'DependencyInjection', 'DependencyInjection.Abstractions', 'FileProviders.Abstractions',
      'FileProviders.Physical', 'FileSystemGlobbing', 'Logging', 'Logging.Abstractions', 'Options', 'Primitives' | ForEach-Object { "Microsoft.Extensions.$_.dll" })

# A path as it was typed: from where PowerShell stands, with its brackets and without wildcards.
function Resolve-Literal([string]$path)
{
    return $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($path)
}

function Test-IsVst3([string]$path)
{
    return $path.EndsWith('.vst3', [StringComparison]::OrdinalIgnoreCase)
}

# The file a host loads: in a VST3 bundle it lies two folders down and is called like the bundle.
function Get-ModuleFile([string]$path)
{
    if (Test-Path -LiteralPath $path -PathType Container)
    {
        return Join-Path $path "Contents\x86_64-win\$([IO.Path]::GetFileName($path))"
    }
    return $path
}

if (-not $Dll)
{
    $Dll = @(
        (Join-Path $PSScriptRoot "..\EmptySpace.Vst2\bin\x64\$Configuration\net10.0-windows\deploy\EmptySpace.Plugin.dll"),
        (Join-Path $PSScriptRoot "..\EmptySpace.Vst3\bin\x64\$Configuration\net10.0-windows\deploy\EmptySpace.vst3")
    )
}
# A list for one process comes as one argument, joined by the one character no path can have.
$Dll = @($Dll | ForEach-Object { $_ -split '\|' } | Where-Object { $_ } | ForEach-Object { (Resolve-Literal $_).TrimEnd('\', '/') })
foreach ($path in $Dll)
{
    if (-not (Test-Path -LiteralPath $path))
    {
        throw "Plugin not found: $path"
    }
}
$ReportFolder = Resolve-Literal $ReportFolder
[IO.Directory]::CreateDirectory($ReportFolder) | Out-Null

# --- the runtime the loaders will look for ------------------------------------------------------

$machineWide = $false
try
{
    $location = (Get-ItemProperty 'HKLM:\SOFTWARE\dotnet\Setup\InstalledVersions\x64' -ErrorAction Stop).InstallLocation
    if ($location -and (Test-Path -LiteralPath (Join-Path $location 'host\fxr')))
    {
        $machineWide = $true
    }
}
catch
{
}
if (-not $machineWide -and (Test-Path -LiteralPath (Join-Path $env:ProgramFiles 'dotnet\host\fxr')))
{
    $machineWide = $true
}
if (-not $machineWide -and -not $env:DOTNET_ROOT)
{
    $userLocal = Join-Path $env:USERPROFILE '.dotnet'
    if (Test-Path -LiteralPath (Join-Path $userLocal 'host\fxr'))
    {
        $env:DOTNET_ROOT = $userLocal
        Write-Warning "No machine-wide .NET runtime is registered. Using DOTNET_ROOT=$userLocal for this process only; a DAW needs the .NET 10 Desktop Runtime (x64) installed."
    }
}

# --- one fresh Windows PowerShell 5.1 process per plugin (or per same-process list) -------------

# As a Windows program reads its command line: a backslash before the closing quote has to be doubled.
function ConvertTo-Argument([string]$value)
{
    return '"' + ($value -replace '(\\+)$', '$1$1') + '"'
}

if (-not $InThisProcess)
{
    # To a 32-bit program Windows shows the 32-bit PowerShell under System32's name, and that cannot load a 64-bit plugin.
    $system = if ([Environment]::Is64BitProcess) { 'System32' } else { 'Sysnative' }
    $options = @('-Configuration', $Configuration, '-ReportFolder', $ReportFolder)
    if ($Validator)
    {
        $options += '-Validator', (Resolve-Literal $Validator)
    }
    $switches = @('-InThisProcess') + $(if ($Extensive) { '-Extensive' }) + $(if ($Exact) { '-Exact' })
    if ($Extensive -and -not $PSBoundParameters.ContainsKey('TimeLimit'))
    {
        $TimeLimit = 600
    }

    $allPassed = $true
    $groups = if ($SameProcess) { , ($Dll -join '|') } else { $Dll }
    foreach ($group in $groups)
    {
        Write-Host ''
        Write-Host "=== $(($group -split '\|' | ForEach-Object { [IO.Path]::GetFileName($_) }) -join ' + ') (fresh Windows PowerShell 5.1 process) ===" -ForegroundColor Cyan
        $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath, '-Dll', $group) + $options | ForEach-Object { ConvertTo-Argument $_ }
        $process = Start-Process "$env:WINDIR\$system\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList (($arguments + $switches) -join ' ') -NoNewWindow -PassThru
        $null = $process.Handle    # or the exit code is lost
        if (-not $process.WaitForExit($TimeLimit * 1000))
        {
            $process.Kill()
            Write-Host "FAIL - no answer in $TimeLimit s, stopped." -ForegroundColor Red
            $allPassed = $false
        }
        elseif ($process.ExitCode -ne 0)
        {
            if ($process.ExitCode -ne 1)
            {
                Write-Host ('FAIL - it brought the process down (0x{0:X8}).' -f $process.ExitCode) -ForegroundColor Red
            }
            $allPassed = $false
        }
    }
    Write-Host ''
    if (-not $allPassed)
    {
        Write-Host 'FAIL - at least one plugin does not work; see above.' -ForegroundColor Red
        exit 1
    }
    Write-Host "PASS - every plugin works$(if ($SameProcess) { ' (all in one process)' } else { ' (each in its own process)' })." -ForegroundColor Green
    exit 0
}
if (-not [Environment]::Is64BitProcess)
{
    throw 'The plugins are 64-bit; this PowerShell is not.'
}

# --- in this process: a minimal host for both formats (C# 5 for the .NET Framework compiler) ----

$source = @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public static class Native
{
    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadLibraryExW(string path, IntPtr reserved, uint flags);
    [DllImport("kernel32", CharSet = CharSet.Ansi)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);

    public static IntPtr Load(string path)
    {
        IntPtr module = LoadLibraryExW(path, IntPtr.Zero, 0x00000008 /* LOAD_WITH_ALTERED_SEARCH_PATH */);
        if (module == IntPtr.Zero) throw new Exception("Windows does not load " + Path.GetFileName(path) + ", error " + Marshal.GetLastWin32Error());
        return module;
    }

    public static T Export<T>(IntPtr module, string name) where T : class
    {
        IntPtr address = GetProcAddress(module, name);
        if (address == IntPtr.Zero) throw new Exception("there is no " + name + " in the module");
        return Function<T>(address);
    }

    public static T Function<T>(IntPtr address) where T : class
    {
        return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
    }
}

// VST.NET shows an exception in a box and waits for a click. This ends the process instead, with what the box says.
public static class ErrorBox
{
    private delegate bool Visit(IntPtr window, IntPtr argument);
    [DllImport("user32")]
    private static extern bool EnumWindows(Visit visit, IntPtr argument);
    [DllImport("user32")]
    private static extern bool EnumChildWindows(IntPtr parent, Visit visit, IntPtr argument);
    [DllImport("user32")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr window, StringBuilder text, int capacity);
    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr window, StringBuilder text, int capacity);
    [DllImport("kernel32")]
    private static extern uint GetCurrentProcessId();
    [DllImport("kernel32")]
    private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32")]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);

    public static void Watch()
    {
        Thread watch = new Thread(delegate()
        {
            while (true)
            {
                Thread.Sleep(200);
                EnumWindows(Look, IntPtr.Zero);
            }
        });
        watch.IsBackground = true;
        watch.Start();
    }

    private static bool Look(IntPtr window, IntPtr argument)
    {
        uint process;
        GetWindowThreadProcessId(window, out process);
        StringBuilder name = new StringBuilder(64);
        GetClassNameW(window, name, name.Capacity);
        if (process != GetCurrentProcessId() || name.ToString() != "#32770") return true;

        List<string> texts = new List<string>();
        EnumChildWindows(window, delegate(IntPtr child, IntPtr unused)
        {
            StringBuilder text = new StringBuilder(2000);
            GetWindowTextW(child, text, text.Capacity);
            if (text.Length > 20) texts.Add(text.ToString());   // not the button's
            return true;
        }, IntPtr.Zero);
        Console.WriteLine("FAIL - it shows an error in a box: " + string.Join(" ", texts.ToArray()));
        Console.Out.Flush();
        TerminateProcess(GetCurrentProcess(), 1);
        return false;
    }
}

// What a host does with a plugin of either format.
public static class Host
{
    public const int Block = 512, Rate = 48000;

    [DllImport("user32")]
    private static extern IntPtr GetWindow(IntPtr window, uint which);
    [DllImport("user32")]
    private static extern bool GetWindowRect(IntPtr window, out Rectangle leftTopRightBottom);

    private sealed class Window : Form
    {
        protected override bool ShowWithoutActivation { get { return true; } }
    }

    // Noise for a quarter of a second, and a quarter after its end a reverb still has to sound. process gets the channels in and out.
    public static string Play(Action<IntPtr, IntPtr> process)
    {
        IntPtr inputs = Channels(), outputs = Channels();
        float[] samples = new float[Block];
        Random random = new Random(1);
        double tail = 0;
        for (int start = 0; start < Rate * 3 / 4; start += Block)
        {
            for (int channel = 0; channel < 2; channel++)
            {
                for (int i = 0; i < Block; i++) samples[i] = start < Rate / 4 ? (float)random.NextDouble() - 0.5f : 0f;
                Marshal.Copy(samples, 0, Marshal.ReadIntPtr(inputs, channel * 8), Block);
            }
            process(inputs, outputs);
            for (int channel = 0; channel < 2; channel++)
            {
                Marshal.Copy(Marshal.ReadIntPtr(outputs, channel * 8), samples, 0, Block);
                foreach (float sample in samples)
                {
                    if (!(Math.Abs(sample) < 10)) throw new Exception("it plays " + sample);
                    if (start > Rate / 2) tail = Math.Max(tail, Math.Abs(sample));
                }
            }
        }
        if (tail < 0.0001) throw new Exception("there is no reverb: after the sound has ended the output is silent");
        return "a tail of " + (20 * Math.Log10(tail)).ToString("0") + " dB";
    }

    private static IntPtr Channels()
    {
        IntPtr channels = Marshal.AllocHGlobal(16);
        for (int channel = 0; channel < 2; channel++) Marshal.WriteIntPtr(channels, channel * 8, Marshal.AllocHGlobal(Block * 4));
        return channels;
    }

    // Opens the panel in a window outside the desktop, looks whether it is there, and closes it.
    public static string Show(int width, int height, Action<IntPtr> open, Action close)
    {
        using (Window window = new Window { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false })
        {
            window.Show();
            open(window.Handle);
            for (int i = 0; i < 10; i++)
            {
                Application.DoEvents();
                Thread.Sleep(20);
            }
            Rectangle corners;
            IntPtr panel = GetWindow(window.Handle, 5 /* GW_CHILD */);
            if (panel == IntPtr.Zero || !GetWindowRect(panel, out corners)) throw new Exception("its panel does not open");
            string size = (corners.Width - corners.X) + " x " + (corners.Height - corners.Y);
            if (size != width + " x " + height) throw new Exception("its panel is " + size + " large, not " + width + " x " + height);
            close();
            return "a panel of " + size;
        }
    }
}

public static class Vst2
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr Callback(IntPtr effect, int opcode, int index, IntPtr value, IntPtr pointer, float option);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr Entry(IntPtr callback);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Process(IntPtr effect, IntPtr inputs, IntPtr outputs, int frames);

    private static readonly Callback Master = delegate(IntPtr effect, int opcode, int index, IntPtr value, IntPtr pointer, float option)
    {
        return opcode == 1 ? (IntPtr)2400 : IntPtr.Zero;   // audioMasterVersion
    };

    private static IntPtr effect;

    // Returns the number of parameters. AEffect on x64: magic 0, dispatcher 8, number of parameters 44, processReplacing 120.
    public static int Load(string dll)
    {
        effect = Native.Export<Entry>(Native.Load(dll), "VSTPluginMain")(Marshal.GetFunctionPointerForDelegate(Master));
        if (effect == IntPtr.Zero) throw new Exception("VSTPluginMain returned nothing: the runtime started, the plugin did not");
        int magic = Marshal.ReadInt32(effect);
        if (magic != 0x56737450) throw new Exception("what VSTPluginMain returned is no plugin: 0x" + magic.ToString("X8") + " instead of 'VstP'");
        return Marshal.ReadInt32(effect, 44);
    }

    private static IntPtr Dispatch(int opcode, int value, IntPtr pointer, float option)
    {
        return Native.Function<Callback>(Marshal.ReadIntPtr(effect, 8))(effect, opcode, 0, (IntPtr)value, pointer, option);
    }

    public static string Use()
    {
        Dispatch(0, 0, IntPtr.Zero, 0);                  // effOpen
        Dispatch(10, 0, IntPtr.Zero, Host.Rate);         // effSetSampleRate
        Dispatch(11, Host.Block, IntPtr.Zero, 0);        // effSetBlockSize
        Dispatch(12, 1, IntPtr.Zero, 0);                 // effMainsChanged
        Process process = Native.Function<Process>(Marshal.ReadIntPtr(effect, 120));
        string result = Host.Play(delegate(IntPtr inputs, IntPtr outputs) { process(effect, inputs, outputs, Host.Block); });

        IntPtr holder = Marshal.AllocHGlobal(8);
        Marshal.WriteIntPtr(holder, IntPtr.Zero);
        Dispatch(13, 0, holder, 0);                      // effEditGetRect: top, left, bottom, right
        IntPtr rectangle = Marshal.ReadIntPtr(holder);
        if (rectangle == IntPtr.Zero) throw new Exception("it has no panel");
        result += ", " + Host.Show(Marshal.ReadInt16(rectangle, 6), Marshal.ReadInt16(rectangle, 4),
            delegate(IntPtr window) { Dispatch(14, 0, window, 0); }, delegate { Dispatch(15, 0, IntPtr.Zero, 0); });
        Dispatch(12, 0, IntPtr.Zero, 0);
        Dispatch(1, 0, IntPtr.Zero, 0);                  // effClose
        return result;
    }
}

// An object of a VST3 is a pointer to its table of functions, of which COM's three come first.
public static class Vst3
{
    private delegate bool Start();
    private delegate IntPtr GetFactory();
    private delegate int Plain(IntPtr self);
    private delegate int WithPointer(IntPtr self, IntPtr argument);
    private delegate int WithByte(IntPtr self, byte argument);
    private delegate int Query(IntPtr self, byte[] interfaceId, out IntPtr result);
    private delegate int HostQuery(IntPtr self, IntPtr interfaceId, out IntPtr result);
    private delegate int HostCreate(IntPtr self, IntPtr classId, IntPtr interfaceId, out IntPtr result);
    private delegate int ClassInfo(IntPtr self, int index, [Out] byte[] info);
    private delegate int Create(IntPtr self, byte[] classId, byte[] interfaceId, out IntPtr result);
    private delegate int Arrange(IntPtr self, ref long inputs, int inputCount, ref long outputs, int outputCount);
    private delegate int ActivateBus(IntPtr self, int type, int direction, int index, byte active);
    private delegate IntPtr CreateView(IntPtr self, string name);
    private delegate int WithType(IntPtr self, string type);
    private delegate int Attach(IntPtr self, IntPtr window, string type);

    private static readonly byte[] Component = new Guid("E831FF31-F2D5-4301-928E-BBEE25697802").ToByteArray();
    private static readonly byte[] AudioProcessor = new Guid("42043F99-B7DA-453C-A569-E79D9AAEC33D").ToByteArray();
    private static readonly byte[] EditController = new Guid("DCD7BBE3-7742-448D-A874-AACC979C759E").ToByteArray();

    private static readonly byte[] HostApplication = new Guid("58E595CC-DB2D-4969-8B6A-AF8C36A664E5").ToByteArray();

    // The host's own side, an IHostApplication: queryInterface, addRef, release, getName, createInstance.
    private static readonly HostQuery FindInterface = delegate(IntPtr self, IntPtr interfaceId, out IntPtr result)
    {
        byte[] asked = new byte[16];
        Marshal.Copy(interfaceId, asked, 0, 16);
        bool found = new Guid(asked) == new Guid(HostApplication);
        result = found ? self : IntPtr.Zero;
        return found ? 0 : unchecked((int)0x80004002);
    };
    private static readonly Plain One = delegate { return 1; };
    private static readonly WithPointer Name = delegate(IntPtr self, IntPtr name) { Marshal.Copy("Load test\0".ToCharArray(), 0, name, 10); return 0; };
    private static readonly HostCreate Nothing = delegate(IntPtr self, IntPtr classId, IntPtr interfaceId, out IntPtr result) { result = IntPtr.Zero; return unchecked((int)0x80004001); };

    private static T Method<T>(IntPtr self, int number) where T : class
    {
        return Native.Function<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(self), number * 8));
    }

    private static void Check(int result, string what)
    {
        if (result != 0) throw new Exception(what + " failed with 0x" + result.ToString("X8"));
    }

    private static IntPtr NewHostApplication()
    {
        IntPtr self = Marshal.AllocHGlobal(48);
        Delegate[] functions = { FindInterface, One, One, Name, Nothing };
        Marshal.WriteIntPtr(self, IntPtr.Add(self, 8));
        for (int i = 0; i < functions.Length; i++) Marshal.WriteIntPtr(self, 8 + i * 8, Marshal.GetFunctionPointerForDelegate(functions[i]));
        return self;
    }

    private static IntPtr Instance(IntPtr factory, string category, byte[] interfaceId)
    {
        int count = Method<Plain>(factory, 4)(factory);
        for (int i = 0; i < count; i++)
        {
            byte[] info = new byte[116];                 // ID 16, cardinality 4, category 32, name 64
            Check(Method<ClassInfo>(factory, 5)(factory, i, info), "getClassInfo");
            if (Encoding.ASCII.GetString(info, 20, 32).TrimEnd('\0') != category) continue;
            byte[] classId = new byte[16];
            Array.Copy(info, classId, 16);
            IntPtr created;
            Check(Method<Create>(factory, 6)(factory, classId, interfaceId, out created), "createInstance (" + category + ")");
            Check(Method<WithPointer>(created, 3)(created, NewHostApplication()), "initialize (" + category + ")");
            return created;
        }
        throw new Exception("it has no class of the kind '" + category + "'");
    }

    public static string Use(string file)
    {
        IntPtr module = Native.Load(file);
        Native.Export<Start>(module, "InitDll")();
        IntPtr factory = Native.Export<GetFactory>(module, "GetPluginFactory")();
        if (factory == IntPtr.Zero) throw new Exception("GetPluginFactory returned nothing");
        string result = Play(Instance(factory, "Audio Module Class", Component));

        IntPtr controller = Instance(factory, "Component Controller Class", EditController);
        IntPtr view = Method<CreateView>(controller, 17)(controller, "editor");
        if (view == IntPtr.Zero) throw new Exception("it has no panel");
        Check(Method<WithType>(view, 3)(view, "HWND"), "isPlatformTypeSupported");
        IntPtr rectangle = Marshal.AllocHGlobal(16);     // left, top, right, bottom
        Check(Method<WithPointer>(view, 9)(view, rectangle), "getSize");
        result += ", " + Host.Show(Marshal.ReadInt32(rectangle, 8), Marshal.ReadInt32(rectangle, 12),
            delegate(IntPtr window) { Check(Method<Attach>(view, 4)(view, window, "HWND"), "attached"); }, delegate { Check(Method<Plain>(view, 5)(view), "removed"); });
        Method<Plain>(view, 2)(view);
        End(controller);
        return result;
    }

    private static string Play(IntPtr component)
    {
        IntPtr processor;
        Check(Method<Query>(component, 0)(component, AudioProcessor, out processor), "queryInterface (IAudioProcessor)");
        long inputs = 3, outputs = 3;                    // stereo
        Check(Method<Arrange>(processor, 3)(processor, ref inputs, 1, ref outputs, 1), "setBusArrangements");
        IntPtr setup = Zeroed(24);                       // real time 0, 32 bit 0, block 8, rate 16
        Marshal.WriteInt32(setup, 8, Host.Block);
        Marshal.WriteInt64(setup, 16, BitConverter.DoubleToInt64Bits(Host.Rate));
        Check(Method<WithPointer>(processor, 7)(processor, setup), "setupProcessing");
        for (int direction = 0; direction < 2; direction++) Check(Method<ActivateBus>(component, 10)(component, 0, direction, 0, 1), "activateBus");
        Check(Method<WithByte>(component, 11)(component, 1), "setActive");
        Method<WithByte>(processor, 8)(processor, 1);    // setProcessing; a plugin need not know it

        IntPtr buses = Zeroed(48), data = Zeroed(80);    // a bus: channels 0, silence 8, buffers 16
        Marshal.WriteInt32(buses, 0, 2);
        Marshal.WriteInt32(buses, 24, 2);
        Marshal.WriteInt32(data, 8, Host.Block);
        Marshal.WriteInt32(data, 12, 1);                 // one bus in, one out
        Marshal.WriteInt32(data, 16, 1);
        Marshal.WriteIntPtr(data, 24, buses);
        Marshal.WriteIntPtr(data, 32, IntPtr.Add(buses, 24));
        WithPointer process = Method<WithPointer>(processor, 9);
        string result = Host.Play(delegate(IntPtr channelsIn, IntPtr channelsOut)
        {
            Marshal.WriteIntPtr(buses, 16, channelsIn);
            Marshal.WriteIntPtr(buses, 40, channelsOut);
            Check(process(processor, data), "process");
        });
        Method<WithByte>(processor, 8)(processor, 0);
        Check(Method<WithByte>(component, 11)(component, 0), "setActive");
        Method<Plain>(processor, 2)(processor);
        End(component);
        return result;
    }

    private static void End(IntPtr instance)
    {
        Check(Method<Plain>(instance, 4)(instance), "terminate");
        Method<Plain>(instance, 2)(instance);
    }

    private static IntPtr Zeroed(int size)
    {
        IntPtr memory = Marshal.AllocHGlobal(size);
        Marshal.Copy(new byte[size], 0, memory, size);
        return memory;
    }
}

// Steinberg's VST3 validator as NPlug.Validator builds it: a plain C API, and the report arrives byte by byte through a callback.
public static class Validator
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Initialize();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Validate(int count, IntPtr[] arguments, IntPtr output, IntPtr error);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Sink(int character);

    private static readonly List<byte> Said = new List<byte>();
    private static readonly Sink Listen = delegate(int character) { Said.Add((byte)character); };

    // It takes a path in UTF-8, but only that of the file: for a bundle's folder it reads the same letters in two ways.
    public static int Run(string validator, string file, bool extensive, out string report)
    {
        IntPtr module = Native.Load(validator);
        Native.Export<Initialize>(module, "nplug_validator_initialize")();
        List<IntPtr> arguments = new List<IntPtr>();
        foreach (string argument in extensive ? new[] { "validator", "-e", file } : new[] { "validator", file })
        {
            byte[] text = Encoding.UTF8.GetBytes(argument + "\0");
            IntPtr copy = Marshal.AllocHGlobal(text.Length);
            Marshal.Copy(text, 0, copy, text.Length);
            arguments.Add(copy);
        }
        Said.Clear();
        IntPtr sink = Marshal.GetFunctionPointerForDelegate(Listen);
        try
        {
            return Native.Export<Validate>(module, "nplug_validator_validate")(arguments.Count, arguments.ToArray(), sink, sink);
        }
        finally
        {
            report = Encoding.UTF8.GetString(Said.ToArray());
        }
    }
}
'@

Write-Host "Host   : $([System.Runtime.InteropServices.RuntimeInformation]::FrameworkDescription)"
Add-Type -TypeDefinition $source -ReferencedAssemblies System.Windows.Forms, System.Drawing
[ErrorBox]::Watch()

if (-not $Validator)
{
    $nugetRoot = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
    $Validator = Join-Path $nugetRoot 'nplug.validator\1.4.1.380\build\win-x64\native\nplug_validator.dll'
    if (-not (Test-Path -LiteralPath $Validator))
    {
        $Validator = Join-Path $PSScriptRoot "..\EmptySpace.Vst3.Tests\bin\x64\$Configuration\net10.0-windows\nplug_validator.dll"
    }
}

# Which files of the plugin are missing, and with -Exact which ones do not belong to it.
function Compare-PluginFiles([string]$path, [string]$module)
{
    $root = if (Test-Path -LiteralPath $path -PathType Container) { $path } else { Split-Path $path }
    $inner = "$(Split-Path $module)\".Substring($root.Length + 1)
    $expected = $(if (Test-IsVst3 $module) { $vst3Files } else { $vst2Files }) | ForEach-Object { "$inner$_" }
    $found = @(Get-ChildItem -LiteralPath $root -Recurse -File -Force | ForEach-Object { $_.FullName.Substring($root.Length + 1) })
    $missing = @($expected | Where-Object { $_ -notin $found })
    $foreign = @($found | Where-Object { $_ -notin $expected })
    if ($missing)
    {
        return "missing: $($missing -join ', ')"
    }
    if ($Exact -and $foreign)
    {
        return "not a part of it: $($foreign -join ', ')"
    }
}

# Returns what the validator found, or throws.
function Test-Module([string]$path, [string]$module, [bool]$ours)
{
    if (-not (Test-Path -LiteralPath $Validator))
    {
        throw "the VST3 validator was not found: $Validator (restore EmptySpace.Vst3.Tests, or pass -Validator)"
    }

    # A name for each place, so that two copies of a plugin in one run do not share it.
    $reportFile = Join-Path $ReportFolder ('{0}-vst3-validator-{1:X8}.txt' -f [IO.Path]::GetFileNameWithoutExtension($path), $path.ToLowerInvariant().GetHashCode())
    $report = ''
    $exitCode = [Validator]::Run($Validator, $module, [bool]$Extensive, [ref]$report)
    [IO.File]::WriteAllText($reportFile, $report)
    $result = [regex]::Match($report, 'Result: (\d+) tests passed, (\d+) tests failed')
    $script:loaded = $result.Success
    if ($exitCode -ne 0 -or -not $result.Success -or [int]$result.Groups[1].Value -eq 0 -or [int]$result.Groups[2].Value -ne 0)
    {
        throw "the validator returned $exitCode, $(if ($result.Success) { $result.Value } else { 'without a result' }); report: $reportFile"
    }
    # FL Studio routes no audio into anything but an Fx.
    if ($ours -and -not $report.Contains('Fx|Reverb'))
    {
        throw "it does not register as Fx|Reverb; report: $reportFile"
    }
    return "$($result.Groups[1].Value) tests of the validator (report: $reportFile)"
}

if (@($Dll | Where-Object { -not (Test-IsVst3 $_) }).Count -gt 1)
{
    Write-Warning "Two VST2 bridges in one process: VST.NET's second one deadlocks while booting .NET."
}

$failed = $false
foreach ($path in $Dll)
{
    Write-Host "Plugin : $path"
    $module = Get-ModuleFile $path
    $ours = [IO.Path]::GetFileName($path).StartsWith('EmptySpace', [StringComparison]::OrdinalIgnoreCase)
    $wrong = if ($ours) { Compare-PluginFiles $path $module }
    if ($wrong)
    {
        Write-Host "FAIL - $wrong" -ForegroundColor Red
        $failed = $true
        continue
    }
    $loaded = $false
    try
    {
        if (Test-IsVst3 $path)
        {
            $done = Test-Module $path $module $ours
            if ($ours)
            {
                $done += ", $([Vst3]::Use($module))"
            }
        }
        else
        {
            $parameters = [Vst2]::Load($module)
            $loaded = $true
            if ($ours -and $parameters -ne 14)
            {
                throw "it has $parameters parameters instead of 14"
            }
            $done = "$parameters parameters"
            if ($ours)
            {
                $done += ", $([Vst2]::Use())"
            }
        }
        Write-Host "PASS - $done" -ForegroundColor Green
    }
    catch
    {
        Write-Host "FAIL - $($_.Exception.GetBaseException().Message)" -ForegroundColor Red
        if (-not $loaded)
        {
            Write-Host "       Usually the .NET 10 Desktop Runtime (x64) is missing$(if (-not (Test-IsVst3 $path)) { ', or the Visual C++ v14 runtime (x64) is older than 14.51' })."
        }
        $failed = $true
    }
}

exit [int]$failed
