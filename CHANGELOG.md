# Changelog

## [0.1.2] - 2026-12-30

- CAV Runtime 0.13.0, from 0.10.0:
  - Several characters can think and answer at once: calls to one model are answered together, up to sixteen of them.
    Before, the second waited for the first to end. Together they usually finish sooner, and each one is slower than
    alone.
  - A long prompt no longer stops the answers already under way.
  - Removing a model gives back all of its disk space.
  - A data folder closed and opened again at once is no longer refused as in use.
- Models installed by earlier versions stay installed.

## [0.1.1] - 2026-12-28

- Model packs take models converted with the CavChat app, alone or beside the catalog's: *Converted
  Models* in Build Model Pack, or `CavRuntimeOptions.Source` in `CavModelPack.BuildAsync`. Before, a pack
  built with a `Source` could not find those models once installed. Packs of 0.1.0 still work.
- A guide to convert, try and ship your own models: *Your own models*, in the package's documentation.
- `CavModelPack.BuildAsync` refuses a `Source` that is not a folder of converted models.
- The licence of the native libraries is final. The libraries are the same, CAV Runtime 0.10.0.
- The repository is now `Bit-Lake-Lab/cav-runtime-unity`.

## [0.1.0] - 2026-12-28

First version, for Unity 2022.3 LTS and Unity 6.

- `CavRuntime`: models downloaded with progress and cancellation, listed, unloaded and removed;
  chat, whole or streaming, with sessions, tools and pictures; typed decisions (`DecideAsync`);
  embeddings; speech to text and text to speech. JSON in and out where
  the typed API is not enough.
- Components: `CavRuntimeBehaviour`, `CavChat` and `CavDecision`.
- Model packs: models shipped inside the game, in one file of StreamingAssets, for players
  without a network. Tools > CAV Runtime > Build Model Pack.
- Nothing blocks the main thread; callbacks come back to it. Leaving play mode, reloading scripts
  and quitting stop what is running and close the runtime.
- CAV Runtime 0.10.0, for macOS (Apple silicon), Windows x64, Linux x64, Android arm64, iOS arm64.
- Sample: a guard who talks and decides whether to open his gate.
