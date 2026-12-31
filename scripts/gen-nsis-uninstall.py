"""Generate exact NSIS install/uninstall lists from a verified payload."""
from pathlib import Path
import sys
root = Path(sys.argv[1]).resolve()
out = Path(sys.argv[2])
if not root.is_dir():
    raise SystemExit("Missing payload directory")
files = sorted(p for p in root.rglob("*") if p.is_file())
if not files:
    raise SystemExit("Empty payload")
def checked(s):
    if any(c in s for c in (chr(36), chr(34), chr(10), chr(13))):
        raise SystemExit("Unsafe NSIS path")
    return s
def relative(p):
    return checked(str(p.relative_to(root)).replace("/", "\\"))
uninstall = ['  Delete "$INSTDIR\\' + relative(p) + '"' for p in files]
dirs = sorted((p for p in root.rglob("*") if p.is_dir()), key=lambda p: (len(p.parts),str(p)), reverse=True)
uninstall.extend('  RMDir "$INSTDIR\\' + relative(p) + '"' for p in dirs)
out.write_text("\n".join(uninstall)+"\n", encoding="utf-8")
install = []
for p in files:
    dest = "$INSTDIR" if p.parent == root else "$INSTDIR\\" + relative(p.parent)
    install.append('  SetOutPath "' + dest + '"')
    install.append('  File "' + checked(str(p)) + '"')
out.with_name("payload-install.nsh").write_text("\n".join(install)+"\n", encoding="utf-8")
print(f"Install/uninstall manifest: {len(files)} files, {len(dirs)} directories")
