# EmptySpace

A stereo algorithmic reverb **VST3 and VST2 plugin** for 64-bit Windows: two reverb engines, six factory
presets and a panel of its own. Developed with FL Studio, for any 64-bit VST3 or VST2 host. Written in C# on
.NET 10, with [NPlug](https://github.com/xoofx/NPlug) (VST3) and
[VST.NET 2](https://github.com/obiwanjacobi/vst.net) (VST2).

![The EmptySpace panel](docs/editor.png)

---

## Download

Get **`EmptySpace-<version>-Setup.exe`** from the
[**Releases page**](https://github.com/simasgg/EmptySpace/releases).

1. **Close FL Studio**, or whatever host you use.
2. Run the installer you downloaded — over an older EmptySpace if you have one.
3. Open FL Studio → **Options** → **Manage plugins** → **Find installed plugins**.
4. **EmptySpace** appears under **Effects** — drag it onto a mixer track.

You get the **VST3**. The VST2 is ticked only where an older EmptySpace VST2 is installed, because
projects made with EmptySpace 1.1 need it; tick it yourself for a host without VST3. If you untick a
plugin that is there, the installer asks and then removes it.

| What | Where it goes |
|---|---|
| VST3 plugin | `C:\Program Files\Common Files\VST3\EmptySpace.vst3` |
| VST2 plugin | `C:\Program Files\Common Files\VST2\EmptySpace` |
| Licences, uninstaller | `C:\Program Files\EmptySpace` |

FL Studio scans both plugin folders by default, so there's no search path to set. The installer also brings
what the plugins need from Microsoft, and installs it only if your PC doesn't have it: the **.NET 10 Desktop
Runtime**, and for the VST2 the **Visual C++ v14 runtime**.

> **"Windows protected your PC"** — the installer isn't code-signed yet, so SmartScreen may warn on
> first run. Click **More info** → **Run anyway**, or use the portable zips instead.

**Portable zips** (`EmptySpace-<version>-VST3-portable.zip`, `EmptySpace-<version>-VST2-portable.zip`)
are there for manual installs. With them you install Microsoft's runtimes yourself, and **first**: without
.NET a host may close when it tries to load the VST2. A text in each zip says what is needed and where the
folder goes.

**To remove EmptySpace:** close your host, then **Settings** → **Apps** → **Installed apps** →
**EmptySpace** → **Uninstall**. Microsoft's runtimes stay, because other programs may use them.

### VST3 or VST2?

- **Use the VST3 for new projects.** It is the current format, its automation follows the line you
  draw, and it takes mono tracks.
- **Projects made with EmptySpace 1.1 use the VST2** and keep doing so — hosts treat the two
  formats as different plugins. Leave the VST2 installed for them; they sound the same as in 1.1.

### Requirements

| | |
|---|---|
| Windows | 64-bit Windows 11. The installer also runs on Windows 10 (version 1607 or newer), but Microsoft no longer supports .NET 10 on most of its editions. Neither Windows 10 nor Windows on ARM has been tested. |
| Host | Any **64-bit** VST3 host. The VST2 is for projects made with 1.1 and for hosts without VST3. 32-bit hosts are not supported. |
| Runtime | .NET 10 Desktop Runtime (x64), plus the Visual C++ v14 Redistributable (x64) for the VST2 — **installed for you** |
| Channels | Stereo in → stereo out; the VST3 also takes mono on either side |

### If something doesn't work

| What happens | What to do |
|---|---|
| EmptySpace isn't in the host's list | Run the installer: it adds what is missing, such as .NET after a portable zip. The host has to be 64-bit, and the VST3 has to be in `C:\Program Files\Common Files\VST3`: according to its manual, FL Studio looks for VST3 plugins nowhere else. |
| It is missing only when another .NET plugin is loaded first | A program can run only one version of .NET. Beside a plugin that has started another one, or .NET 10 without its desktop part, EmptySpace can't load. Let the host run one of the two in a process of its own (*bridged* or *sandboxed*). |
| The host freezes with two .NET plugins | Two VST2 plugins built on VST.NET (EmptySpace and Noumenon, for instance) lock up in one process. Use the VST3, or bridge one of them. |
| The host closes when it loads the VST2 | The .NET 10 Desktop Runtime is missing. Run the installer. |
| The installer says that a program has EmptySpace open | Close the host itself. It is not enough to take the plugin out of the project, because .NET stays in the host until it ends. |
| FL Studio lists files like `Jacobi.Vst.Core` as well | They are parts of the VST2, not plugins. That does no harm. |

**Anything else?** Please [open an issue](https://github.com/simasgg/EmptySpace/issues) and say which
host and Windows you use, whether it is the VST3 or the VST2, the version (at the top right of the panel)
and what you did. If the installer failed, attach the newest `Setup Log ….txt` from the folder `%TEMP%`;
it contains your Windows user name, so replace that first if you'd rather not share it.

---

## The controls

Fourteen parameters, and your host can automate all of them. Automation moves the knobs on the panel, and
what you do with the mouse can be recorded. Hosts show the same readouts as the panel, and where they let
you type a value, it works with or without the unit: *30 %*, *0.05 s*, *4.5 kHz*, *Off*.

**With the mouse:** drag a knob up or down, or turn the wheel over it; hold **Shift** for fine steps;
double-click for the default. The keyboard stays with the host, so Space starts and stops the song after
a click on the panel, too.

**In the host** the parameters have the names in the second column; behind the slash is the VST2's, where it
differs. The VST2 keeps the names of 1.1 and has room for seven letters, so `PreDelay` shows as *PreDela*. The
host's **bypass** button fades instead of clicking, and the VST3 lists it as a parameter, too.

### Main

| Knob | In the host | Range | Default | What it does |
|---|---|---|---|---|
| **DECAY** | Decay / `Size` | 0–100 % | 50 % | How long the reverb rings, and with that how large the room seems: about 1.5 to 18 seconds on the plate, 0.6 to 10 on Freeverb. |
| **MIX** | Mix | 0–100 % | 30 % | From the dry sound alone to the reverb alone. |
| **PREDELAY** | Pre-Delay / `PreDelay` | 0–200 ms | 10 ms | Gap before the reverb starts. It keeps the sound clear of its own tail. |

### DAMPING — how the tail loses energy

| Knob | In the host | Range | Default | What it does |
|---|---|---|---|---|
| **HIGH** | Damping | 0–100 % | 50 % | How fast the highs die away. Higher is darker. |
| **BASS** | Bass | 0.25×–4.00× | 1.00× | How long the lows ring, against the rest: 2.00× is twice as long. It has its full effect up to about 125 Hz and fades out towards 2 kHz. |

### SHAPE — the density and stereo of the tail

| Knob | In the host | Range | Default | What it does |
|---|---|---|---|---|
| **DIFFUSE** | Diffusion / `Diffuse` | 0–100 % | 75 % | How dense the reverb is. **75 % is the original sound of both engines.** Turn it down to hear separate echoes. The plate is at its densest there: further up, echoes stand out again. |
| **WIDTH** | Width | 0–100 % | 100 % | Stereo spread of the reverb. 0 % is mono. |

### EQ — on the reverb only

| Knob | In the host | Range | Default | What it does |
|---|---|---|---|---|
| **HIGHCUT** | High Cut / `HighCut` | 1 kHz–20 kHz, or **Off** | Off | Takes highs out of the reverb, gently (6 dB per octave). |
| **LOWCUT** | Low Cut / `LowCut` | 20 Hz–1 kHz, or **Off** | Off | Takes lows out of the reverb, as gently, and clears room for bass and kick. |

They work on both engines and leave the dry sound alone. **Off** means that the filter is out of the signal path.

### MOD — movement in the tail *(plate only)*

| Knob | In the host | Range | Default | What it does |
|---|---|---|---|---|
| **RATE** | Mod Rate / `ModRate` | 0.1–10 Hz | 1.00 Hz | How fast the tail sways. |
| **DEPTH** | Mod Depth / `ModDepth` | 0.00–2.00 ms | 0.40 ms | How far its pitch sways. More gives a wider chorus; at 0 the tail stands still and can ring metallic. |

With Freeverb these two knobs and the LFO switch are **dimmed and do nothing**: it has no such movement.

### Switches

| Switch | In the host | Options | Default | What it does |
|---|---|---|---|---|
| **ENGINE** | Engine / `Mode` | Plate / Freeverb | Plate | Picks the reverb. One fades into the other within about a fifth of a second, and both keep their tails, so you can compare them while the song plays. |
| **LFO** | LFO Shape / `ModShape` | Sine / Drift | Sine | How the plate's tail moves. *Sine* sways evenly, like a chorus. *Drift* wanders at random, so you don't hear a wobble that repeats. |
| **FREEZE** | Freeze | Off / On | Off | Holds the tail for as long as you like, as a pad, and lets nothing new in. Works on both engines. A project doesn't store the held sound: saved with FREEZE on, it takes in the first two seconds of sound it is played and holds those. |

### PRESET

A click on the name opens the six factory presets; the ◀ ▶ arrows step through them. A preset is nothing but
positions of the knobs and switches: picking one moves them, and your host can record that. The VST3 reports
it as one step, for hosts that take several edits back with a single undo. Move anything afterwards and the
name reads **Custom**; when a project is opened again, the name of its preset is back.

| Preset | Decay | Rings for | Pre-delay | High cut | Character |
|---|---|---|---|---|---|
| **Default** | 50 % | 3 s | 10 ms | Off | Every control at its default. |
| **Cathedral** | 95 % | 18 s | 45 ms | ≈3.3 kHz | Huge and slow, very dark, drifting. |
| **Hall** | 80 % | 8 s | 25 ms | ≈4.5 kHz | Big but controlled — the general-purpose large space. |
| **Long chamber** | 70 % | 5 s | 15 ms | ≈3.9 kHz | Dense, a little narrower (90 % width), drifting. |
| **Rich chamber** | 60 % | 5 s | 12 ms | ≈5.2 kHz | More bass that rings longer — thick and warm. |
| **Short ambience** | 25 % | 2 s | 5 ms | ≈5.2 kHz | A short, dark room to put a dry sound into. |

All of them use the plate. All but Default are dark on purpose: the reverb stays behind the dry sound.

---

## The two engines

**Plate** *(default)* — Jon Dattorro's plate. It builds up quickly, dense and smooth, with a gentle chorus
and a long, dark tail.

**Freeverb** — the classic digital reverb, by Jezar. Lighter and grainier, with a shorter tail.

Switching keeps every setting, but the two are not matched to each other. **At the same settings the plate
rings about two and a half times as long, and its reverb is about 10 dB louder**, so expect to adjust DECAY
and MIX.

Both sum the input to mono, as the originals do: a sound at the far left gets its reverb in the middle, and
whatever is exactly opposite in the two channels gets none.

---

## Under the hood

- **The DSP is a standalone, host-free library** (`EmptySpace.Dsp`) with no VST or UI references, so
  the algorithms are unit-testable and render identically inside or outside a DAW. It also holds the
  **parameter table** and the **audio core** both plugin formats run, so the VST3 and the VST2 cannot
  drift apart.
- **The audio path never allocates.** Every buffer, LFO and filter is sized off the audio thread. The
  test suites assert that processing allocates **exactly 0 bytes** — in both engines, the core and the
  VST3 processor — so it leaves nothing for the garbage collector to interrupt it for. Around the VST2,
  VST.NET itself leaves about 230 bytes per block behind.
- **The block size doesn't change the sound.** With the controls at rest the result is the same bit for bit,
  and the tests assert that, too. What differs between an export and what you heard is the plate's LFO: it
  runs freely, so two passes are like two takes. (With DEPTH at 0 they are the same.)
- **VST3 automation is played as a curve.** Between two of the host's points a value moves in a straight
  line, in steps of 16 samples that the glides below round off, and a switch turns on its very
  sample. So an export plays the curve as the playback does, whatever block size either uses: between
  blocks of 64 and 8,192 samples, a moving PREDELAY differs by −64 dB at most, every other knob by −87.
- **Nothing is compiled while it plays.** A release holds machine code made ahead of time (ReadyToRun);
  otherwise .NET would compile the plugin during its first blocks, and they would come too late.
- **Denormals are flushed** in every feedback path, so silence doesn't spike the CPU.
- **Parameter changes glide**, sample by sample, so a jump doesn't click, and end exactly on the new
  value. The time constant is 20 ms (40 ms for the engine switch). PREDELAY sweeps like a tape delay
  while it moves, and only the LFO's RATE applies at once. A loaded project starts on its values,
  without a glide.
- **Both plugins report their tail** — how long the reverb rings at the current settings — so a host
  can render a song to the very end.
- **Both engines run at once** and are crossfaded by ENGINE. That costs roughly 2× the
  reverb CPU, bought deliberately: it's what makes engine switching click-free with both tails alive.
- The editor is **owner-drawn WinForms** — a monochrome dark instrument panel, 954×430 — shared by both
  formats, running on the UI thread only, never touching the audio path. It looks at the parameters 30 times
  a second.
- The VST3 passes **Steinberg's VST3 validator**, run in the test suite and against every release
  build.

---

## Building from source

Requires the **.NET 10 SDK** on 64-bit Windows. The commands are for PowerShell; Windows blocks scripts by
default, hence the `-ExecutionPolicy Bypass` in two of them.

```powershell
# Build everything -> the VST3 bundle and the VST2 deploy folder
dotnet build EmptySpace.slnx

# Tests: the DSP, then the VST2 and the VST3 as a host drives them (incl. Steinberg's validator)
dotnet test EmptySpace.slnx

# Load the builds as a native host does, without a DAW (-SameProcess: both in one process)
powershell -ExecutionPolicy Bypass -File tools\Test-PluginLoad.ps1 -Configuration Debug

# Play a WAV file of yours through the reverb; without one it takes a test signal (--help lists the options)
dotnet run --project EmptySpace.TestHarness -- input.wav output.wav --preset Cathedral
dotnet run --project EmptySpace.TestHarness -- input.wav output.wav --freeverb --size 0.7 --mix 1

# Run and debug the panel in a plain window, no DAW
dotnet run --project EmptySpace.EditorPreview

# Build the release files into dist\<version>\  (needs Inno Setup 6)
powershell -ExecutionPolicy Bypass -File build-release.ps1 -TestInstall
```

| Built plugin | Folder |
|---|---|
| VST3 | `EmptySpace.Vst3\bin\x64\<cfg>\net10.0-windows\deploy\EmptySpace.vst3` |
| VST2 | `EmptySpace.Vst2\bin\x64\<cfg>\net10.0-windows\deploy` |

### Project layout

| Project | What it is |
|---|---|
| `EmptySpace.Dsp` | Pure DSP — both engines on one base class (`ReverbEngine`), shared filters, the parameter table, the audio core both formats run, and the preset table. No VST or UI dependencies. **The audio algorithms live here.** |
| `EmptySpace.Ui` | The owner-drawn WinForms editor, shared by both plugins, and the code that embeds it in a host's window. |
| `EmptySpace.Vst3` | The VST3 plugin (NPlug): parameters, processor, controller, editor view. Produces the `EmptySpace.vst3` bundle. |
| `EmptySpace.Vst2` | The VST2 plugin (VST.NET): parameter and buffer adapter. Produces the loadable `deploy/` folder. |
| `EmptySpace.TestHarness` | Console: WAV in → reverb → WAV out, for fast DSP iteration without a DAW. |
| `EmptySpace.EditorPreview` | Hosts the editor in a plain window so the GUI can be clicked and debugged in the IDE. |
| `EmptySpace.Tests`, `EmptySpace.Vst2.Tests`, `EmptySpace.Vst3.Tests` | xUnit tests for the DSP and for both plugins as a host drives them, including the allocation, block-size-invariance and validator checks. |
| `installer/`, `build-release.ps1`, `tools/` | The Inno Setup script with the licences and the texts in the portable zips; the release script and its checks; the no-DAW load check; the tests of the release script and of the installer. |
| `.github/workflows/` | Builds and tests every push on GitHub. |

---

## Known limitations

- **Windows x64 only.** Both plugins boot the .NET runtime through a native bridge; there's no
  macOS, Linux or 32-bit build. And there is no program that runs without a host.
- **The runtime can't be bundled into the plugin folder.** Both bridges (VST.NET's `ijwhost` and
  NPlug's proxy) start .NET from the machine-wide install — hence the installer.
- **Hosts don't swap a 1.1 VST2 instance for the VST3** — keep the VST2 installed for old projects.
- **The sample rate colours the tail.** At 88.2 kHz and above the highs ring longer than at 44.1 or 48 kHz,
  so export at the rate you mix at.
- **The installer is unsigned**, so SmartScreen warns on first run.
- **The editor doesn't scale** with the display; it is a fixed 954×430.

## Credits

- [NPlug](https://github.com/xoofx/NPlug) by Alexandre Mutel — the VST3 plugin.
- The **VST 3 SDK** by Steinberg Media Technologies (MIT licence since 3.8), whose interfaces NPlug implements.
- [VST.NET 2](https://github.com/obiwanjacobi/vst.net) by Jacobi Software — the VST2 plugin.
- **Freeverb** by Jezar at Dreampoint (after Schroeder and Moorer) — public-domain reference implementation.
- Jon Dattorro, *"Effect Design Part 1: Reverberator and Other Filters"* (1997) — the plate design.
- VST is a registered trademark of Steinberg Media Technologies GmbH.
