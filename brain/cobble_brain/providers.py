"""The AI clients Cobble can talk to.

Local model servers use the OpenAI-compatible chat endpoint every local server
(Ollama, LM Studio, llama.cpp, vLLM) exposes. The CLI clients are thin adapters:
Cobble asks the client the same question a person would, and shows its answer.
"""

from __future__ import annotations

import json
import os
import queue
import re
import shlex
import shutil
import subprocess
import sys
import threading
import urllib.error
import urllib.parse
import urllib.request
from dataclasses import dataclass, field

from .errors import BrainError

SYSTEM_PROMPT = (
    "You are Cobble, a small Windows desktop assistant. Answer the user's request "
    "directly and concisely. Prefer short plain sentences. Do not claim to have done "
    "something on the computer that you did not do. If you are unsure, say so."
)

MAX_TEXT = 200_000
MAX_HISTORY = 20
HTTP_TIMEOUT = 180
CLI_TIMEOUT = 600

_ANSI = re.compile(r"\x1b\[[0-?]*[ -/]*[@-~]")


class _RetryWithoutStream(Exception):
    pass


@dataclass
class Ask:
    text: str
    client: str = "claude"
    server_url: str = "http://localhost:11434"
    model: str = ""
    history: list[dict] = field(default_factory=list)


def answer(ask: Ask, emit, cancel: threading.Event) -> str:
    """Runs one request. emit(kind, text) streams progress; returns the final text."""
    text = " ".join(str(ask.text or "").split())
    if not text:
        raise BrainError("Type a request first.")
    if len(text) > MAX_TEXT:
        raise BrainError("That request is too long. Shorten it and try again.")

    if ask.client == "local":
        return local_answer(ask, emit, cancel)
    return cli_answer(ask, emit, cancel)


# --------------------------------------------------------------------------- local


def _clean_base(url: str) -> str:
    base = str(url or "").strip().rstrip("/")
    parsed = urllib.parse.urlparse(base)
    if parsed.scheme not in ("http", "https") or not parsed.hostname:
        raise BrainError("Enter a full local server address such as http://localhost:11434.")
    return base


def chat_url(base: str) -> str:
    base = _clean_base(base)
    if base.endswith("/chat/completions"):
        return base
    if base.endswith("/v1"):
        return base + "/chat/completions"
    return base + "/v1/chat/completions"


def models_url(base: str) -> str:
    base = _clean_base(base)
    if base.endswith("/chat/completions"):
        base = base[: -len("/chat/completions")]
    if base.endswith("/v1"):
        return base + "/models"
    return base + "/v1/models"


def _request_json(url: str, payload: dict | None, timeout: int, accept: str = "application/json"):
    data = None if payload is None else json.dumps(payload).encode("utf-8")
    request = urllib.request.Request(
        url,
        data=data,
        headers={
            "Content-Type": "application/json",
            "Accept": accept,
            "User-Agent": "Cobble/0.1",
        },
        method="POST" if data is not None else "GET",
    )
    return urllib.request.urlopen(request, timeout=timeout)


def discover_model(base: str) -> str:
    """The first model a local server names. An empty list is not an error here."""
    try:
        with _request_json(models_url(base), None, 4) as response:
            found = json.load(response)
    except (OSError, ValueError, urllib.error.HTTPError):
        return ""
    for row in found.get("data", []) if isinstance(found, dict) else []:
        if isinstance(row, dict) and isinstance(row.get("id"), str) and row["id"].strip():
            return row["id"].strip()
    return ""


def _message_text(value) -> str:
    """Text from a message/delta content value that can be a string or a list of parts."""
    if isinstance(value, str):
        return value
    if isinstance(value, list):
        parts = []
        for part in value:
            if isinstance(part, dict) and isinstance(part.get("text"), str):
                parts.append(part["text"])
        return "".join(parts)
    return ""


def _event_text(event: dict) -> str:
    if not isinstance(event, dict):
        return ""
    if isinstance(event.get("error"), (dict, str)):
        error = event["error"]
        message = error.get("message") if isinstance(error, dict) else error
        raise BrainError(str(message or "The local server reported an error."))
    choices = event.get("choices")
    if isinstance(choices, list) and choices and isinstance(choices[0], dict):
        choice = choices[0]
        for key in ("delta", "message"):
            if isinstance(choice.get(key), dict):
                found = _message_text(choice[key].get("content"))
                if found:
                    return found
        if isinstance(choice.get("text"), str):
            return choice["text"]
    # Anthropic-style streams are accepted too, for servers that speak that shape.
    if event.get("type") == "content_block_delta" and isinstance(event.get("delta"), dict):
        return _message_text(event["delta"].get("text"))
    if isinstance(event.get("content"), list):
        return _message_text(event["content"])
    return ""


def _complete_text(payload) -> str:
    for event in payload if isinstance(payload, list) else [payload]:
        if isinstance(event, dict):
            if event.get("type") == "message" and isinstance(event.get("content"), list):
                return _message_text(event["content"])
            found = _event_text(event)
            if found:
                return found
    return ""


def _post_stream(url: str, payload: dict, emit, cancel: threading.Event) -> str:
    request = urllib.request.Request(
        url,
        data=json.dumps(payload).encode("utf-8"),
        headers={
            "Content-Type": "application/json",
            "Accept": "text/event-stream",
            "User-Agent": "Cobble/0.1",
        },
        method="POST",
    )
    with urllib.request.urlopen(request, timeout=HTTP_TIMEOUT) as response:
        content_type = (response.headers.get("Content-Type") or "").lower()
        if "text/event-stream" not in content_type:
            # Some servers ignore "stream": true and return one JSON document.
            body = response.read()
            try:
                data = json.loads(body)
            except ValueError as error:
                raise BrainError("The local server sent a response Cobble could not read.") from error
            text = _complete_text(data)
            if not text:
                raise BrainError("The local server returned an empty answer.")
            emit(text)
            return text

        full: list[str] = []
        for raw in response:
            if cancel.is_set():
                raise BrainError("Stopped.")
            line = raw.decode("utf-8", "replace").strip()
            if not line:
                continue
            if line.startswith("data:"):
                line = line[5:].strip()
            if line == "[DONE]":
                break
            if not line.startswith("{"):
                continue
            try:
                event = json.loads(line)
            except ValueError:
                continue
            text = _event_text(event)
            if text:
                full.append(text)
                emit(text)
        joined = "".join(full)
        if not joined:
            raise BrainError("The local server returned an empty answer.")
        return joined


def _post_complete(url: str, payload: dict, emit):
    with _request_json(url, payload, HTTP_TIMEOUT) as response:
        try:
            data = json.load(response)
        except ValueError as error:
            raise BrainError("The local server sent a response Cobble could not read.") from error
    text = _complete_text(data)
    if not text:
        raise BrainError("The local server returned an empty answer.")
    emit(text)
    return text


def _http_message(error: urllib.error.HTTPError) -> str:
    try:
        body = error.read(1200).decode("utf-8", "replace").strip()
    except OSError:
        body = ""
    if body:
        try:
            parsed = json.loads(body)
            if isinstance(parsed, dict):
                inner = parsed.get("error")
                if isinstance(inner, dict) and inner.get("message"):
                    body = str(inner["message"])
                elif isinstance(inner, str):
                    body = inner
        except ValueError:
            pass
        body = " ".join(body.split())[:300]
    return f"The local server returned HTTP {error.code}" + (f": {body}" if body else ".")


def local_answer(ask: Ask, emit, cancel: threading.Event) -> str:
    base = _clean_base(ask.server_url)
    model = str(ask.model or "").strip() or discover_model(base)
    if not model:
        raise BrainError(
            "The local server did not name a model. Type the model name in Settings, "
            "for example llama3.2 or qwen2.5."
        )

    messages = [{"role": "system", "content": SYSTEM_PROMPT}]
    for turn in (ask.history or [])[-MAX_HISTORY:]:
        if not isinstance(turn, dict):
            continue
        role, text = turn.get("role"), turn.get("text")
        if role in ("user", "assistant") and isinstance(text, str) and text.strip():
            messages.append({"role": role, "content": text.strip()[:20_000]})
    messages.append({"role": "user", "content": ask.text.strip()})

    url = chat_url(base)
    payload = {"model": model, "messages": messages, "stream": True, "temperature": 0.4}
    try:
        return _post_stream(url, payload, lambda text: emit(text), cancel)
    except urllib.error.HTTPError as error:
        if error.code in (400, 415, 422) and not cancel.is_set():
            non_stream = {**payload, "stream": False}
            try:
                return _post_complete(url, non_stream, lambda text: emit(text))
            except urllib.error.HTTPError as retry:
                raise BrainError(_http_message(retry)) from retry
            except urllib.error.URLError as retry:
                raise BrainError(_url_message(retry)) from retry
        raise BrainError(_http_message(error)) from error
    except urllib.error.URLError as error:
        raise BrainError(_url_message(error)) from error
    except OSError as error:
        raise BrainError(f"Cobble lost the connection to the local server: {error}") from error


def _url_message(error: urllib.error.URLError) -> str:
    reason = getattr(error, "reason", error)
    return (
        f"Cobble could not reach the local server ({reason}). "
        "Check that it is running and that the address in Settings is right."
    )


# --------------------------------------------------------------------------- CLI


CLI_COMMANDS = {
    "claude": ["claude", "-p", "{prompt}", "--output-format", "text"],
    "codex": ["codex", "exec", "--skip-git-repo-check", "{prompt}"],
    "devin": ["devin", "-p", "{prompt}"],
    "pi": ["pi", "-p", "{prompt}"],
}

CLI_NAMES = {
    "claude": "Claude Code",
    "codex": "Codex",
    "devin": "Devin",
    "pi": "Pi",
}


def _flatten(ask: Ask) -> str:
    lines = [SYSTEM_PROMPT, "", "Conversation so far:"]
    for turn in (ask.history or [])[-MAX_HISTORY:]:
        if not isinstance(turn, dict):
            continue
        role, text = turn.get("role"), turn.get("text")
        if role in ("user", "assistant") and isinstance(text, str) and text.strip():
            lines.append(("User: " if role == "user" else "Cobble: ") + text.strip()[:20_000])
    lines += ["", "User: " + ask.text.strip()]
    return "\n".join(lines)


def _split_command(template: str) -> list[str]:
    """Split a user-supplied command, keeping Windows paths intact."""
    parts = shlex.split(template, posix=False)
    clean = []
    for part in parts:
        if len(part) >= 2 and part[0] == part[-1] and part[0] in ('"', "'"):
            part = part[1:-1]
        if part:
            clean.append(part)
    return clean


def cli_argv(client: str, prompt: str) -> list[str]:
    template = os.environ.get(f"COBBLE_{client.upper()}_COMMAND", "").strip()
    if template:
        parts = _split_command(template)
    else:
        parts = list(CLI_COMMANDS.get(client) or [])
    if not parts:
        raise BrainError(f"{CLI_NAMES.get(client, client)} is not supported by this build.")
    if any("{prompt}" in part for part in parts):
        return [part.replace("{prompt}", prompt) for part in parts]
    return [*parts, prompt]


def _no_window() -> int:
    return getattr(subprocess, "CREATE_NO_WINDOW", 0) if sys.platform == "win32" else 0


def _reader(stream, sink: queue.Queue):
    try:
        for line in iter(stream.readline, ""):
            sink.put(line)
    except (OSError, ValueError):
        pass
    finally:
        sink.put(None)


def cli_answer(ask: Ask, emit, cancel: threading.Event) -> str:
    name = CLI_NAMES.get(ask.client, ask.client)
    argv = cli_argv(ask.client, _flatten(ask))
    executable = shutil.which(argv[0])
    if not executable:
        raise BrainError(
            f"{name} is not installed or is not on PATH. Install it, or pick another "
            "AI client in Settings."
        )

    try:
        process = subprocess.Popen(
            [executable, *argv[1:]],
            stdin=subprocess.DEVNULL,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            text=True,
            encoding="utf-8",
            errors="replace",
            creationflags=_no_window(),
        )
    except OSError as error:
        raise BrainError(f"Cobble could not start {name}: {error}") from error

    lines: queue.Queue = queue.Queue()
    errors: list[str] = []

    def read_stdout():
        _reader(process.stdout, lines)

    def read_stderr():
        try:
            for line in iter(process.stderr.readline, ""):
                if len(errors) < 80:
                    errors.append(line.rstrip())
        except (OSError, ValueError):
            pass

    threading.Thread(target=read_stdout, daemon=True, name="cobble-cli-out").start()
    threading.Thread(target=read_stderr, daemon=True, name="cobble-cli-err").start()

    full = []
    started = threading.Event()
    while True:
        if cancel.is_set():
            process.kill()
            raise BrainError("Stopped.")
        if not started.is_set() and process.poll() is None:
            started.set()
            threading.Timer(CLI_TIMEOUT, _stop_if_running, args=(process, cancel)).start()
        try:
            line = lines.get(timeout=0.25)
        except queue.Empty:
            if process.poll() is not None:
                break
            continue
        if line is None:
            break
        line = _ANSI.sub("", line)
        if line:
            full.append(line)
            emit(line)

    try:
        process.wait(timeout=5)
    except subprocess.TimeoutExpired:
        process.kill()

    text = "".join(full).strip()
    if process.returncode:
        detail = " ".join(" ".join(errors).split())[:400]
        if detail:
            detail = ": " + detail
        raise BrainError(f"{name} stopped with exit code {process.returncode}{detail}")
    if not text:
        detail = " ".join(" ".join(errors).split())[:400]
        if detail:
            raise BrainError(f"{name} returned no answer: {detail}")
        raise BrainError(f"{name} returned an empty answer.")
    return text


def _stop_if_running(process, cancel):
    if process.poll() is None:
        cancel.set()
        try:
            process.kill()
        except OSError:
            pass
