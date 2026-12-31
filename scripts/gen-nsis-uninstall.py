"""Generate an NSIS uninstall list from the exact installer payload.
Deletes only installed files, and only removes empty directories.
"""
from pathlib import Path
import sys
root = Path(sys.argv[1]).resolve()
out = Path(sys.argv[2])
if not root.is_dir():
    raise SystemExit("Missing payload directory")
files = sorted(p for p in root.rglob("*") if p.is_file())
if not files:
    raise SystemExit("Empty payload")
def safe_relative(p):
    s = str(p.relative_to(root)).replace("/", "\\")
    if any(c in s for c in ('$','"', '\n','\r')):
        raise SystemExit("Unsafe NSIS path")
    return s
lines = ['  Delete "$INSTDIR\\' + safe_relative(p) + '"' for p in files]
dirs = sorted((p for p in root.rglob("*") if p.is_dir()), key=lambda p: (len(p.parts),str(p)), reverse=True)
lines.extend('  RMDir "$INSTDIR\\' + safe_relative(p) + '"' for p in dirs)
out.write_text("\n".join(lines)+"\n", encoding="utf-8")
install = []
for p in files:
    directory = p.parent
    destination = "$INSTDIR" if directory == root else "$INSTDIR\\" + safe_relative(directory)
    source = str(p)
    if any(c in source for c in ('
print(f"Uninstall manifest: {len(files)} files, {len(dirs)} directories")
,'"', '\n','\r')):
        raise SystemExit("Unsafe NSIS source path")
    install.append('  SetOutPath "' + destination + '"')
    install.append('  File "' + source + '"')
out.with_name("payload-install.nsh").write_text("\n".join(install)+"\n", encoding="utf-8")
print(f"Uninstall manifest: {len(files)} files, {len(dirs)} directories")
