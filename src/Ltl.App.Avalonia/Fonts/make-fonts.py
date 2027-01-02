"""Makes the Lab's own fonts, for a PC without Windows' ones (which may not be passed on):

  LtlIcons.ttf    the icons the Lab's screens use, under the numbers Segoe MDL2 Assets has them under, drawn from Microsoft's
                  open Fluent UI System Icons (MIT, FluentIcons-LICENSE.txt)
  LtlSans-*.ttf   Microsoft's open Selawik, whose letters are as wide as Segoe UI's, with Segoe UI's line height as well, so
                  every text takes the room it takes on Windows (SIL OFL 1.1, Selawik-LICENSE.txt; that licence asks for
                  another name once a font is changed)

  python3 make-fonts.py <FluentSystemIcons folder> <Selawik folder>

(https://github.com/microsoft/fluentui-system-icons "fonts", https://github.com/microsoft/Selawik release 1.01)"""
import json, sys
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.boundsPen import BoundsPen
from fontTools.pens.transformPen import TransformPen
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib import TTFont

EM = 2048
# number: (icon, the part of the square its longer side fills). A name that ends in * is from the filled set.
ICONS = {
    0xE70D: ("chevron_down", .88), 0xE70E: ("chevron_up", .88), 0xE76B: ("chevron_left", .88), 0xE76C: ("chevron_right", .88), 0xE73E: ("checkmark", .94), 0xE768: ("play", .92), 0xE769: ("pause*", .84),
    0xE71A: ("stop", .84), 0xE721: ("search", .96), 0xE710: ("add", .96), 0xE9D9: ("pulse", 1), 0xE711: ("dismiss", .9), 0xE9F5: ("arrow_sync", .96), 0xE8C8: ("copy", .98), 0xE7FC: ("xbox_controller", 1),
    0xE7BA: ("warning", 1), 0xE712: ("more_horizontal", .9), 0xEBE8: ("bug", 1), 0xE8F1: ("library", 1), 0xE8B7: ("folder", 1), 0xE838: ("folder_open", 1), 0xE8AB: ("arrow_swap", .96), 0xE896: ("arrow_download", .94),
    0xE893: ("next", .9), 0xE7F4: ("desktop", 1), 0xE774: ("globe", 1), 0xE740: ("arrow_maximize", .94), 0xE73F: ("arrow_minimize", .94), 0xEDE1: ("arrow_export_up", 1), 0xEDA2: ("hard_drive", 1),
    0xEA37: ("text_bullet_list", .98), 0xE9D2: ("data_area", 1), 0xE964: ("ram", 1), 0xE950: ("developer_board", 1), 0xE90F: ("wrench", 1), 0xE8E5: ("open", 1), 0xE8D2: ("text_font", 1), 0xE8B9: ("image", 1),
    0xE8A7: ("open", .98), 0xE82F: ("lightbulb", 1), 0xE823: ("history", 1), 0xE7F8: ("laptop", 1), 0xE7C3: ("document", 1), 0xE7BC: ("reading_list", 1), 0xE7A7: ("arrow_undo", .96), 0xE787: ("calendar_ltr", 1),
    0xE735: ("star*", 1), 0xE734: ("star", 1), 0xE72D: ("share", 1), 0xE72C: ("arrow_clockwise", .96), 0xE72B: ("arrow_left", .94), 0xE713: ("settings", 1), 0xE70B: ("note_edit", 1), 0xF0E2: ("grid", .96),
    0xE76F: ("re_order", .9), 0xE91F: ("circle*", .8), 0xE945: ("flash", .98), 0xE9CE: ("question_circle", 1), 0xE714: ("video", 1),
}

def bar(pen, x0, y0, x1, y1):   # a rectangle, clockwise
    pen.moveTo((x0, y0)); pen.lineTo((x0, y1)); pen.lineTo((x1, y1)); pen.lineTo((x1, y0)); pen.closePath()
def slant(pen, a, b, t):   # a line from corner to corner, t thick
    (x0, y0), (x1, y1) = a, b; s = 1 if y1 > y0 else -1
    pen.moveTo((x0, y0 + s * t)); pen.lineTo((x1 - t, y1)); pen.lineTo((x1, y1 - s * t)); pen.lineTo((x0 + t, y0)); pen.closePath()

def icons(src, out):
    sets = {}
    for kind in ("Regular", "Filled"):
        font = TTFont(f"{src}/FluentSystemIcons-{kind}.ttf"); names = json.load(open(f"{src}/FluentSystemIcons-{kind}.json"))
        sets[kind] = (font.getGlyphSet(), font.getBestCmap(), names)
    glyphs, cmap = {".notdef": TTGlyphPen(None).glyph()}, {}
    for code, (icon, part) in ICONS.items():
        kind = "Filled" if icon.endswith("*") else "Regular"; gs, cm, names = sets[kind]; icon = icon.rstrip("*")
        key = next(k for size in (16, 20, 24) if (k := f"ic_fluent_{icon}_{size}_{kind.lower()}") in names)
        g = gs[cm[names[key]]]; b = BoundsPen(gs); g.draw(b); x0, y0, x1, y1 = b.bounds
        k = EM * part / max(x1 - x0, y1 - y0); pen = TTGlyphPen(None)
        g.draw(TransformPen(pen, (k, 0, 0, k, EM / 2 - k * (x0 + x1) / 2, EM / 2 - k * (y0 + y1) / 2)))
        name = f"u{code:04X}"; glyphs[name] = pen.glyph(); cmap[code] = name
    # the window's own buttons: lines a tenth of the square thick, so they are one pixel at the size they are used
    t = EM // 10
    for code in (0xE921, 0xE922, 0xE923, 0xE8BB):
        pen = TTGlyphPen(None)
        if code == 0xE921: bar(pen, 0, EM // 2, EM, EM // 2 + t)
        if code == 0xE922:
            bar(pen, 0, 0, EM, EM); pen.moveTo((t, t)); pen.lineTo((EM - t, t)); pen.lineTo((EM - t, EM - t)); pen.lineTo((t, EM - t)); pen.closePath()
        if code == 0xE923:   # (put back to its size: a square, and the corner of a second one behind it)
            m = EM // 5; e = EM - m; bar(pen, 0, 0, e, t); bar(pen, 0, e - t, e, e); bar(pen, 0, t, t, e - t); bar(pen, e - t, t, e, e - t)
            bar(pen, m, EM - t, EM, EM); bar(pen, EM - t, m, EM, EM - t); bar(pen, m, e, m + t, EM - t); bar(pen, e, m, EM - t, m + t)
        if code == 0xE8BB: d = int(t * .75); slant(pen, (0, 0), (EM, EM), d); slant(pen, (0, EM), (EM, 0), d)
        glyphs[f"u{code:04X}"] = pen.glyph(); cmap[code] = f"u{code:04X}"
    fb = FontBuilder(EM, isTTF=True); fb.setupGlyphOrder(list(glyphs)); fb.setupCharacterMap(cmap); fb.setupGlyf(glyphs)
    fb.setupHorizontalMetrics({n: (EM, getattr(g, "xMin", 0) or 0) for n, g in glyphs.items()})
    fb.setupHorizontalHeader(ascent=EM, descent=0); fb.setupNameTable({"familyName": "LTL Icons", "styleName": "Regular", "copyright": "Drawn from Fluent UI System Icons, (c) 2020 Microsoft Corporation, MIT License"})
    fb.setupOS2(sTypoAscender=EM, sTypoDescender=0, sTypoLineGap=0, usWinAscent=EM, usWinDescent=0); fb.setupPost(); fb.save(out)

def sans(src):
    for file, style in (("selawkl", "Light"), ("selawk", "Regular"), ("selawksb", "Semibold"), ("selawkb", "Bold")):
        f = TTFont(f"{src}/{file}.ttf"); up, down = 2210, 514   # (Segoe UI's own, of 2048)
        f["hhea"].ascent, f["hhea"].descent, f["hhea"].lineGap = up, -down, 0
        o = f["OS/2"]; o.sTypoAscender, o.sTypoDescender, o.sTypoLineGap, o.usWinAscent, o.usWinDescent = up, -down, 0, up, down
        n = f["name"]; plain = style in ("Regular", "Bold")
        for i, v in {1: "LTL Sans" if plain else "LTL Sans " + style, 2: style if plain else "Regular", 3: "LTL Sans " + style, 4: "LTL Sans " + style, 6: "LTLSans-" + style, 16: "LTL Sans", 17: style}.items():
            n.removeNames(nameID=i); n.setName(v, i, 3, 1, 0x409)
        f.save(f"LtlSans-{style}.ttf")

icons(sys.argv[1], "LtlIcons.ttf"); sans(sys.argv[2])
