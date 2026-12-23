"""Packs a Linux build into one file that installs it: linux.py <game> <out.run> <version> <icon.png> <license>"""
import gzip, hashlib, io, os, pathlib, sys, tarfile

game, out, version, icon, license = sys.argv[1:6]
NAME = "Super Mario Bros 2 Definitive Edition"
files = [(game, NAME + ".x86_64"), (icon, "icon.png"), (license, "LICENSE")]

packed = io.BytesIO()
with gzip.GzipFile(fileobj=packed, mode="wb", compresslevel=6, mtime=0) as g, tarfile.open(fileobj=g, mode="w", format=tarfile.USTAR_FORMAT) as t:
    for path, name in files:
        info = tarfile.TarInfo(name)
        info.size = os.path.getsize(path)
        info.mode = 0o755 if name.endswith(".x86_64") else 0o644
        with open(path, "rb") as f:
            t.addfile(info, f)
data = packed.getvalue()

head = (pathlib.Path(__file__).parent / "linux_header.sh").read_text(encoding="utf-8")
values = {
    "NAME": NAME, "TITLE": NAME, "VERSION": version, "FILE": os.path.basename(out), "ID": "smb2-definitive-edition",
    "SUM": hashlib.sha256(data).hexdigest(), "FILES": " ".join(f'"{n}"' for _, n in files), "LINES": str(head.count("\n")),
}
for key, value in values.items():
    head = head.replace("@" + key + "@", value)
assert "@" not in head.replace('"$@"', "")

with open(out, "wb") as f:
    f.write(head.encode())
    f.write(data)
print(os.path.basename(out), os.path.getsize(out) >> 20, "MB")
