"""The details that sit on the PRoW markups as pictures, drawn again as markup data.

add_views.py calls `build`. A picture pasted onto a PDF (and a Bluebeam snapshot of another
drawing) holds nothing Revit can use, so each of them is drawn here again, measured off the
picture: lines, arcs, filled regions, notes with leaders and dimensions, at true size for the
scale its view has, with the engineer's red corrections worked in. The elements are the same kind
the markups make, so the dashboard shows them and the Revit buttons build them like the rest.
What they replace stays in the data, left out and with the reason.

The notes copied in from other drawings (the safety box, the piling notes, the bearing replacement
notes) are text already; `build` says which Revit notes and lists their lines make up.

Coordinates in a drawing function are real millimetres from the detail's own 0,0; notes and
titles are placed in millimetres on the sheet (that is where there is room or not). `Detail.at`
turns the first into the second.

Two things the Revit side needs:
  * hatches come before lines: elements are drawn in this order, and the filled region type they
    take covers what is under it;
  * a note's leader leaves its right side beside the last line and its left side beside the first,
    as "General Notes - (Opaque)" has its attachments, so the elbows sit at that height.
"""
import math

import schedule

DATE = '2026-12-21 12:00'
BY = 'redrawn'

# line styles: styles.json has the first ones; the rest are added there by `build`
WIDE, MEDIUM, THIN, FINE = 'L64', 'L67', 'L2', 'L16'
HIDDEN, CHAIN, DASHED = 'L80', 'L81', 'L82'
RED, BLUE, MAGENTA = 'L6', 'L53', 'L83'
NEW_LINES = [
    (HIDDEN, 'MK black 0.13 dash 2-1', '#000000', 0.13, [2.0, 1.0]),
    (CHAIN, 'MK black 0.13 dash 6-1.2-1.2-1.2', '#000000', 0.13, [6.0, 1.2, 1.2, 1.2]),
    (DASHED, 'MK black 0.25 dash 3-1.8', '#000000', 0.25, [3.0, 1.8]),
    (MAGENTA, 'MK #ff00ff 0.53', '#ff00ff', 0.53, None),
]
# text styles
NOTE, TITLE, SCALE = 'T9', 'T14', 'T13'

# advance widths of Arial, thousandths of the size
ARIAL = dict(zip(' !"#$%&\'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~', (
    278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278, 556, 556, 556, 556, 556, 556, 556, 556,
    556, 556, 278, 278, 584, 584, 584, 556, 1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778,
    667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556, 333, 556, 556, 500, 556, 556, 278, 556,
    556, 222, 222, 500, 222, 833, 556, 556, 556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584)))
ARIAL.update({'\u00d8': 778, '\u00b0': 400, '\u2013': 556, '\u00d7': 584})


def rnd(p):
    return [round(p[0], 3), round(p[1], 3)]


def polar(c, r, deg):
    return c[0] + r * math.cos(math.radians(deg)), c[1] + r * math.sin(math.radians(deg))


def arc_points(c, r, a0, a1, step=15.0):
    n = max(1, int(math.ceil(abs(a1 - a0) / step - 1e-9)))
    return [polar(c, r, a0 + (a1 - a0) * i / n) for i in range(n + 1)]


def rounded(x0, y0, x1, y1, r):
    """The four sides and four corner arcs of a rounded box."""
    lines = [((x0 + r, y0), (x1 - r, y0)), ((x1, y0 + r), (x1, y1 - r)), ((x1 - r, y1), (x0 + r, y1)), ((x0, y1 - r), (x0, y0 + r))]
    arcs = [((x0 + r, y0 + r), r, 180, 270), ((x1 - r, y0 + r), r, 270, 360), ((x1 - r, y1 - r), r, 0, 90), ((x0 + r, y1 - r), r, 90, 180)]
    return lines, arcs


class Slope:
    """A frame turned by some degrees: u along, v square to it."""
    def __init__(self, x, y, deg):
        self.o, self.deg = (x, y), deg
        self.c, self.s = math.cos(math.radians(deg)), math.sin(math.radians(deg))

    def __call__(self, u, v):
        return self.o[0] + u * self.c - v * self.s, self.o[1] + u * self.s + v * self.c

    def at_x(self, x, v):
        """The point at height v whose x is given."""
        return self((x - self.o[0] + v * self.s) / self.c, v)


class Detail:
    """One picture drawn again: a list of elements in the form of sheets/S-xxxx.json."""

    def __init__(self, styles, sheet, view, source, scale, origin, name):
        self.texts = {t['id']: t for t in styles['texts']}
        self.sheet, self.view, self.source = sheet, view, source
        self.scale, self.origin, self.name = float(scale), origin, name
        self.hatches, self.parts, self.dims, self.notes, self.titles = [], [], [], [], []
        self.moves = {}         # the engineer's own notes that move with the detail: id -> (box corner, tip)

    # -------------------------------------------------- places
    def at(self, *p):
        x, y = p if len(p) == 2 else p[0]
        return self.origin[0] + x / self.scale, self.origin[1] + y / self.scale

    def width(self, text, style, factor=None):
        t = self.texts[style]
        return sum(ARIAL[ch] for ch in text) / 1000.0 * t['font_size_mm'] * (factor or t['width_factor'])

    def cap(self, style):
        return self.texts[style]['cap_height_mm']

    # -------------------------------------------------- pieces
    def element(self, kind, category, comment, **more):
        e = {'kind': kind, 'category': category, 'comment': comment}
        e.update((k, v) for k, v in more.items() if v)
        return e

    def hatch(self, region, comment, *loops, edge=None):
        """A filled region; loops in real mm, the first the outline, the others holes."""
        layer = region.rstrip('-0123456789')
        r = {'type': region, 'layer': layer, 'loops': [[rnd(self.at(p)) for p in lp] for lp in loops],
             'fill_rule': 'evenodd' if len(loops) > 1 else 'nonzero', 'boundary_style': edge}
        name = layer.replace('MK-REGION-', '').capitalize()
        self.hatches.append(self.element('Filled region \u00b7 ' + name, 'region', comment, regions=[r]))

    def part(self, comment, lines=(), arcs=(), solids=()):
        """The linework of one thing: lines (style, point, point ...), arcs (style, centre, radius,
        from, to) and solids (point, point ...)."""
        ls = []
        for l in lines:
            pts = list(l[1:])
            closed = len(pts) > 3 and pts[0] == pts[-1]
            ls.append({'layer': 'MK-LINES', 'style': l[0], 'closed': closed, 'points': [rnd(self.at(p)) for p in (pts[:-1] if closed else pts)]})
        self.parts.append(self.element(
            'Line' if len(ls) == 1 and not arcs and len(ls[0]['points']) == 2 else 'Polyline', 'line', comment, lines=ls,
            arcs=[{'layer': 'MK-LINES', 'style': s, 'centre': rnd(self.at(c)), 'radius_mm': round(r / self.scale, 4), 'from_deg': round(a0, 4), 'to_deg': round(a1, 4)}
                  for s, c, r, a0, a1 in arcs],
            fills=[{'layer': 'MK-LINES', 'colour': '#000000', 'loops': [[rnd(self.at(p)) for p in lp]]} for lp in solids]))

    def text_line(self, text, x, y, style=NOTE, layer='MK-TEXT', deg=0.0, centred=False):
        """One line of text whose capitals' top left is at x, y on the sheet; centred: x is its
        middle, and the note made of it stays centred there whatever size its text type has."""
        c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
        cap, w = self.cap(style), self.width(text, style)
        if centred:
            x, y = x - w / 2 * c, y - w / 2 * s
        t = {'layer': layer, 'type': style, 'text': text, 'baseline_mm': rnd((x + cap * s, y - cap * c)), 'rotation_deg': round(deg, 3),
             'width_mm': round(w, 3), 'cap_top_left_mm': rnd((x, y))}
        if centred:
            t['centred'] = True
        return t

    def arrow(self, tip, frm, size=2.4):
        """An arrowhead at a tip, on the sheet: the triangle's corners."""
        d = math.hypot(tip[0] - frm[0], tip[1] - frm[1]) or 1.0
        ux, uy = (tip[0] - frm[0]) / d, (tip[1] - frm[1]) / d
        b = tip[0] - ux * size, tip[1] - uy * size
        w = size / 5.0
        return [rnd(tip), rnd((b[0] - uy * w, b[1] + ux * w)), rnd((b[0] + uy * w, b[1] - ux * w))]

    def note(self, lines, x, y, *tips, elbow=None, style=NOTE, spacing=1.68, left=None, comment=None, straight=False):
        """A note whose capitals start at x, y on the sheet, with a leader to each tip (real mm).
        elbow: where the leaders bend, the x on the sheet (they leave the note level)."""
        cap = self.cap(style)
        step = cap * spacing
        texts = [self.text_line(t, x, y - i * step, style) for i, t in enumerate(lines)]
        right = x + max(t['width_mm'] for t in texts)
        leaders = []
        for tip in tips:
            tp = self.at(tip)
            off_left = left if left is not None else tp[0] < (x + right) / 2
            level = y - cap / 2 - (0 if off_left else (len(lines) - 1) * step)
            start = (x - 0.8, level) if off_left else (right + 0.8, level)
            if straight:
                pts = [start, (tp[0], level)]
            else:
                ex = elbow if elbow is not None else (start[0] - 3.0 if off_left else start[0] + 3.0)
                pts = [start, (ex, level), tp]
            leaders.append({'points': [rnd(p) for p in pts], 'tip': rnd(pts[-1])})
        self.notes.append(self.element('Callout' if tips else 'Text', 'text', comment or ' '.join(lines), texts=texts, leaders=leaders))
        return texts

    def dim(self, p1, p2, at, figure, deg=0.0, gap=1.0, over=1.2, style=NOTE, side=None, flip=False):
        """A dimension between two real points, measured along `deg`; `at` is a real point its
        line passes through. side: the figure stands at the line's end instead of its middle."""
        a, b, m = self.at(p1), self.at(p2), self.at(at)
        u = math.cos(math.radians(deg)), math.sin(math.radians(deg))
        n = -u[1], u[0]
        dot = lambda p, q: p[0] * q[0] + p[1] * q[1]
        level = dot(m, n)
        ends, ext = [], []
        for p in (a, b):
            h = level - dot(p, n)
            w = 1.0 if h >= 0 else -1.0
            g = min(gap, abs(h) / 2)
            foot = p[0] + n[0] * h, p[1] + n[1] * h
            ends.append(foot)
            ext.append([rnd((p[0] + n[0] * g * w, p[1] + n[1] * g * w)), rnd((foot[0] + n[0] * over * w, foot[1] + n[1] * over * w))])
        lines = [{'layer': 'MK-DIM', 'style': FINE, 'closed': False, 'points': x} for x in ext]
        lines.append({'layer': 'MK-DIM', 'style': FINE, 'closed': False, 'points': [rnd(ends[0]), rnd(ends[1])]})
        heads = [self.arrow(ends[0], ends[1]), self.arrow(ends[1], ends[0])]
        lines += [{'layer': 'MK-DIM', 'style': FINE, 'closed': True, 'points': h} for h in heads]
        w, cap = self.width(figure, style), self.cap(style)
        mid = (ends[0][0] + ends[1][0]) / 2, (ends[0][1] + ends[1][1]) / 2
        if side is not None:
            far = max(ends, key=lambda p: dot(p, u)) if side > 0 else min(ends, key=lambda p: dot(p, u))
            mid = far[0] + u[0] * side * (w / 2 + 1.5), far[1] + u[1] * side * (w / 2 + 1.5)
        lift = (cap + 0.9) if not flip else -0.9
        x, y = mid[0] - u[0] * w / 2 + n[0] * lift, mid[1] - u[1] * w / 2 + n[1] * lift
        t = self.text_line(figure, x, y, style, 'MK-DIMTEXT', deg)
        self.dims.append(self.element('Dimension', 'dim', figure, texts=[t], lines=lines,
                                      fills=[{'layer': 'MK-DIM', 'colour': '#000000', 'loops': [h]} for h in heads]))

    def words(self, text, x, y, style=NOTE, deg=0.0):
        """A word or two centred on x, the capitals' top at y on the sheet; "\n" starts the next line."""
        step = self.cap(style) * 1.68
        c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
        self.notes.append(self.element('Text', 'text', text.replace('\n', ' '), texts=[
            self.text_line(t, x + i * step * s, y - i * step * c, style, deg=deg, centred=True) for i, t in enumerate(text.split('\n'))]))

    def table(self, comment, xs, ys, cells, style=NOTE, left=None):
        """A table drawn on the sheet: xs left to right and ys top to bottom are the edges of its
        columns and rows (sheet mm). cells: (row, column, text) or (row, column, last row, last
        column, text) for cells run together. left: the margin of text that is not centred."""
        joined = set()
        for c in cells:
            if len(c) == 5:
                joined.update(('h', r, k) for r in range(c[0], c[2]) for k in range(c[1], c[3] + 1))
                joined.update(('v', r, k) for r in range(c[0], c[2] + 1) for k in range(c[1], c[3]))

        def runs(kind, n, m):                           # the pieces of each inner line that are there
            for i in range(n):
                a = None
                for j in range(m + 1):
                    there = j < m and ((kind, i, j) if kind == 'h' else (kind, j, i)) not in joined
                    if there and a is None:
                        a = j
                    if not there and a is not None:
                        yield i, a, j
                        a = None
        rows, cols = len(ys) - 1, len(xs) - 1
        pieces = [[(xs[0], ys[0]), (xs[-1], ys[0]), (xs[-1], ys[-1]), (xs[0], ys[-1])]]
        pieces += [[(xs[a], ys[i + 1]), (xs[b], ys[i + 1])] for i, a, b in runs('h', rows - 1, cols)]
        pieces += [[(xs[i + 1], ys[a]), (xs[i + 1], ys[b])] for i, a, b in runs('v', cols - 1, rows)]
        self.parts.append(self.element('Polyline', 'line', comment, lines=[
            {'layer': 'MK-LINES', 'style': WIDE if i == 0 else THIN, 'closed': i == 0, 'points': [rnd(p) for p in q]} for i, q in enumerate(pieces)]))
        for c in cells:
            r0, c0, r1, c1 = c[:4] if len(c) == 5 else (c[0], c[1], c[0], c[1])
            lines = c[-1].split('\n')
            step = self.cap(style) * 1.68
            y = (ys[r0] + ys[r1 + 1]) / 2 + (self.cap(style) + (len(lines) - 1) * step) / 2
            if left is None:
                self.words(c[-1], (xs[c0] + xs[c1 + 1]) / 2, y, style)
            else:
                self.note(lines, xs[c0] + left, y, style=style)

    def title(self, text, x, y, scale=None, style=TITLE, under=SCALE, rule=True):
        """The detail's own title, centred on x, its capitals' top at y; the line under it and the scale."""
        w, cap = self.width(text, style), self.cap(style)
        texts = [self.text_line(text, x, y, style, centred=True)]
        lines = []
        low = y - cap - 1.4
        if rule:
            lines = [{'layer': 'MK-LINES', 'style': MEDIUM, 'closed': False, 'points': [rnd((x - w / 2, low)), rnd((x + w / 2, low))]}]
        if scale:
            texts.append(self.text_line('SCALE 1 : %g' % scale, x, low - 1.8, under, centred=True))
        e = self.element('Text', 'text', text, texts=texts, lines=lines)
        e['view_title'] = True
        self.titles.append(e)

    # -------------------------------------------------- the elements
    def elements(self):
        return self.hatches + self.parts + self.dims + self.notes + self.titles


# ================================================================ S-0033, expansion joint details
def section_a(st):
    """Section A-A through the joint, 1:5. x from the abutment wall's front face towards the
    bridge, y up from the top of the concrete. The angle, the plates and the deck lie on a slope
    of 1.5 degrees; `s(u, v)` is that slope, from the angle's top outer corner."""
    d = Detail(st, 'S-0033', 'S-0033-V4', 'S-0033/10', 5, (187.0, 180.0), 'Section A-A')
    s = Slope(9.05, 36.4, 1.5)
    top = lambda x: s.at_x(x, 0)                       # the slope at an x
    # the angle: 200 x 200 x 10, root radius 10, toe radius 8
    root = [s(*p) for p in arc_points((-20, -20), 10, 90, 0)]
    toe1 = [s(*p) for p in arc_points((-192, -2), 8, 180, 270)]
    toe2 = [s(*p) for p in arc_points((-2, -192), 8, 180, 270)]
    angle = [s(0, 0), s(-200, 0)] + toe1 + root + toe2 + [s(0, -200)]
    inner0 = s(-10, -36.14)                            # where its upright leg meets the top of the wall
    durbar = [s(-135, 0), s(-129, 6), s(265, 6), s(265, 0)]
    ea = [s(76, -6), s(146, -6), s(146, -13), s(83, -13), s(83, -76), s(76, -76)]
    deck_end = 620.0

    d.hatch('MK-REGION-CONCRETE-5', 'Abutment wall, 300 thick', [(-300, -288), (0, -288), (0, 0), (-300, 0)])
    d.hatch('MK-REGION-PAVING', 'Paving on its mortar bed', [(-300, 0), (-195, 0), top(-195), top(-300)])
    d.hatch('MK-REGION-GROUT', 'Grout under the angle', [(-195, 0), (0, 0), inner0] + root[::-1] + toe1[::-1] + [s(-200, 0), top(-195)])
    d.hatch('MK-REGION-STEEL', 'Stainless steel angle 200x200x10', angle)
    d.hatch('MK-REGION-STEEL-2', 'Durbar plate, 6 thick', durbar)
    d.hatch('MK-REGION-STEEL-2', 'Equal angle 70x70x7', ea)

    d.part('Abutment wall and paving', [
        (WIDE, (-300, -288), top(-300)), (WIDE, (0, 0), (0, -288)), (MEDIUM, (-300, 0), (0, 0)),
        (MEDIUM, top(-300), top(-195)), (WIDE, (-195, 0), top(-195))])
    d.part('Stainless steel angle 200x200x10', [
        (WIDE, s(0, -200), s(0, 0), s(-200, 0), s(-200, -2)), (WIDE, s(-192, -10), s(-20, -10)),
        (WIDE, s(-10, -20), s(-10, -192)), (WIDE, s(-2, -200), s(0, -200))],
        arcs=[(WIDE, s(-192, -2), 8, 181.5, 271.5), (WIDE, s(-20, -20), 10, 1.5, 91.5), (WIDE, s(-2, -192), 8, 181.5, 271.5)])
    d.part('Durbar plate, 400 long, 6 thick, front edge chamfered', [(WIDE,) + tuple(durbar) + (durbar[0],)])
    d.part('End plate, 10 thick', [(MEDIUM, s(66, 0), s(66, -206), s(76, -206), s(76, 0))])
    d.part('Deck plate, 6 thick', [(WIDE, s(66, 0), s.at_x(deck_end, 0)), (WIDE, s(76, -6), s.at_x(deck_end, -6))])
    d.part('Anti-skid surface', [(DASHED, s.at_x(313, 10), s.at_x(deck_end, 10))])
    d.part('Equal angle 70x70x7', [(MEDIUM,) + tuple(ea) + (ea[0],)])
    # the end beam stands plumb, its top corner under the deck; the stub runs on to its rounded corner
    x0, x1, y1 = 350.0, 450.0, s.at_x(350.0, -6)[1]
    y0 = y1 - 200.0
    outer, corners = rounded(x0, y0, x1, y1, 24)
    inner, bends = rounded(x0 + 16, y0 + 16, x1 - 16, y1 - 16, 16)
    d.part('End beam RHS 200x100x16', [(WIDE,) + p for p in outer + inner], arcs=[(WIDE,) + a for a in corners + bends])
    low = s.at_x(x0, -206)
    reach = x0 + 24 - math.sqrt(max(0.0, 24 ** 2 - (y0 + 24 - low[1]) ** 2))
    d.part('Stub RHS 200x100x16', [
        (MEDIUM, s(76, -206), s.at_x(reach, -206)), (HIDDEN, s(76, -22), s.at_x(x0, -22)), (HIDDEN, s(76, -190), s.at_x(x0, -190))])
    c = x0 + 24, y0 + 24
    a0 = math.degrees(math.asin((c[1] - (low[1] + 9)) / 24.0))
    a1 = math.degrees(math.asin(min(1.0, (c[1] - low[1]) / 24.0)))
    d.part('6 mm weld all round the stub', solids=[[(x0, low[1]), (x0, low[1] + 9)] + arc_points(c, 24, 180 + a0, 180 + a1)])
    d.part('Beam beyond', [(MEDIUM, s.at_x(x1, -6), s((x1 - 9.05) / s.c, -206), s.at_x(deck_end, -206))])
    d.part('Temporary bolt M12', [(MEDIUM, s(-50, 17), s(-50, -21))])
    d.part('Countersunk bolts M12', [(MEDIUM, s(115, 26), s(115, -27)), (MEDIUM, s(215, 26), s(215, -27))])
    d.part('Expansion anchor M12', [(WIDE, (-120, -63.6), (32, -63.6))])
    d.part('Level mark at the top of the concrete', [(THIN, (-408, 0), (-300, 0))], solids=[[(-393, 0), (-408.5, 14), (-377.5, 14)]])

    d.dim(s(-200, 4), s(-135, 8), s(-160, 95), '65', deg=1.5)
    d.dim(s(-135, 8), s(-50, 19), s(-90, 95), '85', deg=1.5)
    d.dim((36, -63.6), (13, 36.4), (54, 0), '100', deg=90)
    d.dim((-120, -66), (0, -140), (0, -145), '120', gap=0)
    d.dim((0, -262), (75, -172), (0, -265), '75', gap=0)
    d.dim((75, -172), (350, -166), (0, -265), '275')
    d.dim((-300, -290), (-195, -2), (0, -379), '105')
    d.dim((-195, -2), (0, -290), (0, -379), '195')
    d.dim((-300, -290), (0, -290), (0, -426), '300')

    d.note(['TOC 105.554'], 101.3, 186.4)
    d.note(['400mm LONG STAINLESS STEEL', 'DURBAR PLATE 6mmTHK C/W', 'CHAMFERED FRONT EDGE.'], 83.0, 206.0, s(-75, 6), elbow=141.5)
    d.note(['EDGE OF DURBAR OVERLAPS', 'PAVINGS. 35mm THK', 'MARSHALLS URBEX PAVING', 'SLAB OSA LAID ON MORTAR BED'], 44.0, 180.0, (-270, 13), elbow=113.0)
    d.note(['MIN 25mm FOSROC CONBEXTRA', 'GROUT'], 44.0, 154.0, (-67, 11), elbow=152.0)
    d.note(['200x20x10 FABRICATED SS ANGLE'], 44.0, 141.0, (4, -14), elbow=175.0)
    d.note(['M12 20mm LONG TEMPORARY', 'BOLT IN THREADED HOLE. BOLT', 'NOT PROTRUDE BELOW ANGLE.'], 188.0, 222.5, s(-50, 17))
    d.note(['M12 COUNTERSUNK BOLTS IN \u00d814mm HOLE', 'C/W CAPTIVE NUT AT U/S OF DECK PLATE AND', 'ANGLE. COUNTERSUNK AT 90\u00b0, SURFACE', 'DIAMETER 24mm'],
           271.0, 222.5, s(115, 26), s(215, 26), elbow=268.0)
    d.note(['ANTI-SKID POST', 'INSTALLED SURFACE'], 267.0, 203.2, s.at_x(362, 10))
    d.note(['6mm DECK PLATE'], 317.0, 203.2, s.at_x(585, 0))
    d.note(['70x70x7 EA'], 221.0, 175.0, s(102, -13))
    d.note(['END PLATE'], 214.4, 161.0, (86, -105), straight=True)
    d.note(['200x100x16 RHS', '(BEYOND)'], 211.0, 143.0, (118, -140), left=True)
    d.note(['200x100x16 RHS'], 285.0, 142.0, (434, -158))
    d.note(['6CFW TO', 'FULL PERIMETER'], 266.5, 134.5, (354, -161))
    d.note(['M12 HILTI HSL-3-SKR STAINLESS', 'STEEL EXPANSION ANCHORS', 'INSTALLED AT 1000 CTRS. REFER', 'TO DETAIL 2 BELOW.'], 204.8, 114.0, (19, -64))
    d.title('SECTION A-A', 199.0, 87.0, 5)
    return d


def durbar_plan(st):
    """Durbar fixing detail, plan, 1:5. x as in section A-A, y from the stub's centreline. The
    picture squeezes the bolts together; here they stand at their 300 centres."""
    d = Detail(st, 'S-0033', 'S-0033-V5', 'S-0033/16', 5, (512.0, 185.0), 'Durbar fixing detail - plan')
    h = 162.0
    d.hatch('MK-REGION-DURBAR', 'Durbar plate', [(-125, -h), (275, -h), (275, h), (-125, h)])

    def edge(y, up):                                    # a cut edge, with its two break marks
        out, x = [], -300.0
        for b in (-245.0, 175.0):
            out.append((WIDE, (x, y), (b - 7, y), (b + 2.5, y + 11), (b - 2.5, y - 11), (b + 7, y)))
            x = b + 7
        return out + [(WIDE, (x, y), (275, y))]
    d.part('Abutment wall, back edge', [(WIDE, (-300, -h - 8), (-300, h + 25))])
    d.part('Edges of the strip, broken off', edge(h, 1) + edge(-h, -1))
    d.part('Edge of the paving and angle', [(WIDE, (-190, -h), (-190, h))])
    d.part('Durbar plate, 400 long', [(WIDE, (-125, -h), (-125, h)), (WIDE, (275, -h), (275, h))])
    d.part('Wall face and angle below', [(HIDDEN, (0, -h), (0, h)), (HIDDEN, (10, -h), (10, h))])
    for side in (1, -1):
        d.part('Equal angle 70x70x7 below', [(HIDDEN, (x, side * 50), (x, side * h)) for x in (85, 92, 155)])
    d.part('End plate below', [(HIDDEN, (75, -50), (75, 50)), (HIDDEN, (85, -50), (85, 50))])
    d.part('Stub below', [(HIDDEN, (75, 50), (301, 50)), (HIDDEN, (75, -50), (301, -50))])
    d.part('Stub, broken off', [(MEDIUM, (301, 80), (301, 7), (311, 2.5), (291, -2.5), (301, -7), (301, -80))])
    d.part('Centreline', [(CHAIN, (-220, 0), (310, 0))])
    d.part('Bolts', solids=[arc_points(p, 6.5, 0, 330, 30) for p in ((-40, 0), (125, 150), (225, 150), (125, -150), (225, -150))])

    d.dim((-190, h), (-125, h), (0, 197.5), '65')
    d.dim((-125, h), (-40, 9), (0, 197.5), '85')
    d.dim((75, 55), (125, 159), (0, 197.5), '50')
    d.dim((125, 159), (225, 159), (0, 197.5), '100')
    d.dim((225, 159), (275, h), (0, 197.5), '50')
    d.dim((-125, h), (275, h), (0, 235), '400')
    d.dim((0, -h), (75, -55), (0, -192), '75')
    d.note(['JOINT'], 519.5 - d.width('JOINT', NOTE) / 2, 145.7)
    d.note(['400mm LONG STAINLESS', 'STEEL DURBAR PLATE'], 396.0, 174.0, (-82, -82), straight=True)
    d.note(['STEEL DECK BELOW', 'DURBAR PLATE'], 585.0, 209.0, (249, 50))
    d.note(['M12 COUNTERSUNK BOLTS', 'INSTALLED AT 300mm CTRS'], 585.0, 171.5, (125, -150), (225, -150))
    d.note(['70x70x7 EA'], 551.0, 148.0, (140, -128))
    d.title('DURBAR FIXING DETAIL - PLAN', 512.0, 141.2, 5)
    return d


def angle_elevation(st):
    """Detail 2, the angle on the abutment in elevation, 1:20. x from its left end, y down from its top."""
    d = Detail(st, 'S-0033', 'S-0033-V6', 'S-0033/18', 20, (434.0, 100.0), 'Detail 2 - angle')
    holes = (250, 1250, 2250, 3250)
    d.part('Angle L200x200x10, 3500 long', [
        (WIDE, (0, 0), (3500, 0), (3500, -200), (0, -200), (0, 0)), (THIN, (0, -10), (3500, -10))],
        solids=[[(0, 0), (3500, 0), (3500, -10), (0, -10)]])
    d.part('Line of the holes', [(CHAIN, (0, -100), (3500, -100))])
    d.part('Centres of the holes', [(CHAIN, (x, 60), (x, -165)) for x in holes])
    d.part('Holes of 14 mm diameter', solids=[arc_points((x, -100), 7, 0, 330, 30) for x in holes])
    xs = (0,) + holes + (3500,)
    for a, b in zip(xs, xs[1:]):
        d.dim((a, 10 if a in (0,) else 65), (b, 10 if b == 3500 else 65), (0, 150), '%d' % (b - a))
    d.dim((0, 10), (3500, 10), (0, 310), '3500')
    d.dim((-10, -100), (-10, 0), (-130, 0), '100', deg=90)
    d.note(['L200x200x10'], 521.5 - d.width('L200x200x10', NOTE) / 2, 93.9)
    d.note(['\u00d814mm HOLES'], 460.0, 86.8, (1245, -106), elbow=490.0)
    d.title('DETAIL 2 - ANGLE', 521.5, 79.0, 20)
    return d


def joint_plan(st):
    """The plan of the joint, 1:20. x from the abutment's inner face towards the bridge, y from
    its centreline. The engineer's callouts stay theirs; they move into the first deck panel."""
    d = Detail(st, 'S-0033', 'S-0033-V2', 'S-0033/150', 20, (308.0, 398.0), 'Plan of the expansion joint')
    box = lambda style, x0, y0, x1, y1: (style, (x0, y0), (x1, y0), (x1, y1), (x0, y1), (x0, y0))
    d.part('Abutment wall and its returns', [
        (MEDIUM, (-300, 2700), (700, 2700), (700, 2400), (0, 2400), (0, -2400), (700, -2400), (700, -2700), (-300, -2700), (-300, 2700))])
    d.part('Outline of the bridge below the deck', [box(HIDDEN, 352, -1850, 3006, 1850)])
    d.part('Deck support beams below', [(HIDDEN, (x, 1650), (x, -1650)) for x in (504, 1604, 1756, 2854)])
    d.part('Centreline of the end beam', [(CHAIN, (430, 1650), (430, -1650))])
    d.part('Capping plate, 400 x 3300', [box(BLUE, -180, -1650, 220, 1650)])
    for y in (1550, 0, -1550):
        d.part('Stub RHS 200x100x16', [box(MAGENTA, 75, y - 100, 350, y + 100)])
    d.part('Extended deck panel', [box(RED, 75, -1650, 1680, 1650)])
    d.part('Deck panel', [box(RED, 1680, -1650, 2930, 1650)])
    for x in (556.5, 1806.5):
        d.part('Stiffeners at 500 centres', [(MEDIUM, (x, y), (x + 997, y)) for y in (1250, 750, 250, -250, -750, -1250)])

    ys = [1750 - 500 * i for i in range(8)]
    for a, b in zip(ys, ys[1:]):
        d.dim((430, b), (430, a), (-500, 0), '500', deg=90)
    d.dim((75, 0), (75, 1550), (-660, 0), '1550', deg=90)
    d.dim((75, -1550), (75, 0), (-660, 0), '1550', deg=90)
    d.dim((-180, -1650), (-180, 1650), (-820, 0), '3300', deg=90)
    d.dim((430, -1750), (430, 1750), (-980, 0), '3500', deg=90)
    d.dim((-300, 2120), (-180, 1650), (0, 2280), '120')
    d.dim((-180, 1650), (0, 2120), (0, 2280), '180')
    d.dim((-180, 1650), (220, 1650), (0, 2756), '400')
    d.dim((-105, 1750), (1680, 1650), (0, 2100), '1785')
    d.dim((1680, 1650), (2930, 1650), (0, 2100), '1250')
    d.dim((556.5, 1250), (1553.5, 1250), (0, 1910), '997')
    # the engineer's own notes: where the box's top left corner goes, and what the leader touches
    d.moves['S-0033/152'] = ((339.0, 451.2), (75, None))
    d.moves['S-0033/154'] = ((339.0, 428.4), (220, None))
    d.moves['S-0033/153'] = ((339.0, 399.0), (350, None))
    d.moves['S-0033/155'] = ((361.5, 299.5), None)
    return d


# ================================================================ S-0040, abutment pile layout
# How far to the right of its pasted picture the pile head detail stands: the schedule of pile
# reactions beside it (schedule.PILES) came with far more than the three rows AK kept a place
# for, and at letters one can read it reaches to where the picture begins.
ASIDE = 60.0


def pile_head(st):
    """Pile head detail, 1:10. x from the pile's centreline, y up from the underside of the pile
    cap. The PDF's picture is another job's (900 cap, 339 pile) shrunk to fit; the engineer's
    figures - 660 cap, 600 pile, 75 blinding - are drawn here at true size, so the cap is broken
    off nearer to the pile. All of it stands ASIDE of the picture (`at`: a place of the picture
    across the sheet, where it is now)."""
    at = lambda x: x + ASIDE
    d = Detail(st, 'S-0040', 'S-0040-V3', 'S-0040/61', 10, (at(337.5), 75.0), 'Pile head detail')
    w, cap, r, head = 550.0, 660.0, 300.0, 75.0         # half the cap shown, its depth, the pile's radius, its embedment
    a, b, leg = 247.0, 267.0, 510.0                     # the pile's bars: inner and outer face, the end of their bent legs
    lo, hi = 564.0, 584.0
    bend = b + 75.0, lo - 75.0                          # the middle of a bend: 75 inside, 95 outside
    flip = lambda pts: [(-x, y) for x, y in pts]
    inside = arc_points(bend, 75, 180, 90)              # from the bar's outer face up into its leg
    outside = arc_points(bend, 95, 180, 90)
    bar = [(b, 111)] + inside + [(leg, lo), (leg, hi)] + outside[::-1] + [(a, 111)]

    d.hatch('MK-REGION-CONCRETE-6', 'Pile cap above the top bars', [(-w, 625), (w, 625), (w, cap), (-w, cap)])
    d.hatch('MK-REGION-CONCRETE-6', 'Pile cap', [(-w, 111)] + flip(bar) + bar[::-1] + [(w, 111), (w, 605), (-w, 605)])
    for x0, x1 in ((-w, -b), (-a, a), (b, w)):
        d.hatch('MK-REGION-CONCRETE-6', 'Pile cap below the bottom bars', [(x0, 0), (x1, 0), (x1, 91), (x0, 91)])
    for m in (-1, 1):
        d.hatch('MK-REGION-SOLID-2', 'Concrete blinding, 75 thick', [(m * r, -75), (m * w, -75), (m * w, 0), (m * r, 0)], edge=THIN)

    d.part('Pile cap', [(THIN, (-w, cap), (w, cap)), (THIN, (-r, 0), (r, 0))])
    for m in (-1, 1):
        d.part('Pile cap broken off', [(THIN, (m * w, 722), (m * w, 340), (m * (w - 20), 340), (m * (w + 20), 318), (m * w, 318), (m * w, -100))])
    d.part('Top bars', [(THIN, (-w, y), (w, y)) for y in (605, 625)])
    d.part('Bottom bars', [(THIN, p, q) for y in (91, 111) for p, q in (((-w, y), (-b, y)), ((-a, y), (w, y)))])
    d.part('Bars end on', solids=[arc_points((x, y), 10, 0, 330, 30) for y in (121, 595) for x in (-400, -200, 0, 200, 400)])
    c1 = -bend[0], bend[1]
    d.part('Pile head bar', [
        (THIN, (-b, bend[1]), (-b, -230), (-a, -230), (-a, bend[1])),
        (THIN, (c1[0], lo), (-leg, lo), (-leg, hi), (c1[0], hi))], arcs=[(THIN, c1, 75, 0, 90), (THIN, c1, 95, 0, 90)])
    d.part('Pile head bar', [
        (THIN, (a, bend[1]), (a, 111)), (THIN, (b, bend[1]), (b, 111)), (THIN, (a, 91), (a, -230), (b, -230), (b, 91)),
        (THIN, (bend[0], lo), (leg, lo), (leg, hi), (bend[0], hi))], arcs=[(THIN, bend, 75, 90, 180), (THIN, bend, 95, 90, 180)])
    end, half = -265.0, r / 2                           # the pile broken off: arcs 300 across, 60 deep
    big = (half * half + 60.0 * 60.0) / 120.0
    turn = math.degrees(math.asin(half / big))
    d.part('Pile, 600 diameter', [(THIN, (-r, 0), (-r, end)), (THIN, (r, 0), (r, end))], arcs=[
        (THIN, (half, end + big - 60), big, 270 - turn, 270 + turn), (THIN, (-half, end + big - 60), big, 270 - turn, 270 + turn),
        (THIN, (-half, end - big + 60), big, 90 - turn, 90 + turn)])
    d.part('Monarflex membrane', [(WIDE, (-w, 0), (-r, 0), (-r, head), (r, head), (r, 0), (w, 0))])
    d.part('Centreline of the pile', [(CHAIN, (0, 735), (0, -190))])
    d.part('Level mark at the pile cut off', [(THIN, (w, head), (w + 265, head))], solids=[[(w + 160, head), (w + 130, head + 30), (w + 190, head + 30)]])

    d.dim((-w, 0), (-w, cap), (-660, 0), '660', deg=90)
    d.note(['IN SITU RC PILE CAP'], at(257.0), 168.0, (-215, cap), elbow=at(316.0))
    d.note(['PILE CAP REINFORCEMENT', 'SHOWN INDICATIVELY ONLY'], at(257.0), 160.5, (-262, 625), elbow=at(311.3))
    d.words('CL', at(337.5), 152.0)
    d.note(['PILE HEAD REINFORCEMENT SHOWN', 'INDICATIVELY ONLY. T.B.C BY', 'PILING CONTRACTOR.'], at(356.0), 168.0, (262, 505), elbow=at(351.0))
    d.note(['PILE CUT', 'OFF Lvl'], at(405.0), 94.5)
    d.note(['PILE EMBEDMENT', '75 MIN. PILE CAPS.'], at(257.0), 63.0, (-345, 4), elbow=at(299.0))
    d.note(['75 CONCRETE BLINDING'], at(257.0), 51.5, (-326, -40), elbow=at(304.9))
    d.note(['MONARFLEX 1200 GAUGE O.S.A', 'INSTALLED IN STRICT ACCORDANCE', 'WITH MANUFACTURERS INSTRUCTIONS'], at(377.0), 62.5, (380, -4))
    d.note(['600 DIA PILE SHOWN INDICATIVELY.', 'T.B.C. BY PILING CONTRACTOR.'], at(377.0), 47.0, (r, 0), straight=True)
    d.title('PILE HEAD DETAIL', at(337.5), 36.0, 10)
    return d


def pile_schedule(st):
    """The pile schedule, on the PDF's own table lines, with the engineer's size and blanks in it."""
    d = Detail(st, 'S-0040', 'S-0040-V2', 'S-0040/63', 20, (512.561, 156.291), 'Pile schedule')
    d.table('Pile schedule', [512.561, 544.837, 577.116, 609.392, 641.668, 679.753],
            [211.698, 198.251, 189.533, 180.929, 174.794, 168.663, 162.422, 156.291], [
        (1, 0, 2, 0, 'MARK'), (1, 1, 2, 1, 'SIZE'), (1, 2, 1, 3, 'COORDINATES'), (1, 4, 2, 4, 'CUT OFF Lvl\n(m A.O.D.)'),
        (2, 2, 'EASTING'), (2, 3, 'NORTHING')] + [(3 + i, k, text) for i in range(4) for k, text in enumerate(
            ('P%d' % (i + 1), '600mm \u00d8', 'XXXXX.XXX', 'XXXXX.XXX', 'X.XXX'))] + [(0, 0, 0, 4, '')])
    d.notes = [n for n in d.notes if n['comment']]
    d.words('PILE SCHEDULE', (512.561 + 679.753) / 2, 207.6, TITLE)
    return d


# what its pieces are left out for
GONE = 'Drawn again from the pasted table until the schedule of pile reactions came, which stands here now'


def pile_loads(st):
    """The pasted table of pile loads, three rows with no figures in them, as it was drawn again
    until the engineer's schedule of pile reactions came for its place (schedule.PILES). Its
    pieces stay in the data, left out (`gone`): a number is one piece for good. A model the
    table was built in knows its pieces by their numbers, and the tools take them away there
    when the view is drawn again - which they could not if the schedule had the numbers now."""
    d = Detail(st, 'S-0040', 'S-0040-V4', 'S-0040/62', 20, (37.476, 102.517), 'Pile loads')
    x0, y1, k = 37.476, 123.271, (240.915 - 37.476) / 1489.0
    heads = ['ACTION NATURE'] + [f + ' (kN)' for f in ('FX', 'FY', 'FZ', 'MX', 'MY', 'MZ')]
    d.table('Pile loads', [x0 + k * v for v in (0, 337, 529, 721, 913, 1105, 1297, 1489)], [y1 - k * v for v in (0, 51, 101, 151)],
            [(0, i, h) for i, h in enumerate(heads)] + [(1, 0, 'PERMANENT'), (2, 0, 'VARIABLE')], left=2.5)
    d.gone = GONE
    return d


# ================================================================ S-0011, bearings
def plinth_section(st):
    """Section A-A through a bearing plinth, 1:10. x from the bearing's centreline, y up from the
    top of the concrete. The engineer's 350 and 350 leave no room for the old job's 700 wide
    plates, so the bearing takes the sizes of the plan beside it: 300 plates, a 200 pad."""
    d = Detail(st, 'S-0011', 'S-0011-V5', 'S-0011/33', 10, (484.24, 98.619), 'Section A-A, bearing plinth')
    beam = (-150.0, 295.0, 150.0, 795.0)
    outer, corners = rounded(*beam, 25)
    inner, bends = rounded(beam[0] + 16, beam[1] + 16, beam[2] - 16, beam[3] - 16, 9)
    loop = lambda arcs: [p for a in arcs for p in arc_points(*a)]
    order = lambda arcs: [arcs[0], arcs[1], arcs[2], arcs[3]]
    d.hatch('MK-REGION-STEEL', 'Beam RHS 300x500x16', loop(order(corners)), loop(order(bends)))
    box = lambda x, y0, y1: [(-x, y0), (x, y0), (x, y1), (-x, y1)]
    d.hatch('MK-REGION-STEEL', 'Lower bearing plate', box(150, 25, 45))
    d.hatch('MK-REGION-STEEL', 'Upper bearing plate', box(150, 90, 110))

    d.part('Abutment, curtain wall face', [(WIDE, (-368, 820), (-350, 821), (-350, -317))])
    d.part('Bearing plinth', [(MEDIUM, (-350, 0), (325, 0), (350, -25), (350, -317))])
    d.part('Bedding under the bearing', [(THIN, (-150, 25), (-175, 0), (175, 0), (150, 25))])
    ring = lambda q: (THIN,) + tuple(q) + (q[0],)
    d.part('Lower bearing plate', [ring(box(150, 25, 45))])
    d.part('Upper bearing plate', [ring(box(150, 90, 110))])
    d.part('Bearing pad', [(THIN, (-100, 45), (-100, 90)), (THIN, (100, 45), (100, 90)), (THIN, (-80, 45), (-80, 86), (80, 86), (80, 45))])
    d.part('Sole plate', [ring(box(300, 125, 145))])
    d.part('Beam RHS 300x500x16', [(THIN,) + p for p in outer + inner], arcs=[(THIN,) + q for q in corners + bends])
    d.part('End of the bridge', [(THIN, (-229, 145), (-229, 932))])
    d.part('Underside of the bridge', [(THIN, (300, 145), (803, 145))])
    d.part('Centreline of the bearing', [(CHAIN, (0, 910), (0, -317))])
    d.part('Level mark at the underside of the bridge', [(THIN, (300, 125), (568, 125))], solids=[[(537, 125), (507, 155), (567, 155)]])
    d.part('Level mark at the top of the concrete', [(THIN, (325, 0), (570, 0))], solids=[[(537, 0), (507, 30), (567, 30)]])

    d.dim((-350, -170), (0, -170), (0, -203.6), '350')
    d.dim((0, -170), (350, -170), (0, -203.6), '350')
    d.note(['U/S BRIDGE STRUCTURE', 'XXX.XXX'], 529.0, 123.4)
    d.note(['XXX.XXX'], 529.0, 106.4)
    d.note(['TOC TO BE CONFIRMED UPON RECEIPT', 'OF BEARING DETAIL'], 555.4, 106.4, (626, 0), straight=True)
    d.title('SECTION A-A BEARING PLINTH', 486.2, 43.3, 10)
    return d


# the engineer's schedules (schedule.py) are no pictures drawn again, but come in the same way;
# they are last, in the order they came, so that the pieces of the others keep their numbers
DETAILS = (section_a, durbar_plan, angle_elevation, joint_plan, pile_head, pile_schedule, pile_loads, plinth_section,
           schedule.bearing_schedule, schedule.pile_reactions)


# ================================================================ what the drawings replace
AGAIN = 'Drawn again as lines, hatches, notes and dimensions'
WORKED = 'Worked into the detail drawn again'
RETIRED = {
    'S-0033/10': AGAIN, 'S-0033/16': AGAIN, 'S-0033/18': AGAIN, 'S-0033/150': AGAIN,
    'S-0040/61': AGAIN, 'S-0040/63': AGAIN, 'S-0011/33': AGAIN,
    'S-0033/19': 'Not used: the figures under it add up to 400, and S-0033 says 400 three times',
    'S-0033/149': 'Carried out: the detail is drawn here',
    'S-0033/151': 'Points from this detail to its place on the plan beside it, which is another view',
}
RETIRED.update(('S-0033/%d' % n, WORKED) for n in (11, 12, 13, 14, 15, 138, 139))
RETIRED.update(('S-0040/%d' % n, WORKED) for n in range(65, 81))
RETIRED.update(('S-0011/%d' % n, WORKED) for n in range(34, 40))
RETIRED.update((i, s.stood) for s in schedule.SCHEDULES for i in s.place)
MOVED = 'Moved from over the pasted picture to the detail drawn again'

# the filled region types of the drawings (their patterns are in hatches.py) and the new layers
REGIONS = [
    ('MK-REGION-CONCRETE-5', 'MK-CONCRETE-5', '#000000'), ('MK-REGION-CONCRETE-6', 'MK-CONCRETE-6', '#808080'),
    ('MK-REGION-GROUT', 'MK-GROUT', '#000000'), ('MK-REGION-STEEL', 'MK-STEEL', '#000000'),
    ('MK-REGION-STEEL-2', 'MK-STEEL-2', '#808080'), ('MK-REGION-DURBAR', 'MK-DURBAR', '#000000'),
    ('MK-REGION-PAVING', 'MK-PAVING', '#808080'),
]
LAYERS = [
    ('MK-REGION-GROUT', 'Filled region - grout'), ('MK-REGION-STEEL', 'Filled region - steel cut through'),
    ('MK-REGION-DURBAR', 'Filled region - durbar plate'), ('MK-REGION-PAVING', 'Filled region - paving'),
]

# ================================================================ the copied notes
# Which lines of a copied note make up which paragraph. A paragraph is (mark, line, line ...):
#   b bold, u underlined, c centred, '' plain, 1 and A an item of a numbered or lettered list, a an
#   item of a lettered list under a numbered one, - plain but in line with the items' text;
#   a line number below zero starts on a line of its own, the others run on; None is an empty line.
# A note is (paragraphs, right edge from the element's left edge, floor): the floor is where its
# room ends, None for the next level line of the element's own frame.
SAFETY = (
    ([('bc', 0, -1)], 0, None),
    ([('', 2, 3, 4)], 0, None),
    ([('b', 5), ('1', 8, 9, 10), ('1', 11, 12, 13, 14, 15), ('1', 16, 17)], 0, None),
    ([('b', 6), ('', 19)], 0, None),
    ([('b', 7), ('', 18)], 0, None),
)
BEARINGS = (([('u', 0), None, ('1', 1, -2), ('1', 3, 4), ('1', 5, 6, 7)], 0, None),)
PILING = (([
    ('u', 0), None, ('u', 1), None, ('1', 2, 3), ('1', 4), ('1', 5, 6), ('1', 7), None,
    ('u', 8), None, ('1', 9, 10, 11), ('1', 12), ('1', 13, 14), ('1', 15), ('a', 16), ('a', 17), ('-', 18), ('1', 19, -20, 21, 22), None,
    ('', 23, 24), None, ('A', 25, -26, 27), None, ('A', 28, -29, 30), None, ('', 31, 32, 33), None, ('', 34, 35, 36, 37), None, ('', 38, 39),
], 122.5, 272.0),)
COPIED = {'S-0040/64': PILING, 'S-0011/98': BEARINGS}
COPIED.update((n, SAFETY) for n in ('S-0011/9', 'S-0021/10', 'S-0030/20', 'S-0031/9', 'S-0032/9', 'S-0033/9', 'S-0040/9'))
MARGIN = 1.5            # what a wrapped note keeps clear of its frame: an opaque note must not cover the line


def paragraph(texts, row):
    """One paragraph of a copied note from the lines it is made of."""
    if row is None:
        return {'text': ''}
    mark, words = row[0], ''
    for n in row[1:]:
        words += ('' if not words else '\n' if n < 0 else ' ') + ' '.join(texts[abs(n)]['text'].split())
    p = {}
    if mark in ('1', 'a', 'A'):
        number, words = words.split('. ', 1)
        p = {'list': 'a' if mark in 'aA' else '1', 'number': int(number) if number.isdigit() else ord(number) - 96}
        if mark == 'a':                                 # under a numbered item
            p['level'] = 1
    if mark == '-':
        p['level'] = 1
    if 'b' in mark:
        p['bold'] = True
    if 'u' in mark:
        p['underline'] = True
    return dict([('text', words)], **p)


def copied_notes(e, recipe):
    """What the tool makes of a copied note: `notes`, one entry for each Revit note."""
    texts, lines = e['texts'], e.get('lines', [])
    xs = [p[0] for l in lines for p in l['points']]
    levels = sorted({round(a[1], 3) for l in lines for a, b in zip(l['points'], l['points'][1:]) if abs(a[1] - b[1]) < 0.01})
    used, out = set(), []
    for rows, wide, floor in recipe:
        mine = [abs(n) for r in rows if r for n in r[1:]]
        used.update(mine)
        top = max(texts[n]['cap_top_left_mm'][1] for n in mine)
        left = min(texts[n]['cap_top_left_mm'][0] for n in mine)
        low = floor if floor is not None else max(y for y in levels if y < top)
        note = {'at_mm': [left, top], 'width_mm': wide or max(xs) - MARGIN - left, 'room_mm': top - low}
        if 'c' in (rows[0][0] if rows[0] else ''):
            note['at_mm'][0] = (min(xs) + max(xs)) / 2
            note['width_mm'] = max(xs) - min(xs) - 2 * MARGIN
            note['align'] = 'centre'
        note['at_mm'] = rnd(note['at_mm'])
        note['width_mm'], note['room_mm'] = round(note['width_mm'], 3), round(note['room_mm'], 3)
        note['paragraphs'] = [paragraph(texts, r) for r in rows]
        out.append(note)
    if used != set(range(len(texts))):
        raise SystemExit(e['id'] + ': lines of the copied note left over or missing: %s' % sorted(used ^ set(range(len(texts)))))
    return out


# ================================================================ into the data
KEYS = ('id markup kind category author date comment calibration excluded lines arcs ellipses regions fills masks texts leaders '
        'text_frame_mm notes image_rect_mm default_export view view_title moved').split()
COUNTED = 'masks texts lines ellipses fills regions leaders arcs'.split()


def in_order(e):
    """The element's keys in the order the data has them."""
    old = dict(e)
    e.clear()
    e.update((k, old.pop(k)) for k in KEYS if k in old)
    if old:
        raise SystemExit('unknown keys: %s' % sorted(old))


def shift(e, dx, dy):
    """Moves an element on its sheet."""
    go = lambda p: rnd((p[0] + dx, p[1] + dy))
    for t in e.get('texts', []):
        t['baseline_mm'], t['cap_top_left_mm'] = go(t['baseline_mm']), go(t['cap_top_left_mm'])
    for l in e.get('lines', []):
        l['points'] = [go(p) for p in l['points']]
    for key in ('fills', 'masks'):
        for m in e.get(key, []):
            m['loops'] = [[go(p) for p in lp] for lp in m['loops']]
    if e.get('text_frame_mm'):
        e['text_frame_mm'] = [go(p) for p in e['text_frame_mm']]


def count(sheet, record):
    """index.json's figures for a sheet."""
    n = dict((k, sum(len(e.get(k, [])) for e in sheet['elements'])) for k in COUNTED)
    n['images'] = sum(1 for e in sheet['elements'] if e['category'] == 'image')
    record['elements'] = len(sheet['elements'])
    order = list(record['counts']) + [k for k in n if k not in record['counts']]
    record['counts'] = dict((k, n[k]) for k in order if n[k])


def build(styles, sheets, index):
    """Puts the drawings, and the lists of the copied notes, into the Revit data. `sheets` is id ->
    the sheet's json, its elements with their views. What the dashboard has to do after it comes
    back: the new elements of each sheet and their source, and how far the moved ones went."""
    by_id = dict((e['id'], e) for d in sheets.values() for e in d['elements'])
    for i in list(RETIRED) + list(COPIED):
        if i not in by_id:
            raise SystemExit('no element ' + i)
    lines = dict((l['id'], l) for l in styles['lines'])
    for i, name, colour, weight, dash in NEW_LINES:
        if i in lines:
            raise SystemExit('styles.json has a line style %s already' % i)
        lines[i] = {'id': i, 'name': name, 'colour': colour, 'weight_mm': weight, 'dash_mm': dash, 'layers': [], 'uses': 0}
        styles['lines'].append(lines[i])
    schedule.text_styles(styles)
    texts = dict((t['id'], t) for t in styles['texts'])
    regions = dict((r['id'], r) for r in styles['region_types'])
    for i, pattern, colour in REGIONS:
        layer = i.rstrip('-0123456789')
        regions[i] = {'id': i, 'layer': layer, 'name': layer[10:], 'fill_pattern': pattern, 'pattern_colour': colour,
                      'background': '#ffffff', 'solid_colour': None, 'uses': 0}
        styles['region_types'].append(regions[i])
    styles['layers'] += [{'name': n, 'aci': 8, 'desc': about} for n, about in LAYERS]

    new, moved, made = {}, {}, {}
    for draw in DETAILS:
        d = draw(styles)
        sheet, source = sheets[d.sheet], by_id[d.source]
        view = next(v for v in sheet['views'] if v['id'] == d.view)
        if float(view['scale']) != d.scale:
            raise SystemExit('%s is drawn 1:%g and its view is 1:%g' % (d.name, d.scale, view['scale']))
        # numbered on from what was made of the same markup before: a name is one piece, too
        for n, e in enumerate(d.elements(), made.get(d.source, 0) + 1):
            made[d.source] = n
            e.update(id='%s/%d' % (d.sheet, len(sheet['elements'])), markup='%s.%d' % (source['markup'], n),
                     author=getattr(d, 'by', BY), date=getattr(d, 'date', DATE), view=d.view)
            if getattr(d, 'gone', None):
                e['excluded'] = d.gone
            in_order(e)
            if e['id'] in by_id:
                raise SystemExit('there is an element %s already' % e['id'])
            sheet['elements'].append(e)
            by_id[e['id']] = e
            new.setdefault(d.sheet, []).append((e, d))
            if e.get('view_title'):
                view['title_elements'].append(e['id'])
            for l in e.get('lines', []) + e.get('arcs', []):
                lines[l['style']]['uses'] += 1
                lines[l['style']]['layers'] = sorted(set(lines[l['style']]['layers']) | {l['layer']})
            for t in e.get('texts', []):
                texts[t['type']]['uses'] += 1
            for r in e.get('regions', []):
                regions[r['type']]['uses'] += 1
        for i, (corner, tip) in d.moves.items():
            e = by_id[i]
            frame = e['text_frame_mm']
            dx, dy = corner[0] - min(p[0] for p in frame), corner[1] - max(p[1] for p in frame)
            shift(e, dx, dy)
            if e.get('leaders'):
                level = e['texts'][0]['cap_top_left_mm'][1] - texts[e['texts'][0]['type']]['cap_height_mm'] / 2
                end = rnd((d.at((tip[0], 0))[0], level))
                e['leaders'] = [{'points': [rnd((corner[0] - 0.176, level)), end], 'tip': end}]
            e['moved'] = MOVED
            in_order(e)
            moved[i] = dx, dy
    for i, why in RETIRED.items():
        by_id[i]['excluded'] = why
        in_order(by_id[i])
    for i, recipe in COPIED.items():
        e = by_id[i]
        e['notes'] = copied_notes(e, recipe)
        e['kind'], e['category'] = 'Text', 'text'
        e.pop('default_export')
        for t in e['texts'] + e.get('fills', []):
            t['layer'] = 'MK-TEXT'
        once = []
        for l in e.get('lines', []):
            l['layer'] = 'MK-TEXTBOX'
            lines[l['style']]['layers'] = sorted(set(lines[l['style']]['layers']) | {'MK-TEXTBOX'})
            if l not in once:
                once.append(l)
        if once:
            e['lines'] = once
        in_order(e)
    for record in index['sheets']:
        count(sheets[record['id']], record)
    return new, moved
