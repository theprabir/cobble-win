# Cobble

Cobble is a Windows app for talking to an AI assistant from a small box that stays out of your way. It is a Windows port of [Atticus for macOS](https://github.com/SaarthurR/atticus-mac).

**Status: early development.** The new Windows interface (phase 1) is in place. The AI brain bridge, dictation, system-wide shortcut, tray icon, and installer are not finished yet.

## Requirements

- Windows 10 (version 1809 or later) or Windows 11, 64-bit
- 4 GB RAM minimum; no GPU required
- An AI client: Claude Code, Codex, Devin, Pi, or a local model server (Ollama, LM Studio, llama.cpp)

## Build from source

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) with the Windows targeting pack.

```powershell
cd src\Cobble
dotnet build -c Release -p:Platform=x64
```

The executable is written to `src\Cobble\bin\x64\Release\net8.0-windows10.0.19041.0\`.

Settings are stored in `%APPDATA%\Cobble\settings.json`. Logs are written to `%LOCALAPPDATA%\Cobble\cobble.log`.

## Project layout

- `src/Cobble/` — WinUI 3 app (the box window, settings window, and settings storage)
- `LICENSE` — MIT license for Cobble's code
- `LICENSE-Atticus` — the original Atticus MIT license (SaarthurR)
- `LICENSE-Plip` — the additional MIT license (Hussain) that ships with the original Atticus project

## Credits

- **Atticus for macOS** by **SaarthurR**, MIT License. Cobble began as a port of this project, and its design, assistant logic, and prompts come from it. Source: https://github.com/SaarthurR/atticus-mac
- **Hussain**, copyright holder of the additional MIT license included with the original Atticus project (see `LICENSE-Plip`).

Cobble's Windows-specific code is MIT licensed (see `LICENSE`).
