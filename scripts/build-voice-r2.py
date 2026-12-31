"""Build the offline-only Voice R2 resource from pinned official distribution artifacts."""
import concurrent.futures
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import shutil
import tempfile
import urllib.request
import zipfile

BASE = Path(__file__).resolve().parents[1]
RES = BASE / "src" / "SysPulseMonitor" / "Resources"
LOCK = json.loads((BASE / "scripts" / "voice-r2-lock.json").read_text(encoding="utf-8"))
MAX_UNPACK = 1024 * 1024 * 1024
MAX_FILES = 30000

def sha(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()

def fetch(asset, downloads):
    target = downloads / asset["filename"]
    with urllib.request.urlopen(asset["url"], timeout=180) as response, target.open("xb") as f:
        left = asset["size"] + 1
        while left > 0:
            b = response.read(min(1024*1024, left))
            if not b:
                break
            f.write(b)
            left -= len(b)
    if target.stat().st_size != asset["size"] or sha(target) != asset["sha256"]:
        raise RuntimeError("Pinned asset check failed: " + asset["filename"])
    return target

def safe_relative(name):
    name = name.replace("\\", "/")
    p = PurePosixPath(name)
    if p.is_absolute() or any(part in ("", ".", "..") or ":" in part for part in p.parts):
        raise ValueError("Unsafe archive path " + name)
    return p

def unpack(archive, destination, known):
    license_files = []
    with zipfile.ZipFile(archive) as z:
        for item in z.infolist():
            rel = safe_relative(item.filename)
            if (item.external_attr >> 16 & 0xF000) == 0xA000:
                raise ValueError("Unexpected link in upstream archive")
            if item.is_dir():
                continue
            path = destination.joinpath(*rel.parts)
            key = str(path).lower()
            if key in known or path.exists():
                raise ValueError("Duplicate extracted file " + str(rel))
            known.add(key)
            if len(known) > MAX_FILES or item.file_size > MAX_UNPACK:
                raise ValueError("Unexpected archive expansion")
            path.parent.mkdir(parents=True, exist_ok=True)
            with z.open(item) as source, path.open("xb") as output:
                shutil.copyfileobj(source, output, 1024*1024)
            if path.stat().st_size != item.file_size:
                raise ValueError("Extracted size mismatch")
            if any(k in path.name.lower() for k in ("license","licence","copying","notice")):
                license_files.append(str(rel))
    if not license_files:
        raise ValueError("No license notice in upstream archive " + archive.name)
    print(archive.name, "licenses:", "; ".join(license_files[:12]), flush=True)

def build():
    RES.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="SysPulseVoiceR2-") as tmp:
        temp = Path(tmp)
        downloads = temp / "downloads"; downloads.mkdir()
        stage = temp / "pack"; stage.mkdir()
        runtime = stage / "runtime"; runtime.mkdir()
        models = stage / "models"; models.mkdir()
        with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
            paths = list(pool.map(lambda asset: fetch(asset, downloads), LOCK))
        known = set()
        site = runtime / "Lib" / "site-packages"; site.mkdir(parents=True)
        for asset, path in zip(LOCK, paths):
            if asset["kind"] == "python":
                unpack(path, runtime, known)
            elif asset["kind"] == "wheel":
                unpack(path, site, known)
            else:
                shutil.copyfile(path, models / asset["filename"])
        # No pip, user site, PYTHONPATH, sitecustomize, or executable .pth processing.
        (runtime / "python314._pth").write_text("python314.zip\n.\nLib/site-packages\n", encoding="utf-8")
        shutil.copyfile(BASE / "scripts" / "voice-r2-run.py", runtime / "voice-r2-run.py")
        shutil.copyfile(BASE / "scripts" / "voice-r2-lock.json", stage / "UPSTREAM_LOCK.json")
        notices = """SysPulse Voice R2 is a separate local speech process; all third-party licenses retained.
The original weights are MIT-licensed at the model repository, trained from CC BY 4.0 datasets.
Vietnamese VAIS1000 medium retrained: Michael Hansen / Open Home Foundation,
https://huggingface.co/rhasspy/piper-voices/tree/e929968c3761f1c281875787685a745863db838d/vi/vi_VN/vais1000/medium
Model card retained in models/MODEL_CARD; no original datasets or recordings included.
Dataset VAIS-1000 Vietnamese Speech Synthesis Corpus: https://ieee-dataport.org/documents/vais-1000-vietnamese-speech-synthesis-corpus
Base Hi-Fi TTS reader 92 (Cori Samuel), Bakhturina et al. (2021), https://www.openslr.org/109/
Both dataset licenses: https://creativecommons.org/licenses/by/4.0/
Piper 1.9.3 (GPL-3.0): official wheel, unmodified package files and COPYING.
Corresponding upstream source: https://github.com/OHF-Voice/piper1-gpl/tree/1b1c60ceee4f1c861f1159aaae03d05050c2999c
Download source: https://github.com/OHF-Voice/piper1-gpl/archive/1b1c60ceee4f1c861f1159aaae03d05050c2999c.zip
eSpeak-ng corresponding source from upstream pinned build: https://github.com/espeak-ng/espeak-ng/tree/212928b394a96e8fd2096616bfd54e17845c48f6
Python 3.14.11 PSF license retained in runtime/LICENSE.txt; source https://github.com/python/cpython/tree/v3.14.11
ONNX Runtime 1.32.0 MIT + third-party notices, https://github.com/microsoft/onnxruntime/tree/v1.32.0
NumPy 2.6.0 BSD + third-party notices, https://github.com/numpy/numpy/tree/v2.6.0
Remaining wheel licenses and original metadata retained in dist-info folders. All upstream links and SHA-256 pins in UPSTREAM_LOCK.json.
SysPulse launcher never downloads voices or invokes this process elevated. Model inference is CPU-only, text is stdin, no cloud API.
"""
        (stage / "THIRD_PARTY_NOTICES.txt").write_text(notices, encoding="utf-8")
        files = sorted(p for p in stage.rglob("*") if p.is_file())
        if len(files) > MAX_FILES or sum(p.stat().st_size for p in files) > MAX_UNPACK:
            raise ValueError("Voice bundle expansion limit exceeded")
        records = []
        out = RES / "VoicePackR2.zip"
        with zipfile.ZipFile(out, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as z:
            for p in files:
                rel = p.relative_to(stage).as_posix()
                records.append(f"{sha(p)}\t{p.stat().st_size}\t{rel}")
                info = zipfile.ZipInfo(rel)
                info.compress_type = zipfile.ZIP_DEFLATED
                info.external_attr = 0o100644 << 16
                with p.open("rb") as source, z.open(info, "w", force_zip64=True) as dest:
                    shutil.copyfileobj(source, dest, 1024*1024)
        (RES / "VoicePackR2Manifest.txt").write_text("\n".join(records)+"\n", encoding="utf-8")
        (RES / "VoicePackR2.sha256").write_text(sha(out)+"\n", encoding="ascii")
        print(f"Voice R2 bundle {len(files)} files, {out.stat().st_size} compressed bytes, SHA256 {sha(out)}")
        for asset in LOCK:
            print(asset["filename"], "verified", asset["sha256"])

if __name__ == "__main__":
    build()
