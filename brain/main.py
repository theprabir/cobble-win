"""Cobble's Python brain: one JSON object per line on stdin, one per line on stdout."""

import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from cobble_brain.server import run  # noqa: E402


if __name__ == "__main__":
    run()
