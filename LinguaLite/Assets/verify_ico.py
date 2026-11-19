# -*- coding: utf-8 -*-
"""
校验 app.ico：手工解析 ICO 容器头，逐帧打印宽高、位深、字节数，
并确认 16/20/24/32/40/48/64/128/256 九帧齐全、每帧都是 PNG 压缩。

用法：python verify_ico.py
"""
import io
import os
import struct

from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ICO = os.path.join(HERE, "app.ico")
EXPECTED = [16, 20, 24, 32, 40, 48, 64, 128, 256]

data = open(ICO, "rb").read()
reserved, kind, count = struct.unpack("<HHH", data[:6])
print("ICONDIR: reserved=%d type=%d count=%d   file=%d bytes" % (
    reserved, kind, count, len(data)))

bad = 0
sizes = []
off = 6
for i in range(count):
    w, h, colors, res, planes, bpp, length, offset = struct.unpack("<BBBBHHII", data[off:off + 16])
    off += 16
    blob = data[offset:offset + length]
    is_png = blob[:8] == b"\x89PNG\r\n\x1a\n"
    im = Image.open(io.BytesIO(blob))
    dim_w = w or 256
    dim_h = h or 256
    sizes.append((dim_w, dim_h))
    ok = is_png and im.size == (dim_w, dim_h) and bpp == 32
    bad += 0 if ok else 1
    print("  frame %d: entry %3dx%-3d  png %3dx%-3d  bpp=%d  bytes=%-6d  png=%s  %s" % (
        i, dim_w, dim_h, im.size[0], im.size[1], bpp, length, is_png, "OK" if ok else "BAD"))

missing = [s for s in EXPECTED if (s, s) not in sizes]
print("expected sizes:", EXPECTED)
print("all present    :", not missing, "" if not missing else "missing=%s" % missing)
print("frames valid   :", bad == 0)

with Image.open(ICO) as ico:
    report = sorted(ico.info.get("sizes", []))
print("Pillow sizes   :", report)

for name in ("app.png", "icon-preview.png"):
    p = os.path.join(HERE, name)
    if os.path.exists(p):
        im = Image.open(p)
        print("%-16s: %dx%d  %s  %d bytes" % (name, im.size[0], im.size[1], im.mode, os.path.getsize(p)))
    else:
        print("%-16s: MISSING" % name)
