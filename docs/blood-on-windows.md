# What this port taught us about Blood on Windows

Findings from writing a WinUI 3 app in Blood 0.0.26 on Windows 11 x64. Issues were last read on 2026-12-29. The problems in Blood itself were all known already, and [section 4](#4-what-we-shared-with-the-blood-project) lists what we added to them.

The short version:

- **Blood can already do COM, WinRT and WinUI with no C files.** The technique isn't in Blood's own guides, so [winui.blood](https://github.com/shanselman/winui.blood) explains it.
- **The most useful fix for Windows users is already filed:** programs don't start on a clean PC. A proposed fix exists, and it works for this app.
- **Untyped COM calls are the main risk.** Both of our run-time bugs below came from them, and typed wrappers would have caught both.

## 1. Problems

### Programs don't start on a clean Windows PC — confirmed

- **What happens:** any Blood exe needs `VCRUNTIME140.dll`, which Windows doesn't include. In a fresh Windows Sandbox the process ends at once with `0xC0000135` (DLL not found) and prints nothing.
- **Reproduce:** build any program, then run it in Windows Sandbox.
- **Workaround:** ship Microsoft's redistributable copy beside the exe, as `scripts/publish.ps1` does.
- **Known:** [#1470, "Windows: programs need VCRUNTIME140.dll, which Windows does not come with"](https://github.com/anomalyco/blood/issues/1470). It's open, marked P1, and the maintainers are deciding on an approach. Commenters have already reproduced the failure in a Nano Server container and tested a [proposed fix](https://github.com/anomalyco/blood/compare/dev...ilepn:blood:windows-hybrid-crt): link `libcmt` and `libvcruntime` into the program and keep the UCRT, which is part of Windows, as a DLL. [#2077](https://github.com/anomalyco/blood/issues/2077) covers linking libraries built with `/MT`.
- **The proposed fix works for this app.** We exported it with `--emit ir`, linked it with the proposed flags, and ran it in a fresh Windows Sandbox (build 26100) with no Visual C++ runtime. Installing the Windows App Runtime didn't add one either.

  | Same code, linked two ways | As Blood 0.0.26 does | With the proposed flags |
  |---|---|---|
  | Needs `VCRUNTIME140.dll` | yes | no |
  | Size | 321,536 bytes | 340,480 bytes |
  | Starts in the sandbox | no | yes, exits with 0 |
  | UI checks, two runs | couldn't run | 19 of 20, the same as our normal build |
- **The fix also passes Blood's own Windows test suite** (`tools/verify/windows-abi`, v0.0.26), on x64 and on real ARM64 hardware. That includes threads, crash handling, and a Blood DLL called from a C program that uses the ordinary DLL runtime. The programs were cross-built on x64, and we relinked them rather than rebuilding the compiler. The ARM64 PC already had `VCRUNTIME140.dll`, so there we confirmed only that the import is gone.
- **The fix has a trade-off for C++ libraries.** It reverses which prebuilt ones link when the package also has C++ sources of its own:

  | Prebuilt C++ library | Current flags | Proposed flags |
  |---|---|---|
  | Built with `/MD` (DLL runtime) | links | fails: `mismatch detected for 'RuntimeLibrary'` |
  | Built with `/MT` (static runtime, as in #2077) | fails, same error | links |

  C libraries of either kind link and run both ways, as do C++ libraries when the package has no C++ sources. An `/MD` C++ library still needs `MSVCP140.dll`, which Windows doesn't include either. So a per-package choice, as #2077 asks for, would still be useful after the default changes.
- **No build setting avoids it.** `-fms-runtime-lib=static` in `c_flags` is refused:

  ```text
  '-fms-runtime-lib=static' is not allowed in 'c_flags': a path stays inside its package, and a flag is a language, macro, warning, optimisation or system-dir flag
  ```

### A misleading error when a layer needs an `@indirect` service — confirmed, known

A helper function can provide a layer that needs `std.Unsafe` or an ordinary `extern service`. If the layer needs a service with `@indirect` calls, it's refused, and the message blames something else.

```blood
namespace probe
service S { fn v() -> u64 }
extern service V { @indirect fn c(fp: u64) -> u64 }
layer Real(): S needs { std.Unsafe, V } { fn v() -> u64 { V.c(1) } }
fn h() -> u64 needs { std.Unsafe, V } { provide { Real } { S.v() } }
pub fn main() needs { std.sys.Stdio } { std.sys.Stdio.eprintln("ok") }
```

The package needs `ffi: Ffi { symbols: ["@indirect"] }`.

```text
[check] rejected service_wiring: cannot provide layer `probe.Real` in a non-entry function without holding its service: declare `needs { probe.S }` on this function (naming the service, not the layer `probe.Real`), or wire `provide { probe.Real }` at `main` / `test` (probe.h)
```

Replace `V` with an ordinary `extern service` and the same code passes. The rule may be intended; the message never mentions `@indirect`. [#2383, "Windows: a layer that calls `std.os.lstat_bytes` can't be provided anywhere, though it passes for Linux"](https://github.com/anomalyco/blood/issues/2383) already explains the cause (Blood counts `@indirect` calls as `std.Unsafe`) and asks for the message to name the call. Our example differs in one way: `h` already holds `std.Unsafe`, and is still refused. **Workaround:** provide the layer in `main`, a test or a `@c_fn`, together with `std.Unsafe`. As of Blood 0.0.28 one `provide { std.Unsafe, V, Real }` is enough; 0.0.26 needed `std.Unsafe` in an outer `provide` of its own.

### No atomics on memory Blood doesn't own — confirmed, known

COM objects need thread-safe reference counts in memory that C code also sees. Blood has these operations but keeps them private:

```blood
@c_fn("ce_at") pub fn at(a: u64) -> u64 { std.rt.atomic_fetch_add_at<u64>(a, 1, std.sync.Ordering.AcqRel) }
```

```text
[load] rejected unbound_name: std.rt.atomic_fetch_add_at
```

**Workaround:** a Windows SRW lock around each count (`count` in `src/com/objects.blood`). It works but is slower. It also can't safely free an object that two threads are releasing, so the one shared handler is never freed. A `MutPtr` atomic behind `std.Unsafe` would fix both, which is what [#4157, "Atomic loads and stores through `std.ffi.Ptr`, for memory mapped with `mmap`"](https://github.com/anomalyco/blood/issues/4157) asks for. COM reference counts are another reason to have it.

### No way to embed a file — confirmed, known

The XAML has to be pasted into a Blood string, so editors don't treat it as XAML. Known as [#1547, "No way to put a file of the package into the program at build time"](https://github.com/anomalyco/blood/issues/1547).

### No application manifest — confirmed, known

The package format has no manifest setting, and the linker flag is refused:

```text
'-Wl,/MANIFEST:EMBED' is not allowed in 'ld_flags': a path stays inside its package, and a flag is a language, macro, warning, optimisation or system-dir flag
```

Windows programs use a manifest for sharp text on high-resolution screens and for administrator prompts. **Workaround:** call `SetProcessDpiAwarenessContext` at startup. There's no equivalent for administrator prompts. A [comment on #1162](https://github.com/anomalyco/blood/issues/1162#issuecomment-8080729920) reports the same refusal and suggests letting packages pass a `.res` file.

### Not Blood's fault, but Blood can't help

- **Calling the wrong COM interface crashes.** `ItemsControl.get_Items` returns `IObservableVector`; calling an `IVector` method on it compiled, then crashed with `0xC0000005`. Typed wrappers would prevent this.
- **Guessed enum numbers compile.** See the title bar bug in the README.

## 2. Things that work but aren't documented

All were confirmed on 0.0.26. `blood guide ffi` doesn't mention items 1 and 3. It describes item 2 for exported functions, but not for callback objects. The rest is about Windows, so it isn't in Blood's docs.

1. **`@c_symbol` gives the address of a Blood function.** This is the key to implementing COM objects. Write the function with `@c_fn("name")`, then declare a way to get its address:

   ```blood
   extern service Thunks {
       @c_symbol("ce_invoke") fn invoke() -> std.ffi.CFn<fn(u64, u64, u64) -> i32>
   }
   ```

   Store `Thunks.invoke().raw()` in a table and native code can call it. [#347, "Support zero-C runtime-loaded C-plugin / GDExtension bindings"](https://github.com/anomalyco/blood/issues/347) asks whether filling a table this way is supported. We fill three kinds of table with it in an ordinary exe. That issue asks about a DLL, which we haven't tried.

2. **`std.hot` holds state between callbacks.** Blood has no mutable globals, and #347 lists that as a blocker. When each callback object can carry a number, put the app's state in a `std.hot` box and store its handle in the object. Godot's callbacks take no such number, so this doesn't solve that case.

3. **An empty box blocks re-entry.** Taking the state out while handling an event means events caused by our own changes find nothing and are ignored.

4. **WinUI needs no bootstrap DLL on Windows 11.** `TryCreatePackageDependency` and `AddPackageDependency` in `kernelbase.dll` start the Windows App Runtime for an unpackaged exe.

5. **WinUI-only controls need an `Application` subclass.** `XamlReader.Load` can find them only if the app object answers `IXamlMetadataProvider`. Ours passes those calls to `XamlControlsXamlMetaDataProvider`.

6. **Some classes can't be created directly.** Activating `MicaBackdrop` returns `E_NOTIMPL`; it must be made through its factory's `CreateInstance`.

7. **XAML can bind to a `PropertySet` by key,** as in `{Binding [Target]}`. That avoids writing a data object for list rows.

## 3. Reusing this code

**For a new app, use [winui.blood](https://github.com/shanselman/winui.blood) instead of copying from here.** It has a typed library for COM, WinRT and WinUI, a generator that writes those types from Windows' metadata, samples and a guide.

This app hasn't moved to it. Its own layer in `src/com` came first and has limits that the library was written to avoid:

- The generator, `tools/winmd.cs`, writes only interface IDs and method numbers. Nothing stops you calling a method on the wrong object.
- It doesn't write enum values, so those are typed in by hand.
- Its NuGet and Windows SDK paths are fixed, and it always writes into this app's `credexp` namespaces.
- It treats every enum as `i4` when working out a generic interface's ID. `[Flags]` enums are `u4`, so an ID based on one would be wrong. This app uses none.
- `objects.blood` calls this app's event code by name, and `com.blood` includes its credential and date functions.

The Win32 side is being covered separately: the author of [#5384, "Support C layout features needed for a win32metadata projection"](https://github.com/anomalyco/blood/issues/5384) is generating Blood bindings from Microsoft's `win32metadata`.

## 4. What we shared with the Blood project

Each of these was already an open issue, so the results went there as comments:

| Issue | What we added |
|---|---|
| [#1470, "Windows: programs need VCRUNTIME140.dll, which Windows does not come with"](https://github.com/anomalyco/blood/issues/1470) | [Results](https://github.com/anomalyco/blood/issues/1470#issuecomment-8191347530) for the proposed fix: a clean PC, ARM64, DLLs and C++ libraries |
| [#2383, "Windows: a layer that calls `std.os.lstat_bytes` can't be provided anywhere, though it passes for Linux"](https://github.com/anomalyco/blood/issues/2383) | [A workaround and a smaller example](https://github.com/anomalyco/blood/issues/2383#issuecomment-8191348038) |
| [#4157, "Atomic loads and stores through `std.ffi.Ptr`, for memory mapped with `mmap`"](https://github.com/anomalyco/blood/issues/4157) | [COM reference counts](https://github.com/anomalyco/blood/issues/4157#issuecomment-8191348697) as another use |
| [#347, "Support zero-C runtime-loaded C-plugin / GDExtension bindings"](https://github.com/anomalyco/blood/issues/347) | [What works today](https://github.com/anomalyco/blood/issues/347#issuecomment-8191372289) in an ordinary Windows program |
| [#3764, "Let the root approve `std.Unsafe` for a fetched package, and let a package keep it out of its public API"](https://github.com/anomalyco/blood/issues/3764) | [Why a COM library can't be a package yet](https://github.com/anomalyco/blood/issues/3764#issuecomment-8191371803), from work on winui.blood |
