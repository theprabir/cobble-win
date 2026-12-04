"""The line protocol the Windows app speaks to the brain."""

from __future__ import annotations

import json
import sys
import threading
import traceback

from . import PROTOCOL_VERSION, __version__
from .errors import BrainError
from .providers import Ask, answer

_WRITE_LOCK = threading.Lock()
_REQUESTS: dict[str, threading.Event] = {}
_REQUESTS_LOCK = threading.Lock()
_SHUTDOWN = threading.Event()


def _write(payload: dict):
    line = json.dumps(payload, ensure_ascii=False) + "\n"
    with _WRITE_LOCK:
        try:
            sys.stdout.write(line)
            sys.stdout.flush()
        except (BrokenPipeError, OSError):
            _SHUTDOWN.set()


def _emit(request_id: str, kind: str, **fields):
    _write({"id": request_id, "type": kind, **fields})


def _ask(request_id: str, body: dict, cancel: threading.Event):
    try:
        ask = Ask(
            text=str(body.get("text") or ""),
            client=str(body.get("client") or "claude"),
            server_url=str(body.get("serverUrl") or "http://localhost:11434"),
            model=str(body.get("model") or ""),
            history=body.get("history") if isinstance(body.get("history"), list) else [],
        )
        text = answer(ask, lambda chunk: _emit(request_id, "delta", text=chunk), cancel)
        if not _SHUTDOWN.is_set():
            _emit(request_id, "done", text=text)
    except BrainError as error:
        _emit(request_id, "error", message=str(error))
    except Exception:
        traceback.print_exc(file=sys.stderr)
        _emit(request_id, "error", message="The AI brain hit an unexpected problem. Try again.")
    finally:
        with _REQUESTS_LOCK:
            _REQUESTS.pop(request_id, None)


def _cancel(request_id: str):
    with _REQUESTS_LOCK:
        event = _REQUESTS.get(request_id)
    if event is not None:
        event.set()


def _handle(line: str):
    try:
        body = json.loads(line)
    except ValueError:
        _write({"type": "error", "message": "The app sent a request Cobble could not read."})
        return
    if not isinstance(body, dict):
        return

    kind = body.get("type")
    if kind == "ping":
        _write({"type": "pong"})
        return
    if kind == "shutdown":
        _SHUTDOWN.set()
        return
    if kind == "cancel":
        _cancel(str(body.get("id") or ""))
        return
    if kind != "ask":
        _write({"type": "error", "message": "Unknown brain request."})
        return

    request_id = str(body.get("id") or "")
    if not request_id:
        _write({"type": "error", "message": "The app sent a request without an id."})
        return
    cancel = threading.Event()
    with _REQUESTS_LOCK:
        _REQUESTS[request_id] = cancel
    thread = threading.Thread(
        target=_ask,
        args=(request_id, body, cancel),
        daemon=True,
        name=f"cobble-ask-{request_id[:8]}",
    )
    thread.start()


def run():
    try:
        sys.stdin.reconfigure(encoding="utf-8", errors="replace")
        sys.stdout.reconfigure(encoding="utf-8", line_buffering=True)
        sys.stderr.reconfigure(encoding="utf-8", errors="replace")
    except (AttributeError, ValueError):
        pass

    _write(
        {
            "type": "ready",
            "version": __version__,
            "protocol": PROTOCOL_VERSION,
            "python": sys.version.split()[0],
        }
    )

    try:
        for line in sys.stdin:
            line = line.strip()
            if not line:
                continue
            _handle(line)
            if _SHUTDOWN.is_set():
                break
    except KeyboardInterrupt:
        pass
    finally:
        _SHUTDOWN.set()
        with _REQUESTS_LOCK:
            for event in _REQUESTS.values():
                event.set()
            _REQUESTS.clear()
