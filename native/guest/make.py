"""Собирает загрузочные файлы компьютера: ядро, стартовый образ и образ для установки.
python -I make.py <папка со скачанным> <куда>"""
import gzip, io, os, sys, tarfile

src, out = sys.argv[1], sys.argv[2]
here = os.path.dirname(os.path.abspath(__file__))
os.makedirs(out, exist_ok=True)

class Cpio:
    def __init__(s): s.b = io.BytesIO(); s.n = 1; s.seen = set()
    def add(s, name, data=b"", mode=0o100755, dev=(0, 0)):
        name = name.strip("/")
        if not name or name in s.seen: return
        s.seen.add(name)
        n = name.encode() + b"\0"
        s.b.write(b"070701" + b"".join(b"%08X" % v for v in (s.n, mode, 0, 0, 1, 0, len(data), 0, 0, dev[0], dev[1], len(n), 0)) + n)
        s.pad(); s.b.write(data); s.pad(); s.n += 1
    def dir(s, name):
        p = ""
        for x in name.strip("/").split("/"): p += "/" + x; s.add(p, mode=0o040755)
    def pad(s): s.b.write(b"\0" * (-s.b.tell() % 4))
    def done(s): s.add("TRAILER!!!", mode=0); return s.b.getvalue()

def tar(c, path):
    with gzip.open(path) as g: raw = g.read()
    # apk — несколько архивов подряд
    with tarfile.open(fileobj=io.BytesIO(raw), ignore_zeros=True) as t:
        for m in t:
            if m.name.startswith((".SIGN", ".PKGINFO", ".pre", ".post", ".trigger")): continue
            if m.isdir(): c.dir(m.name); continue
            if "/" in m.name.strip("./"): c.dir(os.path.dirname(m.name.lstrip("./")))
            if m.issym(): c.add(m.name.lstrip("./"), m.linkname.encode(), 0o120777)
            elif m.isreg(): c.add(m.name.lstrip("./"), t.extractfile(m).read(), 0o100000 | m.mode)

kernel = gzip.decompress(open(os.path.join(src, "k/boot/vmlinuz-lts"), "rb").read())
assert kernel[48:56] == b"RISCV\0\0\0", kernel[48:64]
open(os.path.join(out, "kernel"), "wb").write(kernel)

mods = os.path.join(src, "k/lib/modules/7.3.10-0-lts")
deps = {l.split(":")[0]: l.split(":")[1].split() for l in open(os.path.join(mods, "modules.dep"))}
order = []
def want(p):
    for d in reversed(deps[p]): want(d)
    if p not in order: order.append(p)
for name in "virtio_mmio virtio_blk virtio_console virtio-rng ext4".split(): want(next(p for p in deps if p.endswith("/" + name + ".ko.gz")))

def base(c):
    for d in "dev proc sys m disk tmp run".split(): c.dir(d)
    c.add("dev/console", mode=0o020600, dev=(5, 1)); c.add("dev/null", mode=0o020666, dev=(1, 3)); c.add("dev/kmsg", mode=0o020600, dev=(1, 11))
    c.add("init", open(os.path.join(here, "target/riscv64gc-unknown-linux-musl/release/nibox_init"), "rb").read())
    c.add("m/list", "\n".join(os.path.basename(p)[:-3] for p in order).encode())
    for p in order: c.add("m/" + os.path.basename(p)[:-3], gzip.decompress(open(os.path.join(mods, p), "rb").read()))

c = Cpio(); base(c); start = c.done(); open(os.path.join(out, "start"), "wb").write(start)
c = Cpio(); base(c)
root = next(f for f in os.listdir(src) if f.startswith("alpine-minirootfs"))
c.add("root.tar.gz", open(os.path.join(src, root), "rb").read())
c.add("warm.py", open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "warm.py"), "rb").read())
tar(c, os.path.join(src, root))
for f in sorted(os.listdir(src)):
    if f.endswith(".apk") and not f.startswith("linux-"): tar(c, os.path.join(src, f))
setup = c.done(); open(os.path.join(out, "setup"), "wb").write(setup)
print(len(kernel), len(start), len(setup), " ".join(os.path.basename(p)[:-6] for p in order))
