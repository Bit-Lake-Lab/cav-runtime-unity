# CAV Runtime binaries

> **DRAFT — terms to be confirmed by Bit Lake Lab (legal review).** Nothing in this file is
> final. Until it is, ask Bit Lake Lab before you redistribute the binaries in any way not
> described below.

The source code in this package is licensed under the Apache License 2.0. That licence does
**not** cover the prebuilt CAV Runtime libraries in `Runtime/Plugins`:

| file | platform |
|---|---|
| `macOS/libmesh_ffi.dylib` | macOS, Apple silicon |
| `Windows/x86_64/mesh_ffi.dll` | Windows x86-64 |
| `Linux/x86_64/libmesh_ffi.so` | Linux x86-64 |
| `Android/arm64-v8a/libmesh_ffi.so` | Android arm64 |
| `iOS/libmesh_ffi.a` | iOS arm64 |

They are proprietary software of Bit Lake Lab, distributed in binary form only; their source
code is not published.

You may use them, and redistribute them unmodified inside the games and applications you build
with this package.

The full terms will be written after that review.
