"""Wrap a raw app image as a one-region .BF, using the rule from uv5rm-wrap-tool's main.c.

Packages 0, 1 and the last two stay plain; the rest XOR with KDHT/RBGI by index % 3.
Checks the implementation against the factory images before trusting it.
"""
import glob, os, struct, sys

K1, K2, PKG = b"KDHT", b"RBGI", 1024


def fail(message):
    raise SystemExit(message)


def xor(data, key):
    out = bytearray()
    for i, x in enumerate(data):
        k = key[i % 4]
        out.append(x ^ k if x not in (0, 0xFF) and x != k and x != k ^ 0xFF else x)
    return bytes(out)


def crypt(data):
    n = len(data) // PKG + (1 if len(data) % PKG else 0)
    out = bytearray()
    for i in range(n):
        block = data[i * PKG:(i + 1) * PKG]
        if 2 <= i < n - 2 and i % 3 == 1:
            block = xor(block, K1)
        elif 2 <= i < n - 2 and i % 3 == 2:
            block = xor(block, K2)
        out += block
    return bytes(out)


if len(sys.argv) != 4:
    fail("usage: wrap_bf.py IMAGE.bin OUTPUT.BF FACTORY_FIRMWARE_DIR")
image_path, out_path, stock_dir = sys.argv[1:4]

# The transform must undo itself and turn factory files into real firmware.
checked = 0
for bf in sorted(glob.glob(os.path.join(stock_dir, "*", "*.BF"))):
    raw = open(bf, "rb").read()
    if len(raw) < 16:
        fail(f"factory image is too short: {bf}")
    _, s1, _ = struct.unpack(">BLL", raw[:9])
    if s1 < 8 or 16 + s1 > len(raw):
        fail(f"factory image has an invalid region length: {bf}")
    enc = raw[16:16 + s1]
    dec = crypt(enc)
    if crypt(dec) != enc:
        fail(f"crypto self-check failed: {bf}")
    sp, reset = struct.unpack("<II", dec[:8])
    if not (0x20000000 < sp <= 0x20004000 and 0x08001000 < reset < 0x08010000):
        fail(f"factory image has invalid vectors: {bf}")
    if b"PROGRAMBFNORMALU" not in dec or b"VER:%s" not in dec:
        fail(f"factory image lacks expected firmware markers: {bf}")
    checked += 1
if checked < 5:
    fail(f"need at least five factory images for crypto verification; found {checked}")
print("crypto verified against", checked, "factory images")

image = open(image_path, "rb").read()
if not 8 <= len(image) <= 0xF000:
    fail(f"firmware image has invalid size: {len(image)} bytes")
sp, reset = struct.unpack("<II", image[:8])
if not (0x20000000 < sp <= 0x20004000 and 0x08001000 < reset < 0x08010000 and reset & 1):
    fail(f"firmware image has invalid vectors: SP={sp:#x} reset={reset:#x}")
enc = crypt(image)
if crypt(enc) != image:
    fail("firmware crypto self-check failed")
header = struct.pack(">BLL", 1, len(enc), 0) + b"\x00" * 7
if len(header) != 16:
    fail("internal BF header size error")
open(out_path, "wb").write(header + enc)
pkgs = -(-len(enc) // PKG)
print(f"wrote {out_path}: {len(enc)} bytes, {pkgs} packages, SP={sp:#x} reset={reset:#x}")
