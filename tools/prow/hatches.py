"""The hatches of the PRoW markups as Revit fill patterns.

add_views.py calls this. It writes content/prow/revit/PRoW hatches.pat, one drafting pattern for
every hatch on the PDFs, and puts the same lines where the data describes a hatch: styles.json
(fill_patterns) and the dashboard's pattern records (its DXF export).

Two sources:
  * the hatches Bluebeam drew. The hand-over folder has the tile the PDF repeats, and `from_tile`
    turns it into pattern lines. (The hand-over's own .pat lines were stand-ins: some had the
    wrong size, some the wrong figure.) The concretes are one pattern at several sizes.
  * the hatches inside the details that were pasted as pictures, measured off them.

A pattern line is (angle, x, y, shift, offset, dashes): the first line starts at x, y, the next is
`offset` to its left and starts `shift` further on. Dashes are dash, gap, dash, gap ... and none
at all is a continuous line. Everything is millimetres on paper, y up.
"""
import math

PT = 25.4 / 72
FILE_NAME = 'PRoW hatches.pat'
DOT = 0.15          # a dot is drawn as a dash this long: Revit leaves a dash of nothing out


# ---------------------------------------------------------------- patterns given by their lines
# concrete, per unit: angle, x, y, shift, offset, dashes; a dash of 0 is a dot
CONCRETE = [
    (50, 0, 0, -4.1295, 5.8977, [.75, 8.25]),
    (355, 0, 0, -2.0378, 7.3722, [.6, 6.6]),
    (100.451, .5977, -.0523, -5.7305, 6.9396, [.6373, 7.0112]),
    (46.1842, 0, 2, -6.1943, 8.8467, [1.125, 12.375]),
    (96.6356, .8892, 1.8619, -8.5955, 10.4094, [.9561, 10.517]),
    (351.184, 0, 2, 7.743, 11.0583, [.9, 9.9]),
    (21, 1, 1.5, -4.1295, 5.8977, [.75, 8.25]),
    (326, 1, 1.5, -2.0378, 7.3722, [.6, 6.6]),
    (71.4514, 1.4975, 1.1644, -5.7305, 6.9396, [.6373, 7.0112]),
    (37.5, 0, 0, 2.1229, 2.5668, [0, 6.52, 0, 6.7, 0, 6.625]),
    (7.5, 0, 0, 3.1228, 3.567, [0, 3.82, 0, 6.37, 0, 2.525]),
    (327.5, -2.23, 0, 4.6232, 2.678, [0, 2.5, 0, 7.8, 0, 10.35]),
    (317.5, -3.23, 0, 3.6233, 4.6778, [0, 3.25, 0, 5.18, 0, 7.35]),
]


def dots(lines, size=DOT):
    """Dashes of nothing become short dashes over the same spot."""
    out = []
    for a, x, y, shift, offset, dashes in lines:
        if any(d == 0 for d in dashes[::2]):
            u = math.cos(math.radians(a)), math.sin(math.radians(a))
            x, y = x - u[0] * size / 2, y - u[1] * size / 2
            dashes = [size if i % 2 == 0 else g - size for i, g in enumerate(dashes)]
        out.append((a, x, y, shift, offset, dashes))
    return out


def concrete(mm, dot=DOT):
    """The concrete pattern at so many millimetres a unit."""
    return dots([(a, x * mm, y * mm, s * mm, o * mm, [d * mm for d in ds]) for a, x, y, s, o, ds in CONCRETE], dot)


def grout(mm=1.016, dash=0.3):
    """Three ways across a triangular grid: a line every unit, each 4 units on from the last, and
    six short dashes in every 22 units."""
    out = []
    for angle, starts in ((0, (1, 4, 7, 13, 16, 18)), (120, (1, 3, 8, 11, 14, 20)), (60, (0, 3, 8, 10, 13, 19))):
        u = math.cos(math.radians(angle)), math.sin(math.radians(angle))
        ds = []
        for i, s in enumerate(starts):
            step = (starts[(i + 1) % 6] - s) % 22 * mm
            ds += [dash, step - dash]
        shift = -4 * mm if angle == 60 else 4 * mm      # the third way runs backwards
        out.append((angle, starts[0] * mm * u[0], starts[0] * mm * u[1], shift, mm, ds))
    return out


# ---------------------------------------------------------------- a tile into pattern lines
def clip(a, b, w, h):
    """The part of a segment inside the tile, or None."""
    t0, t1 = 0.0, 1.0
    dx, dy = b[0] - a[0], b[1] - a[1]
    for p, q in ((-dx, a[0]), (dx, w - a[0]), (-dy, a[1]), (dy, h - a[1])):
        if abs(p) < 1e-12:
            if q < -1e-6:
                return None
        elif p < 0:
            t0 = max(t0, q / p)
        else:
            t1 = min(t1, q / p)
    if t0 > t1 + 1e-9:
        return None
    return (a[0] + t0 * dx, a[1] + t0 * dy), (a[0] + t1 * dx, a[1] + t1 * dy)


def from_tile(w, h, segments, tol=0.02, dot=DOT):
    """Pattern lines that draw a tile of w x h, repeated both ways.

    A segment runs along some number of tiles across and up; a pattern line in that direction
    comes back to where it started after exactly so far, and the lines beside it are the same
    tile again.
    """
    tracks = {}
    for a, b in segments:
        part = clip(a, b, w, h)
        if not part:
            continue
        (x0, y0), (x1, y1) = part
        length = math.hypot(x1 - x0, y1 - y0)
        if length < 0.02:
            if math.hypot(b[0] - a[0], b[1] - a[1]) > 0.02:
                continue                                    # only touches the tile's edge
            p, q, x0, y0, x1, y1 = 1, 0, x0 - dot / 2, y0, x0 + dot / 2, y0
            length = dot
        else:
            p, q = direction(w, h, x1 - x0, y1 - y0, tol)
        L = math.hypot(p * w, q * h)
        u = p * w / L, q * h / L
        n = -u[1], u[0]
        gap = w * h / L                                     # from one line to the next
        i, j = beside(p, q)
        shift = i * w * u[0] + j * h * u[1]
        mx, my = (x0 + x1) / 2, (y0 + y1) / 2
        c, t = mx * n[0] + my * n[1], mx * u[0] + my * u[1] - length / 2
        k = math.floor(c / gap + tol / gap)
        c, t = c - k * gap, t - k * shift
        lane = next((x for x in tracks.setdefault((p, q), []) if abs(x[0] - c) < tol), None)
        if lane is None:
            lane = [c, []]
            tracks[p, q].append(lane)
        lane[1].append((t % L, length))
    out = []
    for (p, q), lanes in sorted(tracks.items(), key=lambda kv: math.atan2(kv[0][1] * h, kv[0][0] * w)):
        L = math.hypot(p * w, q * h)
        u = p * w / L, q * h / L
        n = -u[1], u[0]
        i, j = beside(p, q)
        shift = i * w * u[0] + j * h * u[1]
        group = []
        for c, marks in sorted(lanes):
            start, dashes = union(marks, L)
            group.append((c, start, dashes))
        for c, start, dashes, sh, offset in join(group, shift, w * h / L, L):
            angle = math.degrees(math.atan2(u[1], u[0])) % 180
            out.append((angle, c * n[0] + start * u[0], c * n[1] + start * u[1], sh, offset, dashes))
    return out


def direction(w, h, dx, dy, tol):
    """Tiles across and up (no common factor) that a segment runs along: the shortest way that
    misses its ends by less than tol."""
    length = math.hypot(dx, dy)
    best = None
    for q in range(0, 13):
        for p in range(-12, 13):
            if math.gcd(p, q) != 1 or (q == 0 and p < 0):
                continue
            L = math.hypot(p * w, q * h)
            if abs(dx * q * h - dy * p * w) / L > tol:
                continue
            if best is None or L < best[0] - 1e-9:
                best = L, p, q
    if best is None:
        raise SystemExit('no pattern line runs along a segment of %.3f x %.3f in a tile of %.3f x %.3f' % (dx, dy, w, h))
    return best[1], best[2]


def beside(p, q):
    """The tile (i across, j up) that lies one line to the left of the way p, q."""
    for r in range(0, 26):
        for i in range(-r, r + 1):
            for j in (r - abs(i), abs(i) - r):
                if p * j - q * i == 1:
                    return i, j
    raise SystemExit('no tile beside %d, %d' % (p, q))


def union(marks, L):
    """(start, dashes) of the marks on one line of period L; no dashes when they fill it."""
    spans = []
    for t, length in sorted(marks):
        if spans and t <= spans[-1][1] + 0.03:
            spans[-1][1] = max(spans[-1][1], t + length)
        else:
            spans.append([t, t + length])
    while len(spans) > 1 and spans[0][0] + L <= spans[-1][1] + 0.03:    # the last runs into the first
        first = spans.pop(0)
        spans[-1][1] = max(spans[-1][1], first[1] + L)
    if len(spans) == 1 and spans[0][1] - spans[0][0] >= L - 0.03:
        return 0.0, []
    dashes = []
    for i, (a, b) in enumerate(spans):
        after = spans[i + 1][0] if i + 1 < len(spans) else spans[0][0] + L
        dashes += [b - a, after - b]
    n = len(dashes)
    for m in range(n // 2, 1, -1):                                      # the same few dashes m times over
        if n % (2 * m) == 0 and all(abs(dashes[i] - dashes[(i + n // m) % n]) < 0.02 for i in range(n)):
            dashes = dashes[:n // m]
            dashes[-1] += L / m - sum(dashes)                           # so that it stays in step
            break
    return spans[0][0], dashes


def join(group, shift, gap, L):
    """Lines that are really one set, evenly spaced: written once, closer together."""
    out = []
    left = list(group)
    near = lambda a, b, per: abs((a - b + per / 2) % per - per / 2) < 0.02
    while left:
        c, start, dashes = left[0]
        same = [g for g in left if len(g[2]) == len(dashes) and all(abs(a - b) < 0.02 for a, b in zip(g[2], dashes))]
        per = sum(dashes) if dashes else 1.0
        done = False
        for m in range(len(same), 1, -1):
            row = [next((g for g in same if abs(g[0] - (c + i * gap / m)) < 0.02), None) for i in range(m)]
            if any(g is None for g in row):
                continue
            step = row[1][1] - start if dashes else 0.0
            if dashes and not all(near(row[(i + 1) % m][1] + (shift if i == m - 1 else 0) - row[i][1], step, per) for i in range(m)):
                continue
            step = (step + per / 2) % per - per / 2 if dashes else 0.0
            out.append((c, start, dashes, step, gap / m))
            left = [g for g in left if g not in row]
            done = True
            break
        if not done:
            sh = (shift + per / 2) % per - per / 2 if dashes else 0.0
            out.append((c, start, dashes, sh, gap))
            left.pop(0)
    return out


# ---------------------------------------------------------------- the hatches of the set
# the data's id, the name in the pattern file, what it stands for and where it is; the lines of
# the first eighteen come from the PDF's own tiles
SHEET_HATCHES = [
    ('MK-WATER', 'PRoW Water', 'River water', 'S-0015'),
    ('MK-BASKETWEAVE', 'PRoW Ground Basketweave', 'Existing ground, the lower layer', 'S-0015'),
    ('MK-BASKETWEAVE-2', 'PRoW Ground Basketweave Small', 'The same on panel 8', 'S-0015 panel 8'),
    ('MK-HERRINGBONE', 'PRoW Ground Herringbone', 'Existing ground, the upper layer', 'S-0015'),
    ('MK-HERRINGBONE-2', 'PRoW Ground Herringbone Small', 'The same on panel 8', 'S-0015 panel 8'),
    ('MK-CROSS', 'PRoW Fill Crosshatch', 'Fill laid in layers', 'S-0015'),
    ('MK-CROSS-2', 'PRoW Fill Crosshatch Panel 8', 'The same on panel 8, a touch wider', 'S-0015 panel 8'),
    ('MK-BLOCKS', 'PRoW River Bed Blocks', 'River bed', 'S-0015'),
    ('MK-BLOCKS-2', 'PRoW River Bed Blocks Large', 'River bed, the strip beside the abutment', 'S-0015 panel 7'),
    ('MK-STIPPLE', 'PRoW Abutment Stipple', 'Abutment concrete', 'S-0015'),
    ('MK-STIPPLE-2', 'PRoW Abutment Stipple Small', 'The same on panel 8', 'S-0015 panel 8'),
    ('MK-VERTICAL', 'PRoW Parapet Vertical', 'Parapet bars', 'S-0015 panel 11'),
    ('MK-CONCRETE', 'PRoW Concrete S-0015', 'Working platform under the trestles', 'S-0015 panels 5 and 6'),
    ('MK-CONCRETE-2', 'PRoW Concrete S-0031', 'Abutment on plan, and blinding', 'S-0031, S-0032'),
    ('MK-CONCRETE-3', 'PRoW Concrete S-0031 Fine', 'Abutment wall in section A-A, in grey', 'S-0031, S-0032'),
    ('MK-CONCRETE-4', 'PRoW Concrete S-0033', 'Abutment on plan', 'S-0033'),
    ('MK-DIAGONAL', 'PRoW Diagonal', 'Piles in section, on grey; cut stiffener plate', 'S-0031, S-0032, S-0021'),
    ('MK-INSUL', 'PRoW Deck Plates', 'Deck at the expansion joint', 'S-0033'),
]
S2 = math.sqrt(2)
DETAIL_HATCHES = [
    ('MK-CONCRETE-5', 'PRoW Concrete Section A-A', 'Abutment wall', 'S-0033 section A-A', concrete(1.016, 0.3)),
    ('MK-CONCRETE-6', 'PRoW Concrete Pile Cap', 'Pile cap and the pile in it', 'S-0040 pile head detail', concrete(0.68)),
    ('MK-GROUT', 'PRoW Grout', 'Grout under the angle', 'S-0033 section A-A', grout()),
    ('MK-STEEL', 'PRoW Steel', 'Steel cut through: angle, RHS, bearing plates', 'S-0033 section A-A, S-0011 plinth',
     [(45, 0, 0, 0, 3.556, []), (45, -.86 / S2, .86 / S2, 0, 3.556, [])]),
    ('MK-STEEL-2', 'PRoW Steel Thin', 'Thin steel cut through: durbar plate, equal angle', 'S-0033 section A-A', [(45, 0, 0, 0, .5, [])]),
    ('MK-DURBAR', 'PRoW Durbar Plate', 'Durbar plate on plan', 'S-0033 durbar plan', [(135, 0, 0, 0, 3.0, [])]),
    ('MK-PAVING', 'PRoW Paving', 'Paving and its bed', 'S-0033 section A-A', [(0, 0, 0, 0, 1.5, [])]),
]


def n4(v):
    s = ('%.4f' % v).rstrip('0').rstrip('.')
    return '0' if s in ('', '-0') else s


def pat_lines(lines):
    out = []
    for angle, x, y, shift, offset, dashes in lines:
        row = [('%.6f' % angle).rstrip('0').rstrip('.') or '0', n4(x), n4(y), n4(shift), n4(offset)]
        row += [n4(d if i % 2 == 0 else -d) for i, d in enumerate(dashes)]
        out.append(', '.join(row))
    return out


def pat_text(hatches):
    """The pattern file. Revit reads the units once, above the first pattern."""
    out = [';%VERSION=3.0', ';%UNITS=MM', ';',
           '; The hatches of the PRoW bridge markups, sizes in millimetres on paper.',
           '; Revit: Manage > Additional Settings > Fill Patterns, pick Drafting, New, then Custom and Browse to this file.', ';']
    for h in hatches:
        out += ['*%s, %s - %s' % (h['name'], h['what'].replace(',', ''), h['where'].replace(',', '')), ';%TYPE=DRAFTING']
        out += pat_lines(h['lines'])
        out.append(';')
    return '\r\n'.join(out) + '\r\n'


def grids(lines):
    """styles.json's own way of writing the lines (docs in SCHEMA.md)."""
    out = []
    for angle, x, y, shift, offset, dashes in lines:
        out.append({'angle_deg': round(angle, 6), 'origin_mm': [round(x, 4), round(y, 4)], 'offset_mm': round(offset, 4),
                    'shift_mm': round(shift, 4), 'segments_mm': [round(d, 4) for d in dashes]})
    return out


def dxf_lines(lines):
    """The same for a DXF hatch: the step to the next line is a vector there, and gaps are negative."""
    out = []
    for angle, x, y, shift, offset, dashes in lines:
        c, s = math.cos(math.radians(angle)), math.sin(math.radians(angle))
        out.append([round(angle, 4), round(x, 4), round(y, 4), round(shift * c - offset * s, 4), round(shift * s + offset * c, 4),
                    [round(d if i % 2 == 0 else -d, 4) for i, d in enumerate(dashes)]])
    return out


def tile_of(rec):
    """The tile of a dashboard pattern record: width, height and segments in mm, y up."""
    m = rec.get('m') or [1, 0, 0, 1, 0, 0]
    k = abs(m[0]) * PT
    down = m[3] > 0                                     # drawn the way the page runs: turn it over
    place = lambda x, y: (x * k, (rec['h'] - y if down else y) * k)
    segments = []
    for g in rec['g']:
        if not g.get('s'):
            continue
        cur = start = None
        words = g['d'].replace('M', ' M ').replace('L', ' L ').replace('Z', ' Z ').replace(',', ' ').split()
        i, cmd = 0, None
        while i < len(words):
            if words[i] in 'MLZ':
                cmd = words[i]
                i += 1
                if cmd == 'Z':
                    if cur != start:
                        segments.append((cur, start))
                    cur = start
                continue
            pt = place(float(words[i]), float(words[i + 1]))
            i += 2
            if cmd == 'M':
                cur = start = pt
                cmd = 'L'
            else:
                segments.append((cur, pt))
                cur = pt
    return rec['w'] * k, rec['h'] * k, segments


# AutoCAD's own patterns that draw the same lines, with the scale and angle that do it (metric, on
# paper): the DXF export calls its hatches by these. The others go under our own id.
STOCK = {
    'MK-WATER': ('ANSI31', 1.131371, 0), 'MK-DIAGONAL': ('ANSI31', 0.707107, 0), 'MK-VERTICAL': ('LINE', 1.2, 90),
    'MK-CROSS': ('ANSI37', 1.414214, 0), 'MK-CROSS-2': ('ANSI37', 1.436324, 0), 'MK-INSUL': ('INSUL', 0.8227, 0),
    'MK-BASKETWEAVE': ('AR-PARQ1', 0.033333, 0), 'MK-BASKETWEAVE-2': ('AR-PARQ1', 0.016899, 0),
    'MK-HERRINGBONE': ('AR-HBONE', 0.017678, 0), 'MK-HERRINGBONE-2': ('AR-HBONE', 0.011222, 0),
    'MK-CONCRETE-5': ('AR-CONC', 0.04, 0), 'MK-CONCRETE-6': ('AR-CONC', 0.026772, 0),
    'MK-STEEL-2': ('ANSI31', 0.15748, 0), 'MK-DURBAR': ('ANSI31', 0.944882, 90), 'MK-PAVING': ('LINE', 0.472441, 0),
}


def dxf_hatch(hid, lines, stock=None):
    """What the dashboard's DXF export writes for a hatch."""
    name, scale, angle = stock or STOCK.get(hid) or (hid, 1, 0)
    return {'name': name, 'scale': scale, 'angle': angle, 'lines': dxf_lines(lines)}


def build(styles, records):
    """All the hatches: [{id, name, what, where, lines, dxf}]. `records` are the dashboard's
    pattern records of every sheet; they and styles.json get the true lines too."""
    by_key = {}
    for rec in records:
        by_key.setdefault((rec['name'], rec['dxf']['name'], round(rec['dxf']['scale'] or 0, 5)), []).append(rec)
    patterns = {p['id']: p for p in styles['fill_patterns']}
    if set(patterns) != {h[0] for h in SHEET_HATCHES}:
        raise SystemExit('styles.json: the fill patterns are not the ones named in hatches.py: %s' % sorted(set(patterns) ^ {h[0] for h in SHEET_HATCHES}))
    out = []
    for hid, name, what, where in SHEET_HATCHES:
        p = patterns[hid]
        recs = by_key.pop((p['region'], p['dxf_name'], round(p['dxf_scale'], 5)), None)
        if not recs:
            raise SystemExit(hid + ': no tile on any sheet')
        w, h, segments = tile_of(recs[0])
        cement = p['region'] == 'CONCRETE'
        lines = concrete(h / 90) if cement else from_tile(w, h, segments)
        dxf = dxf_hatch(hid, lines, ('AR-CONC', round(h / 90 / 25.4, 6), 0) if cement else None)
        for rec in recs:
            rec['dxf'] = dxf
        p['dxf_name'], p['dxf_scale'] = dxf['name'], dxf['scale']
        out.append({'id': hid, 'name': name, 'what': what, 'where': where, 'lines': lines, 'dxf': dxf, 'tile': (w, h, segments)})
    if by_key:
        raise SystemExit('hatches on the sheets that no fill pattern stands for: %s' % sorted(by_key))
    for hid, name, what, where, lines in DETAIL_HATCHES:
        dxf = dxf_hatch(hid, lines)
        out.append({'id': hid, 'name': name, 'what': what, 'where': where, 'lines': lines, 'dxf': dxf})
        styles['fill_patterns'].append({'id': hid, 'region': hid[3:].rstrip('-0123456789'), 'dxf_name': dxf['name'], 'dxf_scale': dxf['scale']})
    names = {h['id']: h for h in out}
    if len({h['name'] for h in out}) != len(out):
        raise SystemExit('two hatches share a name')
    for p in styles['fill_patterns']:
        h = names[p['id']]
        p['name'] = h['name']
        p['grids'] = grids(h['lines'])
        p['pat'] = '\n'.join(['*' + h['name'], ';%TYPE=DRAFTING'] + pat_lines(h['lines'])) + '\n'
    return out


# ---------------------------------------------------------------- drawing one again
def strokes(lines, x0, y0, x1, y1):
    """The pieces a pattern draws in a box, as segments (used for the dashboard's tiles and by
    the checks: it reads nothing but the pattern lines)."""
    out = []
    corners = [(x0, y0), (x1, y0), (x0, y1), (x1, y1)]
    for angle, ox, oy, shift, offset, dashes in lines:
        u = math.cos(math.radians(angle)), math.sin(math.radians(angle))
        n = -u[1], u[0]
        cs = [((x - ox) * n[0] + (y - oy) * n[1]) / offset for x, y in corners]
        for k in range(math.floor(min(cs)), math.ceil(max(cs)) + 1):
            px, py = ox + k * (offset * n[0] + shift * u[0]), oy + k * (offset * n[1] + shift * u[1])
            ts = [(x - px) * u[0] + (y - py) * u[1] for x, y in corners]
            lo, hi = min(ts), max(ts)
            spans = []
            if not dashes:
                spans = [(lo, hi)]
            else:
                per = sum(dashes)
                t = math.floor(lo / per) * per
                while t < hi:
                    s = t
                    for i, d in enumerate(dashes):
                        if i % 2 == 0 and s < hi and s + d > lo:
                            spans.append((s, s + d))
                        s += d
                    t += per
            for a, b in spans:
                part = clip((px + a * u[0] - x0, py + a * u[1] - y0), (px + b * u[0] - x0, py + b * u[1] - y0), x1 - x0, y1 - y0)
                if part and math.dist(*part) > 1e-6:
                    out.append(((part[0][0] + x0, part[0][1] + y0), (part[1][0] + x0, part[1][1] + y0)))
    return out
