# Cobble's AI brain

Cobble keeps the interface (C#/WinUI) and the assistant (Python) in separate
processes. The app starts the brain once, talks to it over stdin/stdout, and stops
it when the box closes. If the brain exits, the next request starts it again.

The brain uses only the Python standard library, so the installer can ship the
small official embeddable runtime: the user does not need Python installed.

## Protocol

One JSON object per line. The app sends:

```json
{"id":"a1","type":"ask","text":"Say hello","client":"local",
 "serverUrl":"http://localhost:11434","model":"llama3.2",
 "history":[{"role":"user","text":"Earlier question"}]}
```

Optional control messages are `{"type":"ping"}`, `{"type":"cancel","id":"a1"}`,
and `{"type":"shutdown"}`.

The brain writes:

```json
{"type":"ready","version":"0.1.0","protocol":1,"python":"3.11.9"}
{"id":"a1","type":"delta","text":"Hel"}
{"id":"a1","type":"done","text":"Hello"}
{"id":"a1","type":"error","message":"The local server returned HTTP 404."}
{"type":"pong"}
```

A request gets zero or more `delta` messages, then exactly one `done` or
`error`. `done.text` is the complete answer. The app also joins deltas, so a
client that does not stream still works.

## Clients

- `local` — calls an OpenAI-compatible `/v1/chat/completions` endpoint with
  `stream: true`. If the server lists no model, the model field in Settings is
  used; otherwise the first model from `/v1/models` is used. A server that
  ignores streaming or rejects it is retried without streaming.
- `claude`, `codex`, `devin`, `pi` — run the matching command-line client if it
  is on `PATH`. Prompts are passed as one argument, never through a shell. The
  command can be overridden for a non-standard install:

  ```powershell
  $env:COBBLE_CLAUDE_COMMAND = 'C:\Tools\claude.exe -p {prompt} --output-format text'
  ```

  Without `{prompt}`, the prompt is appended as the last argument. If the
  executable is missing, the box says which client is not installed instead of
  failing silently.

## Development

Run the tests with the normal interpreter:

```powershell
python -m unittest discover -s brain\tests -v
```

The app looks for the brain in this order:

1. `COBBLE_BRAIN_PYTHON` + `COBBLE_BRAIN_SCRIPT`
2. `runtime\python.exe` + `brain\main.py` beside the app
3. `brain\main.py` in the source tree with `python` on `PATH`

## Packaging

`scripts\build.ps1` publishes the app, downloads the Python 3.11.9 embeddable
zip, adds the brain, and compiles the installer when Inno Setup 6 is available.
The output is:

- `dist\app\` — portable app
- `dist\Cobble-Setup-<version>.exe` — per-user installer

The brain is assigned to a kill-on-close Windows job, so it cannot keep running
after Cobble exits or crashes.
