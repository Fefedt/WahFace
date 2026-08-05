# FaceWah – Webcam-Controlled Wah-Wah VST3 Plugin

A VST3 audio effect written in **C# / .NET 8** that maps your mouth openness
(detected via your webcam) to a classic wah-wah bandpass filter.

---

## Architecture

```
┌──────────────────────────────────────────────────────────────────┐
│  FaceWah.Plugin  (AudioPlugSharp entry point, WPF editor UI)     │
│                                                                  │
│   ┌─────────────────────┐   ┌──────────────────────────────────┐ │
│   │  FaceWah.Vision     │   │  FaceWah.DSP                     │ │
│   │  (background Task)  │   │  (audio thread, called by host)  │ │
│   │                     │   │                                  │ │
│   │  WebcamCapture ─────┼───┼▶ AudioProcessor                  │ │
│   │  (OpenCvSharp4)     │   │   └─ BiquadBandpassFilter        │ │
│   └──────────┬──────────┘   └──────────────────────────────────┘ │
│              │  writes                            reads           │
│              ▼                                                    │
│   ┌────────────────────┐                                          │
│   │  FaceWah.Core      │                                          │
│   │  PluginParameters  │  (Interlocked float r/w, lock-free)      │
│   └────────────────────┘                                          │
└──────────────────────────────────────────────────────────────────┘
```

### Projects

| Project | Output | Role |
|---|---|---|
| `FaceWah.Core` | `netlib` | Shared `PluginParameters` (thread-safe state) |
| `FaceWah.DSP` | `netlib` | `BiquadBandpassFilter` + `AudioProcessor` |
| `FaceWah.Vision` | `netlib` | `WebcamCapture` background loop (OpenCvSharp4) |
| `FaceWah.Plugin` | `Library` (.dll) | VST3 entry point, WPF UI, wires everything together |

---

## Thread-Safety Strategy

Two threads access `PluginParameters` concurrently:

| Thread | Action |
|---|---|
| **Vision thread** (background `Task`) | *Writes* `MouthOpenness` after each webcam frame |
| **Audio thread** (host-controlled) | *Reads* `MouthOpenness` at the start of every audio block |

### Why `Interlocked` is enough

`PluginParameters` stores each `float` as a **32-bit value inside a `long`
field**. All reads and writes go through `Interlocked.Read` / `Interlocked.Exchange`
which guarantee:

1. **Atomicity** – no torn reads/writes; the audio thread always sees a complete value.
2. **Visibility** – full memory barriers ensure the Vision thread's write is
   immediately visible to any other core.
3. **No blocking** – `Interlocked` never suspends a thread, so the audio
   thread is never stalled waiting for a lock (a hard real-time requirement).

```csharp
// Vision thread (FaceWah.Vision/WebcamCapture.cs)
_params.MouthOpenness = openness;          // Interlocked.Exchange under the hood

// Audio thread (FaceWah.DSP/AudioProcessor.cs)
float mouth = _params.MouthOpenness;       // Interlocked.Read under the hood
double centreHz = baseFreq + mouth * (MaxFreq - baseFreq);
```

The `BaseFrequency` parameter follows the same pattern; the UI thread writes it
via the WPF slider and the audio thread reads it each block.

---

## Build & Deploy

### Prerequisites

- Windows 10/11 x64
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- A DAW supporting VST3 (e.g. [Reaper](https://www.reaper.fm/), Ableton Live,
  Cubase, FL Studio)
- A webcam

### Build

```powershell
# From the repository root
dotnet build FaceWah.sln -c Release -p:Platform=x64
```

### Deploy to DAW

The `FaceWah.Plugin` project contains a post-build MSBuild target that
**automatically copies** `FaceWah.dll` to
`C:\Program Files\Common Files\VST3\` after every successful build.

> **Note:** The build (or Visual Studio) must be run **as Administrator** for
> the copy to succeed, or you can grant your user account write permission to
> that folder.

To disable automatic deployment, remove or comment out the `DeployVst3` target
in `src/FaceWah.Plugin/FaceWah.Plugin.csproj`.

**Manual deployment:**

```powershell
Copy-Item "src\FaceWah.Plugin\bin\Release\net8.0-windows\FaceWah.dll" `
          "C:\Program Files\Common Files\VST3\FaceWah.vst3"
```

Then rescan plugins in your DAW.

---

## Replacing the Mock Vision Code

`FaceWah.Vision/WebcamCapture.cs` currently contains a **mock oscillator** in
`ComputeMouthAspectRatio` that simulates slow mouth movement to verify the DSP
chain without requiring a real face-mesh model.

To add real facial landmark detection:

1. Add a face-mesh package (e.g. `dlib` via P/Invoke, or a TFLite MediaPipe
   model via `Microsoft.ML.OnnxRuntime`).
2. Replace the body of `ComputeMouthAspectRatio(Mat frame)` with code that
   detects the 8 mouth landmark points and computes the MAR:
   ```
   MAR = (||p2-p8|| + ||p3-p7|| + ||p4-p6||) / (2 × ||p1-p5||)
   ```
3. The rest of the signal path (normalisation → `PluginParameters` →
   `AudioProcessor`) requires no changes.

---

## License

MIT – see `LICENSE` for details.