# CAV Runtime for Unity

AI models inside your game, on the player's own machine: characters that talk, typed decisions,
embeddings, speech to text and text to speech. No server computes an answer, and nobody pays by
the token.

Unity 2022.3 LTS or later (Unity 6 included), Mono and IL2CPP.

## Install

Download from the [latest release](https://github.com/Bit-Lake-Lab/cav-runtime-unity/releases):

- **`com.bitlakelab.cav-runtime-<version>.tgz`**: *Window > Package Manager > + > Install package
  from tarball*; or
- **`cav-runtime-unity-<version>.unitypackage`**: *Assets > Import Package > Custom Package*.

Both carry the native libraries. This repository does not, so its Git URL is not enough.
Unity 6.3 and later mark packages without a Unity signature with a warning; this one has none yet.
*Tools > CAV Runtime > Check Installation* writes the runtime's version and this computer's
hardware to the console.

## Use

In the inspector: add **CAV Runtime** (the model) and **CAV Chat** (the character) to an object,
write who the character is, connect an input field to `CavChat.Say` and `On Text` to a label.

In code:

```csharp
using BitLakeLab.Cav.Unity;

public class Npc : MonoBehaviour
{
    [SerializeField] CavChat chat;          // on an object with a CavRuntimeBehaviour
    [SerializeField] TMPro.TMP_Text label;

    void Start() => chat.OnText.AddListener(text => label.text = text);   // as it is written

    public async void OnPlayerSays(string words) => Debug.Log(await chat.AskAsync(words));
}
```

Without components:

```csharp
using BitLakeLab.Cav.Runtime;

using var rt = await CavRuntime.OpenAsync();
await rt.EnsureAsync("smollm-135m", p => Debug.Log(p));          // downloads it the first time
var reply = await rt.ChatAsync("smollm-135m", new ChatRequest("Hello!"), piece => Debug.Log(piece));

await rt.EnsureAsync("tev1-0.8b");                               // a small model made to decide
var d = await rt.DecideAsync("tev1-0.8b", new DecisionRequest("The player offers 5 coins to pass.")
    .Choice("action", "What does the guard do?", "open_gate", "refuse", "call_for_help")
    .Noul("offended", "Is the guard offended?"));                // a probability, 0 to 1
if (d["action"].Choice == "open_gate") gate.Open();
```

`DecideAsync` gives a probability to each option and writes no text, so the answer is always one
of yours. Any chat model of the catalog answers, but choose one that is good at it. We asked three
situations of the sample's guard with his three options in every order, 18 questions: `tev1-0.8b`
got 17 right, `qwen3-0.6b` 13, and `smollm-135m` always took the first option.

| To | Call |
|---|---|
| Stop | pass a `CancellationToken`, or `CavChat.Cancel()` |
| Keep a conversation's context, so each turn is fast | `ChatRequest.Session` (CavChat does it) |
| Let the model call the game | `ChatRequest.Tools` and `ChatWithToolsAsync`, or `CavChat.Tools` |
| Speak and listen | `SpeakAsync(...)` then `.ToAudioClip()`; `clip.ToWav()` then `TranscribeAsync(...)` |
| Compare meanings | `EmbedAsync` |
| See what there is | `CatalogAsync`, `InstalledAsync`, `RemoveAsync`, `UnloadAsync`, `DeviceInfoAsync` |
| Use raw JSON | `ChatJsonAsync`, `DecideJsonAsync`..., and `.Raw` on every answer |

**Example.** Package Manager > CAV Runtime > Samples > *Talking NPC* > Import. Put `TalkingGuard` on
an empty object and press Play: a guard talks, then decides whether to open his gate. It downloads
`tev1-0.8b` (834 MB) the first time.
`smollm-135m` is there to try things fast; for a character worth talking to, choose a larger model.

## Models

A model is named by its id in Bit Lake Lab's signed catalog (`CatalogAsync` lists hundreds). The
first time, the runtime downloads it from its publisher (Ollama or Hugging Face), checks it and
converts it on the machine. It is kept in `cav-runtime` in `Application.persistentDataPath`, and
later starts need no network.

**Inside the game, with no download.** *Tools > CAV Runtime > Build Model Pack* writes the models
you name to one file in `Assets/StreamingAssets`. Put that file's name in **Model Pack** of the CAV
Runtime component (or call `CavUnity.InstallPackAsync` and open a runtime on the folder it gives).
The first start unpacks it to the player's data folder, so the model takes its size twice on disk.
A pack made on one system works on all the others.

**Your own models.** Convert a Hugging Face, MLX, GGUF or PyTorch model with the free CavChat app, try
it in the editor and ship it in a model pack:
[step by step](com.bitlakelab.cav-runtime/Documentation~/converted-models.md).
`CavRuntimeOptions.Source` takes the folder it writes, or the URL of a CAVS DB repository.

A model has its publisher's licence, and shipping it in a game is distributing it. Read
`LicenseAsync(id)` first.

## Platforms

| Platform | State |
|---|---|
| macOS 13+, Apple silicon (editor and player) | tested; not on Intel Macs |
| Windows x64 (editor and player) | tested |
| Linux x64 (editor and player), glibc 2.28+ | tested |
| Android arm64, API 24+ | packaged |
| iOS 15+, devices (not the simulator) | packaged; the library links with the frameworks the package asks for |

WebGL, consoles, 32-bit systems and Windows on Arm are not supported, and Unity has no Linux arm64
desktop player. The assemblies leave themselves out of those builds; put the code that uses them
in an assembly with the same platforms.

*Tested* means the package's C# core ran against the real library and real models, on .NET and on
Mono; each pull request runs it again. The components are checked by the compiler; run them in your
editor as below. *Packaged* means the library is in the package and has not run in a Unity game yet.

## Things to know

- **One runtime per data folder.** Components share it by themselves. An editor and a built game of
  the same project use the same folder: the second to open it fails with "in use by another
  process".
- **Memory and frames.** A model takes about its download size in memory. It computes on threads of
  its own; choose CPU or GPU, and how many threads, on the CAV Runtime component.
- **Closing.** Leaving play mode, reloading scripts or quitting stops an answer or a download within
  moments. An embedding or a transcription runs to its end; Unity waits for it up to 10 s.
- **Cancelling** a chat gives what was written so far (`reply.IsCancelled`). Cancelling `EnsureAsync`
  throws; what was downloaded is kept.
- **Errors** are `CavRuntimeException`, with `Reason`: `MESH-E-NO-SPACE`,
  `MESH-E-SOURCE-UNREACHABLE`, `MESH-E-NOT-FOUND`, `MESH-E-UNSUPPORTED`...
- **macOS players** must sign `libmesh_ffi.dylib` with your certificate, like every library in the
  app, before notarization.

## Licences

The C# code is under the [Apache License 2.0](LICENSE). The native libraries are proprietary
software of Bit Lake Lab, distributed in binary form only: see
[LICENSE-BINARIES.md](LICENSE-BINARIES.md). They include third-party software, listed with its licences in
[Third-Party Notices.txt](com.bitlakelab.cav-runtime/Third-Party%20Notices.txt).

## Working on the package

```sh
python3 scripts/fetch-natives.py          # the libraries natives.json pins, into Runtime/Plugins
dotnet test tests/core                    # the core on .NET, with the real library and smollm-135m
dotnet build tests/unity-compile          # the Unity side, against reference assemblies
python3 scripts/make-meta.py              # after adding or moving a file
python3 scripts/package.py                # dist/: .tgz, .unitypackage, SHA256SUMS
```

`CAV_RUNTIME_TEST_SPEECH=phonon-31m-en` and `CAV_RUNTIME_TEST_TOOLS=qwen3-0.6b` add the tests of
speech and tools. `CAV_RUNTIME_TEST_CONVERTED=<folder>` and `CAV_RUNTIME_TEST_CONVERTED_MODEL=<name>`
run those of converted models with yours; without them they use the small one in `tests/converted-model`.

**In the Unity editor:**

1. Create a project and add the package from the tarball. To see its tests, add
   `"testables": ["com.bitlakelab.cav-runtime"]` to `Packages/manifest.json`, beside `dependencies`.
2. *Window > General > Test Runner*. Run **EditMode**, then **PlayMode**. The first run downloads
   92 MB.
3. For IL2CPP and phones: *Project Settings > Player > Scripting Backend: IL2CPP*, then in PlayMode
   *Run all in player*.

Or from a terminal, with the project closed:

```sh
Unity -batchmode -projectPath <project> -runTests -testPlatform PlayMode -testResults results.xml
```

**A new runtime:** change the version, commit, URLs and SHA-256 in `natives.json`, then run
`fetch-natives.py` and the tests. `package.py` refuses a library that lacks a function the C# calls.

Changes: [CHANGELOG.md](CHANGELOG.md). Security: [SECURITY.md](SECURITY.md).
