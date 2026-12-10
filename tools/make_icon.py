# -*- coding: utf-8 -*-
"""TongQue icon generator: copper sparrow (铜雀).

Usage:
  python make_icon.py <kind> <size> <out.png> [scale] [detail]
    kind   : verd | bronze | disc
    detail : full | flat | mini
"""
import os, sys

os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")
from PySide6.QtGui import QGuiApplication, QImage, QPainter
from PySide6.QtSvg import QSvgRenderer
from PySide6.QtCore import Qt

APP = QGuiApplication.instance() or QGuiApplication([])

P = {
    "verd": dict(
        tile=True, tile_top="#1E6A5C", tile_bot="#04211D",
        rim="#FFFFFF", rim_op=0.13, edge="#000000", edge_op=0.28,
        glow="#FFB865", glow_op=0.30,
        body=("#FFF0D4", "#F3B378", "#C06531", "#6E2C0E"),
        wing_hi="#C97F42", wing_mid="#7E3612", wing_lo="#4A1B06", wing_op=0.55,
        feather="#FFDFB4", feather_op=0.32,
        beak_top="#C97E44", beak_bot="#7A3512",
        leg="#57230F", eye="#2A1206", glint="#FFF6E8",
        shadow="#000000", shadow_op=0.30,
        disc=None,
    ),
    "bronze": dict(
        tile=True, tile_top="#3E2818", tile_bot="#120A05",
        rim="#FFD9AE", rim_op=0.18, edge="#000000", edge_op=0.38,
        glow="#FFAE5E", glow_op=0.36,
        body=("#FFF3DC", "#F5B672", "#C46B2E", "#6E2C0E"),
        wing_hi="#D4905A", wing_mid="#6A2A0C", wing_lo="#3A1404", wing_op=0.58,
        feather="#FFE6BE", feather_op=0.34,
        beak_top="#D4915A", beak_bot="#7A3512",
        leg="#57230F", eye="#2A1206", glint="#FFF6E8",
        shadow="#000000", shadow_op=0.36,
        disc=None,
    ),
    "disc": dict(
        tile=False, tile_top=None, tile_bot=None,
        rim="#FFE0B6", rim_op=0.22, edge="#000000", edge_op=0.0,
        glow="#FFB865", glow_op=0.0,
        body=("#FFF0D4", "#F3B378", "#C06531", "#6E2C0E"),
        wing_hi="#C97F42", wing_mid="#7E3612", wing_lo="#4A1B06", wing_op=0.55,
        feather="#FFDFB4", feather_op=0.32,
        beak_top="#C97E44", beak_bot="#7A3512",
        leg="#57230F", eye="#2A1206", glint="#FFF6E8",
        shadow="#000000", shadow_op=0.34,
        disc=("#3A8C7B", "#145247", "#072A24"),
    ),
}

BIRD = """M 842,326 L 788,292
C 780,252 748,220 706,214
C 662,208 630,228 614,264
C 602,292 592,308 576,324
C 528,370 474,440 436,508
C 408,556 396,588 390,612
C 380,622 378,656 392,688
C 412,728 448,760 500,780
C 570,804 648,788 698,746
C 748,704 780,644 792,580
C 804,516 800,452 788,414
C 784,396 784,382 790,368
C 794,354 794,346 788,340
Z"""
TAIL = [
    "M 424,588 C 372,610 320,636 252,666 L 262,702 C 326,680 380,650 432,624 Z",
    "M 426,610 C 376,632 326,662 256,694 L 268,732 C 332,708 386,678 434,650 Z",
    "M 428,632 C 382,654 334,686 266,720 L 282,756 C 338,730 392,700 438,674 Z",
]
BEAK = "M 842,326 L 788,292 L 788,342 Z"
WING = ("M 700,448 C 642,478 560,552 500,624 C 470,658 446,692 430,714 "
        "C 470,732 528,712 578,670 C 634,622 682,558 698,502 "
        "C 704,478 706,448 700,448 Z")
WING_LINES = [
    "M 676,478 C 620,516 548,584 476,678",
    "M 656,506 C 604,544 540,606 482,690",
    "M 634,536 C 588,572 534,630 488,700",
]
TAIL_LINES = [
    "M 392,620 C 340,644 288,668 224,694",
    "M 396,664 C 346,686 296,708 234,734",
]
LEGS = [("522", "772", "518", "846"), ("606", "764", "610", "846")]
TOES = [
    "M 518,844 L 492,864 M 518,848 L 519,872 M 518,844 L 544,862",
    "M 610,844 L 584,864 M 610,848 L 611,872 M 610,844 L 636,862",
]


def bird_svg(p, scale=1.0, dy=0.0, detail="full"):
    t = (f"translate(512 {512 + dy}) scale({scale}) translate(-512 -512) "
         f"translate(-22 -30)")
    defs = f"""
  <linearGradient id="copper" gradientUnits="userSpaceOnUse" x1="430" y1="200" x2="800" y2="880">
    <stop offset="0" stop-color="{p['body'][0]}"/>
    <stop offset="0.28" stop-color="{p['body'][1]}"/>
    <stop offset="0.66" stop-color="{p['body'][2]}"/>
    <stop offset="1" stop-color="{p['body'][3]}"/>
  </linearGradient>
  <linearGradient id="winggrad" gradientUnits="userSpaceOnUse" x1="700" y1="450" x2="430" y2="720">
    <stop offset="0" stop-color="{p['wing_hi']}"/>
    <stop offset="0.45" stop-color="{p['wing_mid']}"/>
    <stop offset="1" stop-color="{p['wing_lo']}"/>
  </linearGradient>
"""
    legs = "".join(
        f'<path d="M {x1},{y1} L {x2},{y2}" stroke="{p["leg"]}" stroke-width="15" '
        f'stroke-linecap="round" fill="none"/>' for x1, y1, x2, y2 in LEGS)
    toes = "".join(
        f'<path d="{d}" stroke="{p["leg"]}" stroke-width="11" stroke-linecap="round" fill="none"/>'
        for d in TOES)
    if detail == "mini":
        legs = toes = (f'<path d="M 522,772 L 518,846 M 606,764 L 610,846" stroke="{p["leg"]}" '
                       f'stroke-width="19" stroke-linecap="round" fill="none"/>')
    shadow = ""
    if detail == "full":
        shadow = (f'<ellipse cx="566" cy="868" rx="186" ry="15" fill="{p["shadow"]}" opacity="{p["shadow_op"]}"/>'
                  f'<ellipse cx="566" cy="864" rx="140" ry="8" fill="{p["shadow"]}" opacity="{p["shadow_op"] - 0.12:.2f}"/>')
    highlight = ""
    if detail == "full":
        highlight = ('<ellipse cx="700" cy="298" rx="58" ry="22" fill="#FFF6E6" opacity="0.22" '
                     'transform="rotate(-24 700 298)"/>')
    tail_lines = "".join(
        f'<path d="{d}" stroke="#5B2508" stroke-opacity="0.28" stroke-width="7" '
        f'stroke-linecap="round" fill="none"/>' for d in TAIL_LINES)
    wing_lines = ""
    if detail == "full":
        wing_lines = "".join(
            f'<path d="{d}" stroke="{p["feather"]}" stroke-opacity="{p["feather_op"]}" '
            f'stroke-width="7" stroke-linecap="round" fill="none"/>' for d in WING_LINES)
    return defs + f"""
  <g transform="{t}">
    {shadow}
    {legs}{toes}
    <g fill="url(#copper)">
      <path d="{BIRD}"/>
      {"".join(chr(60) + "path d=\"" + d + "\"/" + chr(62) for d in TAIL)}
    </g>
    {highlight}
    <path d="{WING}" fill="url(#winggrad)" fill-opacity="{p['wing_op']}"/>
    {wing_lines}
    {tail_lines}
    <circle cx="736" cy="312" r="13" fill="{p['eye']}"/>
    <circle cx="731" cy="307" r="5" fill="{p['glint']}" opacity="0.92"/>
    <path d="{BEAK}" fill="{p['beak_top']}"/>
  </g>"""


def svg_for(kind, scale=1.0, dy=0.0, detail="full", compact=False):
    p = P[kind]
    defs, tile = "", ""
    if p["tile"]:
        defs += f"""
  <linearGradient id="tile" gradientUnits="userSpaceOnUse" x1="170" y1="40" x2="880" y2="1000">
    <stop offset="0" stop-color="{p['tile_top']}"/>
    <stop offset="1" stop-color="{p['tile_bot']}"/>
  </linearGradient>
  <radialGradient id="glow" gradientUnits="userSpaceOnUse" cx="620" cy="450" r="500">
    <stop offset="0" stop-color="{p['glow']}" stop-opacity="{p['glow_op']}"/>
    <stop offset="1" stop-color="{p['glow']}" stop-opacity="0"/>
  </radialGradient>
"""
        inset, rad = (2, 226) if compact else (14, 228)
        w = 1024 - 2 * inset
        tile += (f'<rect x="{inset}" y="{inset}" width="{w}" height="{w}" rx="{rad}" fill="url(#tile)"/>'
                 f'<rect x="{inset}" y="{inset}" width="{w}" height="{w}" rx="{rad}" fill="url(#glow)"/>'
                 f'<rect x="{inset + 10}" y="{inset + 10}" width="{w - 20}" height="{w - 20}" rx="{rad - 10}" '
                 f'fill="none" stroke="{p["rim"]}" stroke-opacity="{p["rim_op"]}" stroke-width="8"/>'
                 f'<rect x="{inset}" y="{inset}" width="{w}" height="{w}" rx="{rad}" fill="none" '
                 f'stroke="{p["edge"]}" stroke-opacity="{p["edge_op"]}" stroke-width="4"/>')
    if p["disc"]:
        d1, d2, d3 = p["disc"]
        defs += f"""
  <radialGradient id="disc" gradientUnits="userSpaceOnUse" cx="380" cy="320" r="760">
    <stop offset="0" stop-color="{d1}"/>
    <stop offset="0.55" stop-color="{d2}"/>
    <stop offset="1" stop-color="{d3}"/>
  </radialGradient>
"""
        tile += (f'<circle cx="512" cy="512" r="486" fill="url(#disc)"/>'
                 f'<circle cx="512" cy="512" r="468" fill="none" stroke="{p["rim"]}" '
                 f'stroke-opacity="{p["rim_op"]}" stroke-width="16"/>')
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="1024" height="1024" '
            f'viewBox="0 0 1024 1024">{defs}{tile}{bird_svg(p, scale, dy, detail)}</svg>')


def render(svg, size, path):
    img = QImage(size, size, QImage.Format_ARGB32_Premultiplied)
    img.fill(Qt.transparent)
    p = QPainter(img)
    p.setRenderHint(QPainter.Antialiasing, True)
    p.setRenderHint(QPainter.SmoothPixmapTransform, True)
    QSvgRenderer(svg.encode("utf-8")).render(p)
    p.end()
    img.save(path)
    return img


def plan_for(size):
    if size >= 64:
        return 1.0, "full", False
    if size >= 32:
        return 1.04, "flat", False
    return 1.18, "mini", True


def render_icon(kind, size, path):
    scale, detail, compact = plan_for(size)
    return render(svg_for(kind, scale, 0.0, detail, compact), size, path)


if __name__ == "__main__":
    kind = sys.argv[1] if len(sys.argv) > 1 else "verd"
    size = int(sys.argv[2]) if len(sys.argv) > 2 else 512
    out = sys.argv[3] if len(sys.argv) > 3 else f"{kind}_{size}.png"
    sc = float(sys.argv[4]) if len(sys.argv) > 4 else 1.12
    detail = sys.argv[5] if len(sys.argv) > 5 else "full"
    render(svg_for(kind, sc, 0.0, detail), size, out)
    print("wrote", out)
