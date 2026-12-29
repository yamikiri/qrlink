"""Encodes links with the real encoder and reads them back with two independent QR readers.

Usage: python3 decode_test.py path/to/TestTool.exe [launcher]
Needs: pip install zxing-cpp pillow, and the zbarimg program. The launcher (for example mono) is optional.
"""
import pathlib, random, shutil, subprocess, sys, tempfile
from concurrent.futures import ThreadPoolExecutor
import zxingcpp
from PIL import Image

LINKS = [
    "http://a.b/",
    "https://example.com/",
    "http://example.com/search?q=a+b&lang=zh-TW&x=1%2B1%3D2#part-2",
    "https://zh.wikipedia.org/wiki/臺灣",
    "https://zh.wikipedia.org/wiki/%E8%87%BA%E7%81%A3",
    "https://例え.テスト/パス?q=日本語&r=é",
    "https://example.com/\U0001F600?ok=✓",
    "https://example.com/台",
    "https://example.com/é",
    "https://example.com/?a=\"b\"&c='d'&e=<f>|g^h",
    "https://example.com/?r=https%3A%2F%2Fother.example%2F%3Fx%3D1%26y%3D2",
]
rng = random.Random(1)
CHARS = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~:/?#[]@!$&'()*+,;=%"
def filler(n):
    base = "https://example.com/?"
    return base + "".join(rng.choice(CHARS) for _ in range(n - len(base)))
# About 110 lengths, chosen to use every QR size from the smallest that fits a link to the largest.
LENGTHS = sorted(set(list(range(22, 2953, 27)) + [115, 2331, 2332, 2953]))
cases = LINKS + [filler(n) for n in LENGTHS] + [filler(2954)]

tool, launcher = sys.argv[1], sys.argv[2:]
work = pathlib.Path(tempfile.mkdtemp())
try:
    (work / "in.txt").write_text("\n".join(cases) + "\n", encoding="utf-8", newline="\n")
    subprocess.run(launcher + [tool, "encode", str(work / "in.txt"), str(work)], check=True)

    def check(i):
        pbm = work / f"{i:04}.pbm"
        if not pbm.exists():
            return i, None, None, None
        info = tuple(map(int, pbm.read_text()[:40].split("\n")[1][2:].split()))
        found = zxingcpp.read_barcodes(Image.open(pbm).convert("L"), formats=zxingcpp.BarcodeFormat.QRCode)
        if not found:  # its search step can miss a very dense code, so also let it read the bare picture
            found = zxingcpp.read_barcodes(Image.open(pbm).convert("L"), formats=zxingcpp.BarcodeFormat.QRCode, is_pure=True)
        zx = len(found) == 1 and found[0].text == cases[i]
        out = subprocess.run(["zbarimg", "-q", "--raw", "-Sdisable", "-Sqrcode.enable", str(pbm)], capture_output=True).stdout
        return i, info, zx, out.decode("utf-8", "replace").rstrip("\n") == cases[i]

    with ThreadPoolExecutor(4) as pool:
        results = list(pool.map(check, range(len(cases))))
finally:
    shutil.rmtree(work)

*normal, too_long = results
versions = sorted({r[1][0] for r in normal if r[1]})
bad = [r for r in normal if not (r[1] and r[2] and r[3])]
for i, info, zx, zb in bad:
    print("PROBLEM", info, "zxing", zx, "zbar", zb, cases[i][:70])
print(f"{len(normal)} links; zxing read {sum(bool(r[2]) for r in normal)}, zbar read {sum(bool(r[3]) for r in normal)}")
print("QR versions used:", versions, "levels used:", sorted({r[1][1] for r in normal if r[1]}))
print("2,954-byte link refused:", too_long[1] is None)
sys.exit(1 if bad or too_long[1] else 0)
