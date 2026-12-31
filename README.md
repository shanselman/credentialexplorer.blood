# credentialexplorer.blood

An experimental port of [Credential Explorer](https://github.com/shanselman/CredentialExplorer) from C# and WinUI 3 to [Blood](https://github.com/anomalyco/blood), built to compare the two.

Blood is pre-alpha. This is an experiment, not a replacement for Credential Explorer. To manage your credentials, use the original.

**Want to write your own Windows app in Blood?** Start from [winui.blood](https://github.com/shanselman/winui.blood), which has samples, a guide and a typed library. It grew out of this port. This app still uses its own earlier COM layer, which is harder to use safely.

![The Blood app in dark mode, showing a synthetic list of 163 Windows credentials and the details of one](docs/images/blood-dark.png)

Every entry in these screenshots is synthetic.

## Is Blood better for this app?

**Not overall.** The Blood version builds faster and starts a little sooner. Its own download is tiny, but only people who already have the Windows App Runtime save anything: without it, the C# app is the smaller download. Blood also took about 60% more code, much of it hand-written COM where a mistake crashes the app instead of failing to compile. C# is still the better choice for a WinUI app you intend to maintain.

What the experiment does show is that Blood can write a real WinUI 3 app today with no C files. This window uses the same Microsoft controls as the original, not lookalikes.

## Results

| | Blood | C#, needs .NET installed | C#, as shipped |
|---|---:|---:|---:|
| The app itself (zip or MSIX) | **0.29 MB** | 34 MB | 96 MB |
| Windows App Runtime | separate | separate | included |
| .NET 10 | not needed | separate | included |
| Total download if the runtime is already installed | **0.29 MB** | 34 MB, plus .NET if missing | 96 MB |
| Total download if it isn't | 126 MB | 159 MB, plus .NET if missing | **96 MB** |
| Start to usable window, median | **793 ms** | 926 ms | 960 ms |
| Fastest and slowest of 15 | 685–1,207 ms | 853–1,333 ms | 920–1,093 ms |
| Memory only this app uses | **39 MB** | 45 MB | 45 MB |
| Total memory, including shared files | **119 MB** | 162 MB | 161 MB |

| Build time, median of 5 | Blood | C# |
|---|---:|---:|
| Clean | **6.7 s** | 10.4 s (24.0 s to publish) |
| After a one-line edit | **1.7 s** | 8.4 s |
| Nothing changed | **0.7 s** | 8.7 s |

| Lines, without blanks and comments | Blood | C# |
|---|---:|---:|
| Rules and view model | 430 | 430 |
| Windows and Credential Locker access | 266 | 194 |
| Window code | 543 | 218 |
| XAML | 351 | 403 |
| COM layer, written by hand | 439 | 0 |
| **Total written by hand** | **2,029** | **1,245** |
| COM bindings, generated | 149 | generated during the build |
| Tests | 273 | 224 |

The binding generator is another 265 lines (202 of C#, 63 of input). It runs only during development.

### How to read these numbers

- **Download size depends on the PC.** Microsoft's x64 installer for the Windows App Runtime is 125 MB. Apps share the runtime, so some people already have it. The C# app avoids the question by including its own copy.
- **WinUI is most of the cost.** Both apps load the same WinUI, which is why startup and memory are close. A fully trimmed, self-contained C# build narrows the startup gap further, to 898 ms.
- **The C# download could shrink.** Two machine learning files the app never uses, `onnxruntime.dll` and `DirectML.dll`, make up 40 MB of its unpacked size. They come with the full Windows App SDK package.
- **NativeAOT would be the closest C# rival.** The C# app compiles that way to a 6.2 MB exe, but it crashes at startup. One small fix wasn't enough, so there are no speed figures for it.

### How it was measured

- Startup and memory: Windows Sandbox on an Intel Core i9-13900K with an RTX 5090, using demo mode in both apps. 15 rounds in random order, after one warm-up round. "Usable" means the 163-entry count can be read through UI Automation. Virtualized results will differ from a normal desktop.
- Builds: the same PC outside the sandbox, with packages already downloaded. Each clean Blood build started with an empty compiler cache.
- The C# app was measured at commit [`3d6116d`](https://github.com/shanselman/CredentialExplorer/commit/3d6116d), before v0.1.1.
- Versions: Blood 0.0.26, .NET 10, Windows App SDK 2.5.1 for C#, Windows App Runtime 2.7.2 for both.
- "C#, needs .NET installed" is an unpackaged ReadyToRun build. "As shipped" uses the original release script's settings; its size is the real MSIX, and its speed comes from an unpackaged build with the same settings.
- Sizes: 1 MB is 1,000,000 bytes for downloads and files. Memory uses 1,048,576. The installer is [version 2.7 for x64](https://aka.ms/windowsappsdk/2.7/latest/windowsappruntimeinstall-x64.exe), checked on 2026-12-29.
- `scripts/measure.ps1` reproduces the startup and memory figures.

## Same behavior?

The original's own UI test script, unchanged, gives the same result for both apps: 19 of 20 checks pass. The one failure is identical: the test tool's mouse clicks don't reach WinUI in either app. The empty and failure demo modes pass too.

![The original C# app in the same state](docs/images/csharp-dark.png)

*The C# original in the same state.*

![The Blood app's Web / Credential Locker tab with two synthetic entries](docs/images/blood-web.png)

*The Credential Locker tab in Blood, which uses the WinRT `PasswordVault` class outside demo mode.*

**One bug found along the way.** In the version we compared, pressing Shift+F10 on a row that had focus but wasn't selected opened the menu for the *selected* row. This port opens it for the focused row. The C# app does too, as of [v0.1.1](https://github.com/shanselman/CredentialExplorer/releases/tag/v0.1.1).

**Not verified:** right-clicking with a real mouse. The code behind it was tested with a forced position, and the keyboard menu was tested fully.

**Different from the original:**

- Needs Windows 11, because it starts the Windows App Runtime with a Windows 11 feature. This has been tried only on Windows 11 x64.
- No MSIX package, signing, release pipeline or ARM64 build.
- The user interface is parsed when the app starts, so XAML mistakes appear at run time instead of build time.

## What was harder in Blood

- **No WinRT or COM support.** Interface IDs, method numbers, event handlers and the `Application` subclass are all built by hand in `src/com`. [winui.blood](https://github.com/shanselman/winui.blood) now does most of this for new apps.
- **Nothing checks COM calls.** Calling a method on the wrong interface compiled without complaint and crashed the app.
- **Guessed values go unnoticed.** A wrong number for the title bar theme gave a light title bar in dark mode. Only comparing screenshots caught it.
- **Finished programs need a file Windows doesn't include.** On a clean PC the exe won't start without `VCRUNTIME140.dll`, so `scripts/publish.ps1` puts a copy beside it. This is a known Blood issue: [#1470, "Windows: programs need VCRUNTIME140.dll, which Windows does not come with"](https://github.com/anomalyco/blood/issues/1470).

What was better: compiler errors were precise, tests can swap in a fake Windows so none can touch a real credential, and Blood makes each function declare the system access it uses.

[docs/blood-on-windows.md](docs/blood-on-windows.md) has the details, small reproductions, and which parts another app could reuse.

## Safety

These rules carry over from the original:

- **Secrets are never read.** The Windows record includes the address of the secret, but no code follows it. `Retrieve`, `RetrievePassword` and `Password` have no bindings at all.
- **Username edits keep the existing secret.** They use `CRED_PRESERVE_CREDENTIAL_BLOB` and are refused if the entry changed since you saw it.
- **Removal is one entry at a time,** and Cancel is the default.
- **Demo mode never opens a real store.** It uses in-memory data instead.

![The username dialog, which explains that the secret is kept and defaults to Cancel](docs/images/blood-edit.png)

Tests write and delete only through fakes. Editing and removing a *real* credential from this version has never been tried, by design. Reading both real stores was checked once, reporting only success.

## Build and run

> [!WARNING]
> **Without `--demo`, the app opens your real credentials.** It shows their names and usernames, never passwords, and its Edit and Remove buttons work on them. Use `--demo` to try it out, and always for screenshots or screen sharing.

You need:

- Windows 11
- [Blood 0.0.28](https://github.com/anomalyco/blood/releases/tag/v0.0.28)
- Visual Studio with the C++ tools and Clang
- [Windows App Runtime 2.5.1 or newer](https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads)
- PowerShell 7, for the scripts

```powershell
git clone https://github.com/shanselman/credentialexplorer.blood
cd credentialexplorer.blood
blood check
blood test
.\scripts\publish.ps1
.\publish\CredentialExplorer.exe --demo
```

Every pull request runs `blood check` and `blood test` automatically. Nothing there opens a window, so try the app yourself with `--demo`.

| Option | What it does |
|---|---|
| none | **Opens your real credentials.** See the warning above |
| `--demo` | 163 Windows and 2 Credential Locker sample entries |
| `--demo-empty`, `--demo-failure` | An empty store, or one that can't be read |
| `--native-readonly` | Reads both real stores and prints only success or an error code (redirect stderr to see it) |

## Layout

| Path | Contents |
|---|---|
| `src/core` | Credential rules, sample data and the view model, with no Windows code |
| `src/native` | `CredEnumerateW` and friends, `PasswordVault`, background work |
| `src/com` | COM and WinRT calls, event handlers, runtime startup, generated bindings |
| `src/ui` | XAML and the window |
| `tools` | Reads Windows metadata to generate `src/com/abi.blood` |
| `scripts` | Publishing and measurement |

## License

[MIT](LICENSE)
