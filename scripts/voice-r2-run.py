"""SysPulse bundled Vietnamese TTS: isolated process, explicit local model, no network."""
import pathlib
import sys

def forbid_network(event, args):
    if event.startswith("socket.") or event in ("urllib.Request", "subprocess.Popen", "os.system"):
        raise PermissionError("Speech runner is offline; network and child processes blocked")
sys.addaudithook(forbid_network)

import wave
from piper_tts import PiperVoice, SynthesisConfig

def main():
    if len(sys.argv) == 2 and sys.argv[1] == "--offline-probe":
        import socket
        try:
            socket.socket()
        except PermissionError:
            print("Offline socket audit guard passed")
            return
        raise RuntimeError("Network guard failed")
    if len(sys.argv) != 3:
        raise ValueError("Expected output WAV and length scale")
    root = pathlib.Path(__file__).resolve().parent.parent
    model = root / "models" / "vi_VN-vais1000-medium.onnx"
    config = model.with_suffix(".onnx.json")
    if not model.is_file() or not config.is_file():
        raise FileNotFoundError("Bundled model or config missing; no download permitted")
    length_scale = float(sys.argv[2])
    if not 0.5 <= length_scale <= 2.0:
        raise ValueError("Invalid length scale")
    raw = sys.stdin.buffer.read(24001)
    if len(raw) > 24000:
        raise ValueError("Speech text too long")
    text = raw.decode("utf-8").strip()
    if not text or len(text) > 6000:
        raise ValueError("Empty or excessive speech text")
    destination = pathlib.Path(sys.argv[1]).resolve()
    if destination.is_relative_to(root):
        raise ValueError("Speech output must not modify the verified voice bundle")
    voice = PiperVoice.load(model, config_path=config, use_cuda=False)
    syn = SynthesisConfig(length_scale=length_scale)
    with destination.open("xb") as file, wave.open(file, "wb") as output:
        voice.synthesize_wav(text, output, syn)

if __name__ == "__main__":
    main()
