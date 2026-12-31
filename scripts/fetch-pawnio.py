"""Fetch official, unmodified PawnIO setup, pinned by release SHA256.
Build only; the app never downloads a driver at runtime.
"""
from pathlib import Path
import hashlib
import os
import tempfile
import urllib.request

URL = "https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe"
SHA256 = "1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032"
SIZE = 3410960
target = Path(__file__).resolve().parents[1] / "src/SysPulseMonitor/Resources/PawnIO_setup.exe"

def verified(path):
    return path.is_file() and path.stat().st_size == SIZE and hashlib.sha256(path.read_bytes()).hexdigest() == SHA256

if not verified(target):
    target.parent.mkdir(parents=True, exist_ok=True)
    fd, name = tempfile.mkstemp(prefix=".pawnio-", dir=target.parent)
    temp = Path(name)
    try:
        with os.fdopen(fd, "wb") as file:
            with urllib.request.urlopen(URL, timeout=120) as response:
                # At most one byte beyond the expected pinned artifact size.
                file.write(response.read(SIZE + 1))
        if not verified(temp):
            raise SystemExit("PawnIO package does not match pinned release size/hash.")
        os.replace(temp, target)
    finally:
        temp.unlink(missing_ok=True)
print(f"Official PawnIO 2.2.0: {SIZE} bytes, SHA256 {SHA256}")
