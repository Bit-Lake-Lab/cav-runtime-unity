# Your own models

The catalog has hundreds of models. For one that it does not have, or that you trained yourself,
convert it once on your computer with **CavChat**, the free desktop app, and give the result to the
package.

**Read the model's licence first.** Converting a model does not change its licence, which says
whether you may use it in your game, whether you may ship it, and what notices the game must carry.

## 1. Convert it

1. Install [CavChat](https://github.com/Bit-Lake-Lab/cavchat/releases) 0.1.3 or later, for macOS,
   Windows or Linux.
2. Open **Tools > Model converter**.
3. Choose the model. It takes:
   - a folder downloaded from Hugging Face, or an MLX one;
   - a GGUF file;
   - a folder with a PyTorch checkpoint;
   - nanoGPT's `ckpt.pt`, or a llama2.c `.bin`.
4. Give it a **name**, for instance `my-npc`: the game asks for the model by it. Do not take the id
   of a model of the catalog, because the catalog's would be used.
5. Choose the **precision**. *4-bit (Q4_K_M)* is usual for a game: about a quarter of the size of
   16-bit. *8-bit (Q8_0)* stays closer to the original. *Same as the original* suits a GGUF that is
   already quantized.
6. Choose the folder in **Save to**. It starts as `Documents/CavChat/Converted`. Use one folder for
   each game: a model pack takes all the models of the folder.
7. Convert.

The result is in the CAV format: a CAVS DB repository, which is a folder with `superblock.json`,
`metadata.sqlite` and `store/`. If the folder you chose had other files, the repository is inside
it, in `CAVS DB models`. Do not change the files in it.

## 2. Try it in the editor

Give the folder that has `superblock.json` as the source, and the name you chose as the model:

```csharp
using var rt = await CavRuntime.OpenAsync(new CavRuntimeOptions { Source = "/Users/me/Documents/CavChat/Converted" });
await rt.EnsureAsync("my-npc");
var reply = await rt.ChatAsync("my-npc", new ChatRequest("Hello!"));
```

With components, set the source before the model loads: untick **Load On Start** and, from a script,

```csharp
var cav = GetComponent<CavRuntimeBehaviour>();
cav.Model = "my-npc";
cav.Options.Source = "/Users/me/Documents/CavChat/Converted";
await cav.LoadAsync();
```

Models of the catalog work beside yours. The folder must be there, and allow writing, every time,
even when the model was loaded before. You can move it, if you change the path too.

| Error | Why |
|---|---|
| `MESH-E-NOT-FOUND` | there is no repository in that folder, or no model with that name |
| `MESH-E-CAVS`, "attempt to write a readonly database" | the folder does not allow writing |
| `MESH-E-NOT-FOUND`, "is not in this cache" | the same, for a model that was loaded before |
| `MESH-E-SOURCE-UNREACHABLE`, "no catalog" | the first start had no network to read the catalog. Connect once, or set `Catalog = ""` to use your models only |

`InstalledAsync` lists the models of the catalog, not those of your folder.

## 3. Ship it with the game

Players do not have that folder, so put it in a model pack:

1. **Tools > CAV Runtime > Build Model Pack**.
2. **Models**: `my-npc`. Add models of the catalog if you use them too: `my-npc, tev1-0.8b`.
3. **Converted Models**: the folder with `superblock.json`.
4. **Build**. It writes one file in `Assets/StreamingAssets`.
5. In the **CAV Runtime** component, put that file's name in **Model Pack** and `my-npc` in
   **Model**. Leave `Options.Source` alone: a pack does not use it.

From a script, `CavModelPack.BuildAsync` does the same with `CavRuntimeOptions.Source`.

The whole folder goes in the pack, also the models you did not name. The first start unpacks it to
the player's data folder, which allows writing. A converted model takes at least three times its
size on the player's disk: in the pack, unpacked, and the copy it is loaded from.

## Which model decides

A converted chat model can answer `DecideAsync` (one with a toy vocabulary cannot), but small ones
often decide badly (see the numbers in the
[README](https://github.com/Bit-Lake-Lab/cav-runtime-unity#use)). To decide, use the catalog's
`tev1-0.8b`, which needs no conversion.

The converter in CavChat 0.1.3 is older than the newest decision models: do not use it for Clef,
GLiClass, GLiNER2 or NanoJev.

## What has been tested

With the converter program inside CavChat 0.1.3: a 4-bit GGUF of SmolLM2 135M and a small llama2.c
model. Both ran from their folder and from a pack, alone and beside a catalog model, with no network
and with the original folder gone, on the package's C# core. Other formats and models depend on the
converter. The window that builds packs is checked by the compiler, and has not run in an editor.
