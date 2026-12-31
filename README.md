# EmptySpace

A stereo algorithmic reverb **VST3 and VST2 plugin** for 64-bit Windows — FL Studio and any other
64-bit VST3 or VST2 host. Two switchable reverb engines, a dark-voiced factory preset set, and a
custom instrument-panel editor. Written in C# on .NET 10, with [NPlug](https://github.com/xoofx/NPlug)
(VST3) and [VST.NET 2](https://github.com/obiwanjacobi/vst.net) (VST2).

![The EmptySpace editor](docs/editor.png)

---

## Download

Get **`EmptySpace-<version>-Setup.exe`** from the
[**Releases page**](https://github.com/simasgg/EmptySpace/releases).

1. **Close FL Studio** if it's open.
2. Run the installer you downloaded — over an older EmptySpace if you have one.
3. Open FL Studio → **Options** → **Manage plugins** → **Find installed plugins**.
4. **EmptySpace** appears under **Effects** — drag it onto a mixer track.

The installer puts in both formats by default (you can untick either):

| What | Where it goes |
|---|---|
| VST3 plugin | `C:\Program Files\Common Files\VST3\EmptySpace.vst3` |
| VST2 plugin | `C:\Program Files\Common Files\VST2\EmptySpace` |
| Licences, uninstaller | `C:\Program Files\EmptySpace` |

FL Studio scans both plugin folders by default, so there's no search path to configure. No other
downloads are needed either: the installer bundles and silently installs what the plugins depend on
— the **.NET 10 Desktop Runtime**, and for the VST2 the **Visual C++ v14 runtime** — only if your PC
doesn't already have them.

> **"Windows protected your PC"** — the installer isn't code-signed yet, so SmartScreen may warn on
> first run. Click **More info** → **Run anyway**, or use the portable zips instead.

**Portable zips** (`EmptySpace-<version>-VST3-portable.zip`, `EmptySpace-<version>-VST2-portable.zip`)
are published alongside it for manual installs; with them you install the prerequisites yourself, and
**first**: without .NET a host may close when it tries to load the VST2. A text in each zip says what is
needed. To remove the plugin: **Settings** → **Apps** → **EmptySpace** → **Uninstall**.

### VST3 or VST2?

- **Use the VST3 for new projects.** It is the current format, its automation follows the line you
  draw, it takes mono tracks, and it gets along with other .NET plugins in the same host process.
- **Projects made with EmptySpace 1.1 use the VST2** and keep doing so — hosts treat the two
  formats as different plugins. Leave the VST2 installed for them; they sound the same as in 1.1.
- Two VST2 plugins built on VST.NET (EmptySpace and Noumenon, for instance) lock up when a host
  loads them into one process. The VST3 doesn't have that problem.

### Requirements

| | |
|---|---|
| OS | 64-bit Windows 10 or newer |
| Host | Any **64-bit VST3** host; the VST2 for 1.1 projects and hosts without VST3 (developed against FL Studio). 32-bit hosts are not supported. |
| Runtime | .NET 10 Desktop Runtime (x64), plus the Visual C++ v14 Redistributable (x64) for the VST2 — **installed for you** |
| Channels | Stereo in → stereo out; the VST3 also takes mono on either side |

---

## The controls

Fourteen parameters, all host-automatable. The editor looks at them 30 times a second, so automation
drawn in the host moves the knobs live, and every drag and every turn of the wheel is reported back to
the host as one touch, so automation records. A VST3 host lists them by the panel's words (Decay,
Pre-Delay, Engine, High Cut, LFO Shape …); the VST2 keeps the names below, so 1.1 automation lanes are
untouched. VST2 has room for seven letters, so a host shows `PreDelay` as *PreDela*. Both formats show
the host the panel's readouts and take typed values, with or without the unit: *30 %*, *0.05 s*,
*4.5 kHz*, *Off*. The host's bypass button works in both formats, as a click-free crossfade; the VST3
lists it as a **Bypass** parameter.

**With the mouse:** drag a knob up or down, or turn the wheel over it; hold **Shift** for fine steps;
double-click for the default. The keyboard stays with the host, so Space starts and stops the song after
a click on the panel, too.

### Main

| Knob | VST2 parameter | Range | Default | What it does |
|---|---|---|---|---|
| **DECAY** | `Size` | 0–100 % | 50 % | Tail length / room size. The big ticked dial. |
| **MIX** | `Mix` | 0–100 % | 30 % | Dry/wet balance. |
| **PREDELAY** | `PreDelay` | 0–200 ms | 10 ms | Gap before the reverb starts — separates the tail from the source. |

### DAMPING — how the tail loses energy

| Knob | VST2 parameter | Range | Default | What it does |
|---|---|---|---|---|
| **HIGH** | `Damping` | 0–100 % | 50 % | High-frequency absorption inside the tank. Higher = darker tail. |
| **BASS** | `Bass` | 0.25×–4.00× | 1.00× | Low-band decay multiplier below 500 Hz. Under 1× thins the low tail; over 1× lets it ring on. |

### SHAPE — the density and stereo of the tail

| Knob | VST2 parameter | Range | Default | What it does |
|---|---|---|---|---|
| **DIFFUSE** | `Diffuse` | 0–100 % | 75 % | Scales the diffusion stages of both engines. **75 % is the classic voicing exactly** — below it, echoes become discrete; above it, smearier. |
| **WIDTH** | `Width` | 0–100 % | 100 % | Stereo spread of the wet signal, 0 % = mono. |

### EQ — tone shaping on the wet output only

| Knob | VST2 parameter | Range | Default | What it does |
|---|---|---|---|---|
| **HIGHCUT** | `HighCut` | 1 kHz–20 kHz, or **Off** | Off | Low-pass on the wet signal. Off is an exact bypass, not a 20 kHz pole. |
| **LOWCUT** | `LowCut` | 20 Hz–1 kHz, or **Off** | Off | High-pass on the wet signal — clears room for bass. Off is an exact bypass. |

Both cuts apply to **either** engine. Both defaults are true bypasses, so the EQ section cannot
colour the sound until you move it.

### MOD — the plate's tank LFO *(plate engine only)*

| Knob | VST2 parameter | Range | Default | What it does |
|---|---|---|---|---|
| **RATE** | `ModRate` | 0.1–10 Hz (log) | 1.00 Hz | Modulation speed. |
| **DEPTH** | `ModDepth` | 0.00–2.00 ms | 0.40 ms | Modulation excursion. At 0 the tail is static and can sound metallic. |

These two knobs and the LFO switch **dim and go inert** when the Freeverb engine is selected, which
ignores them.

### Switches

| Switch | VST2 parameter | Options | Default | What it does |
|---|---|---|---|---|
| **ENGINE** | `Mode` | Plate / Freeverb | Plate | Picks the reverb algorithm. Switching **crossfades** — both engines keep a live tail, so an A/B never clicks or drops the reverb. |
| **LFO** | `ModShape` | Sine / Drift | Sine | Tank LFO shape. *Sine* is the classic cyclic dual-sine movement; *Drift* is a seeded random wander — slower, less periodic, no audible cycling. |
| **FREEZE** | `Freeze` | Off / On | Off | Holds the tail indefinitely — an infinite sustain pad — and lets nothing new in. Works on both engines. A project doesn't store the held sound: saved with FREEZE on, it takes in the first two seconds of sound it is played and holds those. |

### PRESET

The name field at the top opens the six factory voicings; the ◀ ▶ arrows step through them with
wrap. Presets are a **UI macro with no hidden state**: picking one writes the values that differ through
the normal parameter path, so the host records it as automation and the glide machinery absorbs the
jump. The VST3 reports them as one step, for hosts that take several edits back with a single undo. The
displayed name is *derived* from the live values each tick — tweak any knob and it reads
**Custom**; reload a project and it re-labels itself correctly.

| Preset | Decay | Pre-delay | High cut | Character |
|---|---|---|---|---|
| **Default** | 50 % | 10 ms | Off | The parameter defaults — selecting it is a factory reset. |
| **Cathedral** | 95 % | 45 ms | ≈3.3 kHz | Huge and slow, drifting LFO, very dark. |
| **Hall** | 80 % | 25 ms | ≈4.5 kHz | Big but controlled — the general-purpose large space. |
| **Long chamber** | 70 % | 15 ms | ≈3.9 kHz | Dense and narrow-ish (90 % width), drifting. |
| **Rich chamber** | 60 % | 12 ms | ≈5.2 kHz | Maximum diffusion, lifted bass decay — thick and warm. |
| **Short ambience** | 25 % | 5 ms | ≈5.2 kHz | A room, not a reverb — placement without wash. |

Every non-Default row deliberately pins the wet high cut low and keeps in-loop damping high, so the
tail sits *behind* the dry signal rather than glittering over it.

---

## The two engines

**Plate** *(default)* — a **Dattorro** figure-of-eight plate: input diffusers feeding a modulated
tank of delays and all-passes, with a bass shelf in the loop. Fast-building, dense, chorused, dark
and lush. This is the engine the mod section and most presets are built around.

**Freeverb** — the classic **Schroeder–Moorer** design (parallel comb filters into series all-passes).
Sparser and more obviously "digital". Kept as a switchable voice because it does a
distinctly different, more vintage thing.

Both engines expose the same thirteen sound parameters, so switching is a pure timbre change — no
re-dialling.

---

## Under the hood

- **The DSP is a standalone, host-free library** (`EmptySpace.Dsp`) with no VST or UI references, so
  the algorithms are unit-testable and render identically inside or outside a DAW. It also holds the
  **parameter table** and the **audio core** both plugin formats run, so the VST3 and the VST2 cannot
  drift apart.
- **The audio path never allocates.** Every buffer, LFO and filter is sized off the audio thread. The
  test suites assert that processing allocates **exactly 0 bytes** — in both engines, the core and the
  VST3 processor — and that output is **block-size-invariant**, so there are no GC dropouts and no
  render≠playback drift. Around the VST2, VST.NET itself leaves about 230 bytes per block behind.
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
- **Both engines run at once** and are crossfaded by the Mode control. That costs roughly 2× the
  reverb CPU, bought deliberately: it's what makes engine switching click-free with both tails alive.
- The editor is **owner-drawn WinForms** — a monochrome dark instrument panel, no hue anywhere,
  954×430 — shared by both formats, running on the UI thread only, never touching the audio path.
- The VST3 passes **Steinberg's VST3 validator**, run in the test suite and against every release
  build.

---

## Building from source

Requires the **.NET 10 SDK**. Everything Windows-side is **x64-only** (both plugin bridges are
native); the solution defines only x64, so a plain solution build just works.

```bash
# Build everything -> the VST2 deploy folder and the VST3 bundle
dotnet build EmptySpace.slnx

# Tests: the DSP, then the VST2 and the VST3 as a host drives them (incl. Steinberg's validator)
dotnet test EmptySpace.Tests/EmptySpace.Tests.csproj
dotnet test EmptySpace.Vst2.Tests/EmptySpace.Vst2.Tests.csproj -p:Platform=x64
dotnet test EmptySpace.Vst3.Tests/EmptySpace.Vst3.Tests.csproj -p:Platform=x64

# Verify the builds actually load, without a DAW (both formats; -SameProcess for both in one process)
.\tools\Test-PluginLoad.ps1 -Configuration Debug

# Render reverb to WAV without a DAW
dotnet run --project EmptySpace.TestHarness -- input.wav out.wav
dotnet run --project EmptySpace.TestHarness -- --freeverb input.wav out.wav
dotnet run --project EmptySpace.TestHarness -- --preset Cathedral input.wav out.wav

# Run and debug the GUI in a plain window, no DAW
dotnet run --project EmptySpace.EditorPreview -c Debug -p:Platform=x64

# Build the release artifacts into dist\<version>\  (needs Inno Setup 6)
.\build-release.ps1 -TestInstall
```

| Built plugin | Folder |
|---|---|
| VST3 | `EmptySpace.Vst3\bin\x64\<cfg>\net10.0-windows\deploy\EmptySpace.vst3` |
| VST2 | `EmptySpace.Vst2\bin\x64\<cfg>\net10.0-windows\deploy` |

### Project layout

| Project | What it is |
|---|---|
| `EmptySpace.Dsp` | Pure DSP — both engines behind `IReverbEngine`, shared filters, the parameter table, the audio core both formats run, and the preset table. No VST or UI dependencies. **The audio algorithms live here.** |
| `EmptySpace.Ui` | The owner-drawn WinForms editor, shared by both plugins, and the code that embeds it in a host's window. |
| `EmptySpace.Vst3` | The VST3 plugin (NPlug): parameters, processor, controller, editor view. Produces the `EmptySpace.vst3` bundle. |
| `EmptySpace.Vst2` | The VST2 plugin (VST.NET): parameter and buffer adapter. Produces the loadable `deploy/` folder. |
| `EmptySpace.TestHarness` | Console: WAV in → reverb → WAV out, for fast DSP iteration without a DAW. |
| `EmptySpace.EditorPreview` | Hosts the editor in a plain window so the GUI can be clicked and debugged in the IDE. |
| `EmptySpace.Tests`, `EmptySpace.Vst2.Tests`, `EmptySpace.Vst3.Tests` | xUnit tests for the DSP and for both plugins as a host drives them, including the allocation, block-size-invariance and validator checks. |
| `installer/`, `tools/` | Inno Setup script, licences and the texts in the portable zips; the no-DAW plugin load check; the steps of the release script that can go wrong without a word, and their test. |
| `ReadyToRun.targets` | Compiles both plugins' files ahead of time in a Release build. |

---

## Known limitations

- **Windows x64 only.** Both plugins boot the .NET runtime through a native bridge; there's no
  macOS, Linux or 32-bit build.
- **The runtime can't be bundled into the plugin folder.** Both bridges (VST.NET's `ijwhost` and
  NPlug's proxy) start .NET from the machine-wide install — hence the installer.
- **Hosts don't swap a 1.1 VST2 instance for the VST3** — keep the VST2 installed for old projects.
- **The installer is unsigned**, so SmartScreen warns on first run.
- **The editor doesn't scale** with the display; it is a fixed 954×430.

## Credits

- [NPlug](https://github.com/xoofx/NPlug) by Alexandre Mutel — the VST3 plugin.
- The **VST 3 SDK** by Steinberg Media Technologies (MIT licence since 3.8), whose interfaces NPlug implements.
- [VST.NET 2](https://github.com/obiwanjacobi/vst.net) by Jacobi Software — the VST2 plugin.
- **Freeverb** (Schroeder–Moorer) — public-domain reference implementation.
- Jon Dattorro, *"Effect Design Part 1: Reverberator and Other Filters"* (1997) — the plate design.
- VST is a registered trademark of Steinberg Media Technologies GmbH.
