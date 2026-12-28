# Changelog

## [0.1.0] - Unreleased

First version, for Unity 2022.3 LTS and Unity 6.

- `CavRuntime`: models downloaded with progress and cancellation, listed, unloaded and removed;
  chat, whole or streaming, with sessions, tools and pictures; typed decisions (`DecideAsync`,
  runtime 0.10.0 or later); embeddings; speech to text and text to speech. JSON in and out where
  the typed API is not enough.
- Components: `CavRuntimeBehaviour`, `CavChat` and `CavDecision`.
- Model packs: models shipped inside the game, in one file of StreamingAssets, for players
  without a network. Tools > CAV Runtime > Build Model Pack.
- Nothing blocks the main thread; callbacks come back to it. Leaving play mode, reloading scripts
  and quitting stop what is running and close the runtime.
- macOS (Apple silicon), Windows x64, Linux x64, Android arm64, iOS arm64.
- Sample: a guard who talks and decides whether to open his gate.
