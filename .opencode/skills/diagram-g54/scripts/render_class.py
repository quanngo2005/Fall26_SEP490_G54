"""Draw a PlantUML class diagram (the subset used in this folder) with right-angle connectors, locally.

Usage: python render_class.py my-targets-class-diagram.puml     -> writes my-targets-class-diagram.svg / .png

Packages become stacked layers, classes are laid out in rows inside them, and every relation is routed on a grid
(A* with bend and overlap costs, class boxes are obstacles). Lines meet the side of the class box (never a diagonal),
several lines on one side are spread evenly. Notation: dependency = dashed line + open arrow, realization = dashed
line + hollow triangle, composition = filled diamond, association = solid line + open arrow, note link = dashed.
Nothing is sent to an online renderer.
"""
import re
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

sys.path.insert(0, str(Path(__file__).resolve().parent))
from _router import G, _Router, _simplify  # noqa: E402

PX = 72
FONT_DIRS = [Path("C:/Windows/Fonts"), Path("/usr/share/fonts/truetype/dejavu"), Path("/Library/Fonts"), Path("/System/Library/Fonts/Supplemental")]
FONT_FILES = {"r": ("segoeui.ttf", "DejaVuSans.ttf", "Arial.ttf"), "b": ("segoeuib.ttf", "DejaVuSans-Bold.ttf", "Arial Bold.ttf"),
              "i": ("segoeuii.ttf", "DejaVuSans-Oblique.ttf", "Arial Italic.ttf")}


def load_font(style, size):
    """Segoe UI on Windows, DejaVu Sans on Linux, Arial on macOS; falls back to Pillow's built-in font."""
    for d in FONT_DIRS:
        for f in FONT_FILES[style]:
            if (d / f).exists():
                return ImageFont.truetype(str(d / f), size)
    return ImageFont.load_default(size)


F_REG, F_BOLD, F_ITAL = load_font("r", 12), load_font("b", 12), load_font("i", 12)
HEAD, STEREO, ROW, PADB = 0.34, 0.2, 0.26, 0.1
LINE, BORDER, NOTE_FILL = "#555555", "#2F6DB5", "#FFFBD6"


def up(v):
    return -(-v // G) * G


# ------------------------------------------------------------------ parsing
def parse(text):
    title, nodes, pkgs, rels, notes = "", {}, [], [], []
    lines = text.splitlines()
    i, cur = 0, None
    while i < len(lines):
        ln = lines[i].strip()
        i += 1
        if m := re.match(r"title\s+(.*)", ln):
            title = m.group(1)
        elif m := re.match(r'package\s+"([^"]+)"\s*(#\w+)?\s*\{', ln):
            cur = (m.group(1), m.group(2) or "#F5F5F5", [])
            pkgs.append(cur)
        elif ln == "}" and cur is not None:
            cur = None
        elif m := re.match(r'(class|interface)\s+(?:"([^"]+)"\s+as\s+)?(\w+)\s*(<<\w+>>)?\s*(\{)?', ln):
            kind, label, ident, stereo, brace = m.groups()
            members = []
            if brace:
                while not lines[i].strip().startswith("}"):
                    if lines[i].strip():
                        members.append(lines[i].strip())
                    i += 1
                i += 1
            nodes[ident] = {"kind": kind, "label": label or ident, "stereo": ("interface" if kind == "interface" else
                            (stereo or "").strip("<>")), "members": members}
            if cur:
                cur[2].append(ident)
        elif m := re.match(r"note\s+(?:right|left|top|bottom)\s+of\s+(\w+)", ln):
            body = []
            while lines[i].strip() != "end note":
                body.append(lines[i].strip())
                i += 1
            i += 1
            notes.append((m.group(1), body))
        elif "[hidden]" in ln:
            continue
        elif m := re.match(r'(\w+)\s*(?:"([^"]*)")?\s*(\.\.>|\.\.\|>|\*--|-->|<--)\s*(?:"([^"]*)")?\s*(\w+)\s*(?::\s*(.*))?$', ln):
            a, ma, op, mb, b, lab = m.groups()
            if op == "<--":
                rels.append((b, a, "assoc", mb, ma, lab))
            else:
                rels.append((a, b, {"..>": "dep", "..|>": "real", "*--": "comp", "-->": "assoc"}[op], ma, mb, lab))
    for k, (target, body) in enumerate(notes):
        nid = f"note{k}"
        nodes[nid] = {"kind": "note", "label": "", "stereo": "", "members": body}
        for p in pkgs:
            if target in p[2]:
                p[2].append(nid)
        rels.append((nid, target, "plain", None, None, None))
    return title, nodes, pkgs, rels


# ------------------------------------------------------------------ sizes and layout
def size(n):
    d = n["kind"] == "note"
    texts = [(m, F_REG) for m in n["members"]]
    if not d:
        texts.append((n["label"], F_BOLD))
    w = max([F_REG.getlength(t) if f is F_REG else F_BOLD.getlength(t) for t, f in texts] + [60]) / PX + 0.34
    if d:
        return up(w), up(len(n["members"]) * ROW + 0.2)
    h = HEAD + (STEREO if n["stereo"] else 0) + (len(n["members"]) * ROW + PADB if n["members"] else 0.04)
    return up(max(w, 2.0)), up(h)


def layout(nodes, pkgs, rels, max_row=18.0, gap_x=1.0, gap_y=0.65, pkg_gap=0.8):
    sizes = {k: size(v) for k, v in nodes.items()}
    adj = {k: set() for k in nodes}
    for a, b, *_ in rels:
        adj[a].add(b)
        adj[b].add(a)
    order = {p[0]: list(p[2]) for p in pkgs}
    pos = {}
    layer, follow = {}, {}
    for name, _, members in pkgs:  # inside a package: implemented interface above its class, user above what it uses
        uses = {a for a, b, kind, *_ in rels if kind in ("dep", "comp") and a in members and b in members}
        # a plain implementation (it uses nothing else here) sits beside its interface, not below it
        beside = {a: b for a, b, kind, *_ in rels if kind == "real" and a in members and b in members and a not in uses}
        follow.update(beside)
        above = [(b, a) if kind == "real" else (a, b) for a, b, kind, *_ in rels
                 if kind in ("real", "dep", "comp") and a in members and b in members and a != b and a not in beside]
        lay = {n: 0 for n in members}
        for _ in members:
            for top, low in above:
                lay[low] = max(lay[low], lay[top] + 1)
            lay = {n: min(v, len(members)) for n, v in lay.items()}
        for n in members:
            if nodes[n]["kind"] == "note":
                follow[n] = next(iter(adj[n]))
            if n in follow:
                lay[n] = lay[follow[n]]
        layer.update(lay)

    def place():
        y = 0.0
        width = 0.0
        rows_of = {}
        for name, _, _ in pkgs:
            rows, row, w = [], [], 0.0
            for n in sorted(order[name], key=lambda m: layer[m]):
                if row and (layer[n] != layer[row[-1]] or w + gap_x + sizes[n][0] > max_row):
                    rows.append(row)
                    row, w = [], 0.0
                row.append(n)
                w += (gap_x if len(row) > 1 else 0) + sizes[n][0]
            rows.append(row)
            rows_of[name] = rows
            width = max(width, max(sum(sizes[n][0] for n in r) + gap_x * (len(r) - 1) for r in rows))
        rects = {}
        for name, color, _ in pkgs:
            top = y
            y += 0.55
            for r in rows_of[name]:
                rw = sum(sizes[n][0] for n in r) + gap_x * (len(r) - 1)
                x = (width - rw) / 2
                rh = max(sizes[n][1] for n in r)
                for n in r:
                    pos[n] = (up(x + 0.4), up(y), up(x + 0.4 + sizes[n][0]), up(y + sizes[n][1]))
                    x += sizes[n][0] + gap_x
                y += rh + gap_y
            y += 0.1 - gap_y + 0.25
            rects[name] = (0.0, top, width + 0.8, y)
            y += pkg_gap
        return rects

    rects = place()
    for _ in range(4):  # barycentre sweeps
        for name, _, _ in pkgs:
            def key(n):
                if n in follow:
                    t = follow[n]
                    return (pos[t][0] + pos[t][2]) / 2 + (100 if nodes[n]["kind"] == "note" else 0.01)
                xs = [(pos[o][0] + pos[o][2]) / 2 for o in adj[n] if o not in order[name] and nodes[o]["kind"] != "note"]
                return sum(xs) / len(xs) if xs else (pos[n][0] + pos[n][2]) / 2
            order[name].sort(key=key)
        rects = place()
    return pos, rects


# ------------------------------------------------------------------ routing
def side_of(a, b):
    """Sides (of a, of b) that face each other: 0 right, 1 bottom, 2 left, 3 top."""
    if b[1] >= a[3]:
        return 1, 3
    if b[3] <= a[1]:
        return 3, 1
    return (0, 2) if b[0] >= a[2] else (2, 0)


def build_routes(pos, rels):
    ends = []
    for a, b, kind, ma, mb, lab in rels:
        if a == b:
            ends.append(None)
            continue
        sa, sb = side_of(pos[a], pos[b])
        ends.append((sa, sb))
    slots = {}
    per_side = {}
    for i, e in enumerate(ends):
        if e is None:
            continue
        a, b = rels[i][0], rels[i][1]
        per_side.setdefault((a, e[0]), []).append((b, i, 0))
        per_side.setdefault((b, e[1]), []).append((a, i, 1))
    for (n, side), items in per_side.items():
        l, t, r, bt = pos[n]
        horiz_side = side in (1, 3)
        items.sort(key=lambda it: ((pos[it[0]][0] + pos[it[0]][2]) / 2) if horiz_side else ((pos[it[0]][1] + pos[it[0]][3]) / 2))
        for k, (other, i, which) in enumerate(items):
            f = (k + 1) / (len(items) + 1)
            if horiz_side:
                slots[(i, which)] = (round((l + (r - l) * f) / G) * G, bt if side == 1 else t)
            else:
                slots[(i, which)] = (r if side == 0 else l, round((t + (bt - t) * f) / G) * G)
    router = _Router(pos)
    out = {}
    dirs = [(1, 0), (0, 1), (-1, 0), (0, -1)]
    order = sorted([i for i, e in enumerate(ends) if e], key=lambda i: abs(slots[(i, 0)][0] - slots[(i, 1)][0]) + abs(slots[(i, 0)][1] - slots[(i, 1)][1]))
    for i in order:
        a, b = rels[i][0], rels[i][1]
        (p0, p1), (sa, sb) = (slots[(i, 0)], slots[(i, 1)]), ends[i]
        c = lambda p, s: (round(p[0] / G) + dirs[s][0] * 5, round(p[1] / G) + dirs[s][1] * 5)
        path = router.route(c(p0, sa), c(p1, sb), sa, {a, b})
        if path is None:
            raise RuntimeError(f"no route {a} -> {b}")
        router.mark(path)
        out[i] = (_simplify([p0] + [(x * G, y * G) for x, y in path] + [p1]), sa, sb)
    return out


# ------------------------------------------------------------------ drawing
def draw(title, nodes, pkgs, rels, pos, rects, routes, base):
    allx = [r[2] for r in rects.values()] + [p[2] for p in pos.values()]
    ally = [r[3] for r in rects.values()]
    for pts, *_ in routes.values():
        allx += [p[0] for p in pts]
        ally += [p[1] for p in pts]
    ox, oy = min(0, min(allx)) - 0.5 if False else -0.5, -0.9
    W, H = (max(allx) + 1.4 + 0.5) * PX, (max(ally) + 0.5 - oy) * PX
    tx = lambda v: (v - ox) * PX
    ty = lambda v: (v - oy) * PX
    P = []  # ("rect",x,y,w,h,fill,stroke,dash,round) ("line",pts,dash,color) ("poly",pts,fill) ("text",x,y,s,font,color,size,anchor)
    P.append(("text", W / 2, 18, title, "b", "#000000", 18, "middle"))
    for name, color, _ in pkgs:
        l, t, r, b = rects[name]
        P.append(("rect", tx(l), ty(t), (r - l) * PX, (b - t) * PX, color, "#999999", False, 6))
        P.append(("text", tx(l) + 10, ty(t) + 14, name, "b", "#444444", 12, "start"))
    for k, n in nodes.items():
        l, t, r, b = pos[k]
        x, y, w, h = tx(l), ty(t), (r - l) * PX, (b - t) * PX
        if n["kind"] == "note":
            P.append(("rect", x, y, w, h, NOTE_FILL, "#999999", False, 0))
            for i, line in enumerate(n["members"]):
                P.append(("text", x + 8, y + 16 + i * ROW * PX, line, "r", "#333333", 12, "start"))
            continue
        P.append(("rect", x, y, w, h, "#FFFFFF", BORDER, False, 0))
        hh = (HEAD + (STEREO if n["stereo"] else 0)) * PX
        P.append(("rect", x, y, w, hh, "#FFFFFF", BORDER, False, 0))
        cy = y + 6
        if n["stereo"]:
            P.append(("text", x + w / 2, y + 12, f"«{n['stereo']}»", "i", "#444444", 11, "middle"))
            cy = y + 8 + STEREO * PX * 0.7
        P.append(("text", x + w / 2, y + hh - HEAD * PX / 2, n["label"], "b", "#1F3F6B", 13, "middle"))
        for i, m in enumerate(n["members"]):
            P.append(("text", x + 8, y + hh + (i + 0.5) * ROW * PX + 2, m, "r", "#222222", 12, "start"))
    placed = []
    for i, (a, b, kind, ma, mb, lab) in enumerate(rels):
        dashed = kind in ("dep", "real", "plain")
        if a == b:  # self reference: small loop on the right side
            l, t, r, bt = pos[a]
            x0, y0 = tx(r), ty(t + 0.25)
            pts = [(x0, y0), (x0 + 26, y0), (x0 + 26, y0 + 30), (x0, y0 + 30)]
            P.append(("line", pts, False, LINE))
            P.append(("poly", [(x0, y0 + 30), (x0 + 11, y0 + 24), (x0 + 11, y0 + 36)], None))
            if lab:
                P.append(("text", x0 + 32, y0 + 15, lab, "r", "#444444", 11, "start"))
            if ma:
                P.append(("text", x0 + 4, y0 - 8, ma, "r", "#444444", 11, "start"))
            if mb:
                P.append(("text", x0 + 4, y0 + 44, mb, "r", "#444444", 11, "start"))
            continue
        pts, sa, sb = routes[i]
        px = [(tx(x), ty(y)) for x, y in pts]
        P.append(("line", px, dashed, LINE))
        for end, side, deco, mult in ((px[0], sa, "diamond" if kind == "comp" else None, ma),
                                      (px[-1], sb, {"dep": "arrow", "assoc": "arrow", "real": "tri"}.get(kind), mb)):
            ex, ey = end
            nx, ny = [(1, 0), (0, 1), (-1, 0), (0, -1)][side]
            qx, qy = -ny, nx
            if deco == "arrow":
                P.append(("line", [(ex + nx * 12 + qx * 6, ey + ny * 12 + qy * 6), (ex, ey), (ex + nx * 12 - qx * 6, ey + ny * 12 - qy * 6)], False, LINE))
            elif deco == "tri":
                P.append(("poly", [(ex, ey), (ex + nx * 13 + qx * 7, ey + ny * 13 + qy * 7), (ex + nx * 13 - qx * 7, ey + ny * 13 - qy * 7)], "#FFFFFF"))
            elif deco == "diamond":
                P.append(("poly", [(ex, ey), (ex + nx * 8 + qx * 5, ey + ny * 8 + qy * 5), (ex + nx * 16, ey + ny * 16), (ex + nx * 8 - qx * 5, ey + ny * 8 - qy * 5)], LINE))
            if mult:
                if nx:
                    P.append(("text", ex + nx * 22, ey - 9, mult, "r", "#444444", 11, "start" if nx > 0 else "end"))
                else:
                    P.append(("text", ex + 6, ey + ny * 24, mult, "r", "#444444", 11, "start"))
        if lab:
            tw = F_REG.getlength(lab)
            boxes_px = [(tx(l), ty(t), tx(r), ty(b)) for l, t, r, b in pos.values()]
            cands = []
            for a_, b_ in sorted(zip(px, px[1:]), key=lambda sg: -(abs(sg[0][0] - sg[1][0]) + abs(sg[0][1] - sg[1][1]))):
                for f in (0.5, 0.3, 0.7):
                    x_, y_ = a_[0] + (b_[0] - a_[0]) * f, a_[1] + (b_[1] - a_[1]) * f
                    if abs(a_[1] - b_[1]) < 1:
                        cands.append((x_ - tw / 2 - 2, y_ - 17, tw + 4, 14, x_, y_ - 8, "middle"))
                    else:
                        cands.append((x_ + 4, y_ - 7, tw + 4, 14, x_ + 6, y_, "start"))
            def clash(c):
                return any(c[0] < bx[2] and c[0] + c[2] > bx[0] and c[1] < bx[3] and c[1] + c[3] > bx[1] for bx in boxes_px + placed)
            pick = next((c for c in cands if not clash(c)), cands[0])
            placed.append(pick[:4])
            P.append(("tbg", *pick[:4]))
            P.append(("text", pick[4], pick[5], lab, "r", "#444444", 11, pick[6]))
    print(f"size={W:.0f}x{H:.0f} ratio={H / W:.2f}" + ("  TOO TALL (> 1.40)" if H / W > 1.4 else ""))
    write_svg(base.with_suffix(".svg"), W, H, P)
    write_png(base.with_suffix(".png"), W, H, P)


def esc(s):
    return s.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")


def write_svg(path, W, H, P):
    o = [f'<svg xmlns="http://www.w3.org/2000/svg" width="{W:.0f}" height="{H:.0f}" viewBox="0 0 {W:.0f} {H:.0f}" '
         f'font-family="Segoe UI, Arial, sans-serif"><rect width="100%" height="100%" fill="#ffffff"/>']
    for p in P:
        if p[0] == "rect":
            _, x, y, w, h, fill, stroke, dash, rad = p
            o.append(f'<rect x="{x:.1f}" y="{y:.1f}" width="{w:.1f}" height="{h:.1f}" rx="{rad}" fill="{fill}" stroke="{stroke}"/>')
        elif p[0] == "tbg":
            o.append(f'<rect x="{p[1]:.1f}" y="{p[2]:.1f}" width="{p[3]:.1f}" height="{p[4]}" fill="#ffffff"/>')
        elif p[0] == "line":
            pts = " ".join(f"{x:.1f},{y:.1f}" for x, y in p[1])
            o.append(f'<polyline points="{pts}" fill="none" stroke="{p[3]}" stroke-width="1.3"{" stroke-dasharray=\"6 4\"" if p[2] else ""}/>')
        elif p[0] == "poly":
            pts = " ".join(f"{x:.1f},{y:.1f}" for x, y in p[1])
            o.append(f'<polygon points="{pts}" fill="{p[2] or LINE}" stroke="{LINE}" stroke-width="1.3"/>')
        else:
            _, x, y, s, f, color, size, anchor = p
            style = {"b": ' font-weight="bold"', "i": ' font-style="italic"', "r": ""}[f]
            o.append(f'<text x="{x:.1f}" y="{y:.1f}" font-size="{size}" fill="{color}" text-anchor="{anchor}" dominant-baseline="central"{style}>{esc(s)}</text>')
    o.append("</svg>")
    path.write_text("\n".join(o), encoding="utf-8")


def write_png(path, W, H, P, k=2):
    img = Image.new("RGB", (int(W * k), int(H * k)), "white")
    d = ImageDraw.Draw(img)
    fonts = {}

    def font(f, size):
        if (f, size) not in fonts:
            fonts[(f, size)] = load_font(f, size * k)
        return fonts[(f, size)]

    for p in P:
        if p[0] == "rect":
            _, x, y, w, h, fill, stroke, dash, rad = p
            box = [x * k, y * k, (x + w) * k, (y + h) * k]
            (d.rounded_rectangle(box, rad * k, fill=fill, outline=stroke, width=k) if rad else d.rectangle(box, fill=fill, outline=stroke, width=k))
        elif p[0] == "tbg":
            d.rectangle([p[1] * k, p[2] * k, (p[1] + p[3]) * k, (p[2] + p[4]) * k], fill="white")
        elif p[0] == "line":
            pts = [(x * k, y * k) for x, y in p[1]]
            if not p[2]:
                d.line(pts, fill=p[3], width=int(1.3 * k))
                continue
            for (x1, y1), (x2, y2) in zip(pts, pts[1:]):  # dashed
                length = max(abs(x2 - x1), abs(y2 - y1))
                n = int(length // (10 * k)) + 1
                for j in range(n):
                    s0, s1 = j * 10 * k / max(length, 1), min(1, (j * 10 * k + 6 * k) / max(length, 1))
                    d.line([(x1 + (x2 - x1) * s0, y1 + (y2 - y1) * s0), (x1 + (x2 - x1) * s1, y1 + (y2 - y1) * s1)], fill=p[3], width=int(1.3 * k))
        elif p[0] == "poly":
            d.polygon([(x * k, y * k) for x, y in p[1]], fill=p[2] or LINE, outline=LINE)
        else:
            _, x, y, s, f, color, size, anchor = p
            d.text((x * k, y * k), s, font=font(f, size), fill=color, anchor={"start": "lm", "middle": "mm", "end": "rm"}[anchor])
    img.save(path)


def main():
    src = Path(sys.argv[1]).resolve()
    title, nodes, pkgs, rels = parse(src.read_text(encoding="utf-8"))
    pos, rects = layout(nodes, pkgs, rels)
    routes = build_routes(pos, rels)
    draw(title, nodes, pkgs, rels, pos, rects, routes, src)
    print(src.name, len(nodes), "boxes,", len(rels), "relations")


if __name__ == "__main__":
    main()
