# -*- coding: utf-8 -*-
"""Render per-size PNGs and pack a Windows .ico (BMP <=64, PNG >=128)."""
import struct, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from PIL import Image
from make_icon import render_icon

SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]


def bmp_entry(img):
    w, h = img.size
    px = img.convert("RGBA").load()
    rows = []
    for y in range(h - 1, -1, -1):
        row = bytearray()
        for x in range(w):
            r, g, b, a = px[x, y]
            row += bytes((b, g, r, a))
        rows.append(bytes(row))
    xor = b"".join(rows)
    mask_row = (w + 31) // 32 * 4
    mask = bytearray()
    for y in range(h - 1, -1, -1):
        bits = bytearray(mask_row)
        for x in range(w):
            if px[x, y][3] == 0:
                bits[x // 8] |= 0x80 >> (x % 8)
        mask += bits
    header = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, len(xor) + len(mask), 0, 0, 0, 0)
    return header + xor + bytes(mask)


def write_ico(images, path):
    entries, blob = [], b""
    offset = 6 + 16 * len(images)
    for img in images:
        w, h = img.size
        if max(w, h) >= 128:
            data = b""
            import io
            buf = io.BytesIO(); img.save(buf, format="PNG"); data = buf.getvalue()
        else:
            data = bmp_entry(img)
        entries.append(struct.pack("<BBBBHHII", w % 256, h % 256, 0, 0, 1, 32,
                                   len(data), offset + len(blob)))
        blob += data
    with open(path, "wb") as f:
        f.write(struct.pack("<HHH", 0, 1, len(images)))
        for e in entries:
            f.write(e)
        f.write(blob)


def main(kind, out_ico, out_png1024):
    imgs = []
    for s in SIZES:
        p = f"_{kind}_{s}.png"
        render_icon(kind, s, p)
        imgs.append(Image.open(p).convert("RGBA"))
        os.remove(p)
    write_ico(imgs, out_ico)
    render_icon(kind, 1024, out_png1024)
    print("ico:", out_ico, os.path.getsize(out_ico), "bytes")
    print("png:", out_png1024)


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2], sys.argv[3])
