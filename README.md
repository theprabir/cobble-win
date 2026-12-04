# Cobble

Cobble is a Windows app for talking to an AI assistant from a small box that stays out of your way. It is a Windows port of [Atticus for macOS](https://github.com/SaarthurR/atticus-mac).

**Status: phase 2.** The box, settings, global shortcut, and AI brain bridge work. Real answers stream from Claude Code, Codex, Devin, Pi, or a local OpenAI-compatible server (Ollama, LM Studio, llama.cpp). The app bundles its own Python runtime, so people who install it do not need Python. Dictation and a tray icon are still ahead.

## What works

- A compact always-on-top box, with conversation history and a scrolling thread.
- A system-wide shortcut to show or hide the box: Ctrl+Alt+Space, Ctrl+Shift+Space, or Win+Alt+A.
- Settings for the AI client, shortcut, local server address, optional local model name, and keep-on-top.
- Streaming answers from local model servers, with model discovery and a clear message when the server is unreachable.
- Claude Code, Codex, Devin, and Pi command-line adapters when those tools are installed.
- The Python brain is supervised, restarted if it exits, and killed with the app so it cannot linger.

## Requirements

- Windows 10 (version 1809 or later) or Windows 11, 64-bit
- 4 GB RAM minimum; no GPU required
- An AI client: Claude Code, Codex, Devin, Pi, or a local model server (Ollama, LM Studio, llama.cpp)

The installer includes Python and the .NET runtime. A local model server is separate: install Ollama, LM Studio, or llama.cpp yourself.

## Install

Download `Cobble-Setup-<version>.exe` and run it. The installer is per-user, so it does not ask for administrator rights. It creates Start menu and optional desktop shortcuts.

## Build from source

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) with the Windows targeting pack. Python 3.11 is only needed to test the brain while developing.

```powershell
cd src\Cobble
dotnet build -c Release -p:Platform=x64
```

The executable is written to `src\Cobble\bin\x64\Release\net8.0-windows10.0.19041.0\`. The build copies the brain beside it.

### Make the installer

```powershell
.\scripts\build.ps1
```

This publishes a self-contained app to `dist\app\`, downloads the official Python 3.11.9 embeddable runtime, adds the brain, and compiles `dist\Cobble-Setup-0.1.0.exe` when [Inno Setup 6](https://jrsoftware.org/isdl.php) is installed. Pass `-SkipInstaller` to stop after `dist\app\`.

Settings are stored in `%APPDATA%\Cobble\settings.json`. Logs are written to `%LOCALAPPDATA%\Cobble\cobble.log`. The brain protocol and client overrides are documented in [docs/BRAIN.md](docs/BRAIN.md).

## Local model setup

In Settings, pick **Local model server**, use an address such as `http://localhost:11434`, and optionally type a model name such as `llama3.2`. Leave the model empty to use the first model the server lists.

## Project layout

- `src/Cobble/` — WinUI 3 app (the box, settings, hotkey, and brain bridge)
- `brain/` — standard-library Python brain and tests
- `scripts/build.ps1` — publish and installer build
- `installer/Cobble.iss` — Inno Setup script
- `docs/BRAIN.md` — JSON-lines protocol and client overrides
- `LICENSE` — MIT license for Cobble's code
- `LICENSE-Atticus` — the original Atticus MIT license (SaarthurR)
- `LICENSE-Plip` — the additional MIT license (Hussain) that ships with the original Atticus project

## Credits

- **atticus-mac** by **SaarthurR**, MIT License. Cobble began as a port of this project, and its design, assistant logic, and prompts come from it. Source: https://github.com/SaarthurR/atticus-mac
- **Hussain**, copyright holder of the additional MIT license included with the original Atticus project (see `LICENSE-Plip`).

Cobble's Windows-specific code is MIT licensed (see `LICENSE`).
