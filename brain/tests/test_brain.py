"""Tests for the brain protocol and its two provider shapes. No network beyond localhost."""

from __future__ import annotations

import http.server
import json
import os
import subprocess
import sys
import tempfile
import threading
import unittest
import urllib.parse

HERE = os.path.dirname(os.path.abspath(__file__))
BRAIN = os.path.dirname(HERE)
MAIN = os.path.join(BRAIN, "main.py")
sys.path.insert(0, BRAIN)

from cobble_brain import providers  # noqa: E402


class FakeServer(http.server.ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = True

    def __init__(self, address=("127.0.0.1", 0)):
        super().__init__(address, FakeHandler)
        self.requests = []


class FakeHandler(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        parsed = urllib.parse.urlparse(self.path)
        if parsed.path.endswith("/models"):
            self._json({"data": [{"id": "fake-model"}]})
            return
        self._json({"error": {"message": "not found"}}, 404)

    def do_POST(self):
        length = int(self.headers.get("Content-Length") or 0)
        body = json.loads(self.rfile.read(length) or b"{}")
        self.server.requests.append((self.path, body))
        if body.get("stream") is not True:
            self._json({"choices": [{"message": {"content": "Hello"}}]})
            return

        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream")
        self.send_header("Cache-Control", "no-cache")
        self.end_headers()
        for chunk in ("Hel", "lo"):
            event = {"choices": [{"delta": {"content": chunk}}]}
            self.wfile.write(("data: " + json.dumps(event) + "\n\n").encode("utf-8"))
            self.wfile.flush()
        self.wfile.write(b"data: [DONE]\n\n")
        self.wfile.flush()

    def _json(self, payload, status=200):
        body = json.dumps(payload).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)


def start_brain(env=None):
    merged = dict(os.environ)
    merged["PYTHONUTF8"] = "1"
    if env:
        merged.update(env)
    process = subprocess.Popen(
        [sys.executable, MAIN],
        cwd=BRAIN,
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        text=True,
        encoding="utf-8",
        errors="replace",
        env=merged,
    )
    ready = json.loads(process.stdout.readline())
    return process, ready


def stop_brain(process):
    try:
        process.stdin.write('{"type": "shutdown"}\n')
        process.stdin.flush()
        process.wait(timeout=5)
    except (OSError, subprocess.TimeoutExpired):
        process.kill()
        process.wait(timeout=5)
    finally:
        for stream in (process.stdin, process.stdout, process.stderr):
            try:
                stream.close()
            except OSError:
                pass


def ask(process, payload, timeout=10):
    process.stdin.write(json.dumps(payload) + "\n")
    process.stdin.flush()
    lines = []
    while True:
        line = process.stdout.readline()
        if not line:
            raise AssertionError("brain closed stdout while answering")
        event = json.loads(line)
        lines.append(event)
        if event.get("type") in ("done", "error"):
            return lines, event


class ProtocolTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.server = FakeServer()
        cls.thread = threading.Thread(target=cls.server.serve_forever, daemon=True)
        cls.thread.start()
        cls.base = f"http://127.0.0.1:{cls.server.server_address[1]}"

    @classmethod
    def tearDownClass(cls):
        cls.server.shutdown()
        cls.server.server_close()

    def test_ready_and_ping(self):
        process, ready = start_brain()
        try:
            self.assertEqual(ready["type"], "ready")
            self.assertEqual(ready["protocol"], 1)
            process.stdin.write('{"type": "ping"}\n')
            process.stdin.flush()
            self.assertEqual(json.loads(process.stdout.readline())["type"], "pong")
        finally:
            stop_brain(process)

    def test_local_streams_and_discovers_model(self):
        process, _ = start_brain()
        try:
            lines, final = ask(
                process,
                {
                    "id": "a1",
                    "type": "ask",
                    "text": "Say hello",
                    "client": "local",
                    "serverUrl": self.base,
                },
            )
        finally:
            stop_brain(process)
        self.assertEqual(final["type"], "done")
        self.assertEqual(final["text"], "Hello")
        self.assertEqual("".join(row.get("text", "") for row in lines if row["type"] == "delta"), "Hello")
        _, request = self.server.requests[-1]
        self.assertEqual(request["model"], "fake-model")
        self.assertEqual(request["messages"][-1], {"role": "user", "content": "Say hello"})

    def test_local_reports_unreachable_server(self):
        process, _ = start_brain()
        try:
            _, final = ask(
                process,
                {
                    "id": "a2",
                    "type": "ask",
                    "text": "hi",
                    "client": "local",
                    "serverUrl": "http://127.0.0.1:9",
                    "model": "fake-model",
                },
            )
        finally:
            stop_brain(process)
        self.assertEqual(final["type"], "error")
        self.assertIn("could not reach", final["message"])

    def test_cli_override_streams(self):
        with tempfile.TemporaryDirectory() as folder:
            script = os.path.join(folder, "fake_cli.py")
            with open(script, "w", encoding="utf-8") as handle:
                handle.write("import sys\nprint('hello from cli')\n")
            command = f'"{sys.executable}" "{script}"'
            process, _ = start_brain({"COBBLE_CLAUDE_COMMAND": command})
            try:
                lines, final = ask(
                    process,
                    {
                        "id": "a3",
                        "type": "ask",
                        "text": "hi",
                        "client": "claude",
                    },
                )
            finally:
                stop_brain(process)
        self.assertEqual(final["type"], "done")
        self.assertIn("hello from cli", final["text"])
        self.assertEqual("".join(row.get("text", "") for row in lines if row["type"] == "delta").strip(), "hello from cli")

    def test_missing_cli_is_a_clear_error(self):
        process, _ = start_brain({"COBBLE_CLAUDE_COMMAND": "cobble-does-not-exist {prompt}"})
        try:
            _, final = ask(
                process,
                {"id": "a4", "type": "ask", "text": "hi", "client": "claude"},
            )
        finally:
            stop_brain(process)
        self.assertEqual(final["type"], "error")
        self.assertIn("not installed", final["message"])

    def test_empty_text(self):
        process, _ = start_brain()
        try:
            _, final = ask(process, {"id": "a5", "type": "ask", "text": "  ", "client": "local"})
        finally:
            stop_brain(process)
        self.assertEqual(final["type"], "error")
        self.assertIn("Type a request first", final["message"])


class ProviderHelpers(unittest.TestCase):
    def test_chat_url(self):
        self.assertEqual(providers.chat_url("http://localhost:11434"), "http://localhost:11434/v1/chat/completions")
        self.assertEqual(providers.chat_url("http://localhost:11434/"), "http://localhost:11434/v1/chat/completions")
        self.assertEqual(providers.chat_url("http://localhost:11434/v1"), "http://localhost:11434/v1/chat/completions")
        self.assertEqual(
            providers.chat_url("http://localhost:11434/v1/chat/completions"),
            "http://localhost:11434/v1/chat/completions",
        )

    def test_models_url(self):
        self.assertEqual(providers.models_url("http://localhost:11434"), "http://localhost:11434/v1/models")
        self.assertEqual(providers.models_url("http://localhost:11434/v1/chat/completions"), "http://localhost:11434/v1/models")

    def test_rejects_non_http(self):
        with self.assertRaises(providers.BrainError):
            providers.chat_url("file:///etc/passwd")

    def test_event_text_shapes(self):
        self.assertEqual(
            providers._event_text({"choices": [{"delta": {"content": "a"}}]}),
            "a",
        )
        self.assertEqual(
            providers._event_text({"choices": [{"message": {"content": [{"type": "text", "text": "b"}]}}]}),
            "b",
        )
        self.assertEqual(
            providers._event_text({"type": "content_block_delta", "delta": {"text": "c"}}),
            "c",
        )
        with self.assertRaises(providers.BrainError):
            providers._event_text({"error": {"message": "boom"}})


if __name__ == "__main__":
    unittest.main()
