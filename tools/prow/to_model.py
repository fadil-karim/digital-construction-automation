"""The plan views of the markups, put on the model's lines.

The engineer sketched the plans by eye and over prints. tools/prow/plans.json says where each of
them lies at its abutment and what the lines there are: the model's (tools/prow/model.json, which
read_model.py reads from the model's IFC file) and, where the model has nothing, the figures of the
engineer's own drawings. This carries it out, on the Revit data and on the dashboard's copy of it
alike:

  * a corner of a sketch that lies within a few millimetres of one of those lines goes onto it, a
    circle or a small symbol by its middle;
  * the two ends of a dimension go onto the lines they were clicked beside and the rest of the
    dimension goes with them; a figure that no longer says what its dimension measures is written
    again, in the form it had;
  * the leader of a note goes with what it points at, and a grid's bubble, line and name with the
    grid;
  * what plans.json lists by name is put where it says: S-0033's joint plates with the dimensions
    between them, and the whole of S-0030's plan, which was sketched to no scale at all;
  * a grid bubble that names another grid than the model does is given the model's name.

Nothing else moves. A markup that went 5 mm or more, or whose words changed, says so (`moved`).
A plan sketched at another scale than the one it is to be built at keeps its place on the page:
views.json gives it both scales (S-0033's plans, S-0030's section).

`check()` stops the run where plans.json calls a line the model's and model.json has no such line
within 5 mm.
"""
import json
import math
import os
import re

import items

PT, H = items.PT, items.H
HERE = os.path.dirname(os.path.abspath(__file__))
PLANS = json.load(open(os.path.join(HERE, 'plans.json'), encoding='utf-8'))
MODEL = json.load(open(os.path.join(HERE, 'model.json'), encoding='utf-8'))
SMALL_MM = 6.0                          # a shape no larger than this on paper is a symbol: it goes along whole
SQUARE = math.cos(math.radians(2.0))    # a dimension this near a direction of the plan measures along it
SAY_MM = 5.0                            # a markup that went this far, in the model's millimetres, says so
MODEL_MM = 5.0                          # a line said to be the model's is no further than this from it
KEEP_MM = 2.0                           # a place plans.json says to keep is told within this
NEAR_MM = 3000.0                        # what of the model belongs to an abutment lies this near its grid
ADVANCE = dict(dict.fromkeys('0123456789', 556), **{',': 278, '.': 278, ' ': 278, 'm': 833})    # Arial, per 1000
FIGURE = re.compile(r'^([0-9][0-9,]*)(\.[0-9]+)? mm$')
TOKEN = re.compile(r'[MLCZ]|-?[0-9.]+(?:e-?[0-9]+)?')
WHOSE = {('model',): 'the lines of the model', ('figures',): "the lines AK's figures give",
         ('figures', 'model'): "the lines of the model and of AK's figures"}
TRUED = 'Put on %s: sketched up to %s mm off them.'
READS = 'Measured {old} on the PDF. On %s it measures {new}.'
RENAMED = 'The bubble on the PDF says %s. The model calls this grid %s, and so does the bubble here.'
LOG = []                                # every markup that went anywhere: (id, how, mm in the model, what it says now)


# ================================================================ the model's lines
def model_lines(at):
    """What the model has at an abutment: for each kind of part, its edges and middles across
    (from the abutment's grid into the span) and along (from grid B1)."""
    grid = MODEL['grids']['BA' if at == 'west' else 'BB']
    into = 1 if at == 'west' else -1
    out = {'grid': ({0.0}, {MODEL['grids']['B1'], MODEL['grids']['B2']})}
    for p in MODEL['parts']:
        xs = [x for x in p['x'] + ([p['centre'][0]] if 'centre' in p else []) if abs(x - grid) < NEAR_MM]
        if not xs:
            continue
        across, along = out.setdefault(p['what'], (set(), set()))
        across.update(into * (x - grid) for x in xs)
        along.update(p['y'] + ([p['centre'][1]] if 'centre' in p else []))
    return out


def check():
    """Every line and outline plans.json has from the model is still the model's. What it finds a
    millimetre or more off comes back: {(abutment, the line): mm}. (The east abutment stands 3.5 mm
    nearer the span than 350 and 650 from its grid.)"""
    off = {}
    for key, plan in PLANS['plans'].items():
        has = model_lines(plan['at'])
        for name in plan['lines']:
            for n, axis in enumerate(('across', 'along')):
                for line in PLANS['lines'][name][axis]:
                    if 'model' not in line:
                        continue
                    near = min((abs(v - line['at']) for v in has.get(line['model'], ((), ()))[n]), default=None)
                    if near is None or near > MODEL_MM:
                        raise SystemExit('plans.json: %s %s %s (%s) is not a line of the model\'s %s any more: run read_model.py '
                                         'and look' % (key, axis, line['at'], line['is'], line['model']))
                    if near >= 1.0:
                        off.setdefault((plan['at'], line['is']), round(near, 1))
    for key, plan in PLANS['redrawn'].items():
        for i, box in plan['boxes'].items():
            if 'model' not in box:
                continue
            parts = [p for p in MODEL['parts'] if p['what'] == box['model']]
            for v, axis in zip(box['box'], 'xyxy'):
                if min(abs(v - b) for p in parts for b in p[axis]) > MODEL_MM:
                    raise SystemExit('plans.json: %s %s is not the model\'s %s any more' % (key, i, box['model']))
        for i, ring in plan['rings'].items():
            if 'model' not in ring:
                continue
            corners = [c for p in MODEL['parts'] if p['what'] == ring['model'] for c in p.get('ring', [])]
            for q in ring['points']:
                if min(math.dist(q, c) for c in corners) > MODEL_MM:
                    raise SystemExit('plans.json: %s %s is not the model\'s %s any more' % (key, i, ring['model']))
    return off


# ================================================================ a plan and its lines
class Plan:
    """One plan, or one part of one: where its abutment's grids cross on the page, which way
    across and along run there, and the lines it is sketched on."""

    def __init__(self, key, spec):
        self.key, self.k = key, float(spec['scale'])
        self.o, self.zero = spec['origin'], spec.get('origin_at', [0, 0])
        self.u, self.v = spec['u'], spec['v']
        every = [[l for name in spec['lines'] for l in PLANS['lines'][name][axis]] for axis in ('across', 'along')]
        self.lines = [sorted({l['at'] for l in ls}) for ls in every]
        self.whose = [{at: 'model' if any('model' in l for l in ls if l['at'] == at) else 'figures' for at in ats}
                      for ls, ats in zip(every, self.lines)]
        self.used = set()           # whose lines the markup in hand was put on: 'model', 'figures'
        self.put, self.keep, self.sketched = spec.get('put', {}), spec.get('keep', {}), spec.get('sketched')

    def here(self, p):
        """A point of the page, across and along."""
        dx, dy = p[0] - self.o[0], p[1] - self.o[1]
        return [self.zero[0] + self.k * (dx * self.u[0] + dy * self.u[1]),
                self.zero[1] + self.k * (dx * self.v[0] + dy * self.v[1])]

    def page(self, m):
        a, b = (m[0] - self.zero[0]) / self.k, (m[1] - self.zero[1]) / self.k
        return [self.o[0] + a * self.u[0] + b * self.v[0], self.o[1] + a * self.u[1] + b * self.v[1]]

    def line(self, c, axis):
        """The line a coordinate lies beside, or None."""
        best = min(self.lines[axis], key=lambda l: abs(l - c))
        return best if abs(best - c) <= PLANS['tolerance_mm'] else None

    def onto(self, c, axis, line):
        """A coordinate on a line: whose line it was is kept where that moved anything."""
        if abs(line - c) > 1e-6:
            self.used.add(self.whose[axis].get(line, 'figures'))
        return line

    def lines_used(self):
        return WHOSE[tuple(sorted(self.used)) or ('model',)]

    def true(self, p, keep=None):
        """A point of a sketch, on the lines it lies beside. `keep`: the places a markup is to stay
        at although a line is near, across and along."""
        m = self.here(p)
        s = [self.line(m[0], 0), self.line(m[1], 1)]
        for n, axis in enumerate(('across', 'along')):
            if keep and any(abs(m[n] - v) <= KEEP_MM for v in keep.get(axis, [])):
                s[n] = None
        if s[0] is None and s[1] is None:
            return p
        return self.page([m[i] if s[i] is None else self.onto(m[i], i, s[i]) for i in (0, 1)])


class Motion:
    """Where the points of one markup go; `far`: how far the farthest went, mm on paper."""

    def __init__(self, to, poly=None):
        self.to, self.whole, self.far = to, poly, 0.0
        self.words = {}             # the texts that read otherwise now: number -> (words, how many times as wide)

    def at(self, p):
        q = self.to(p)
        if math.dist(p, q) < 1e-7:
            return p
        self.far = max(self.far, math.dist(p, q))
        return q

    def poly(self, pts, closed):
        out = self.whole(pts, closed) if self.whole else None
        if out is None:
            return [self.at(p) for p in pts]
        self.far = max([self.far] + [math.dist(p, q) for p, q in zip(pts, out)])
        return out

    def by(self, c):
        q = self.at(c)
        return q[0] - c[0], q[1] - c[1]


def slide(dx, dy):
    return Motion(lambda p: [p[0] + dx, p[1] + dy])


STILL = lambda: Motion(lambda p: p)


# ================================================================ elements
def outline(e):
    pts = []
    for t in e.get('texts') or []:
        pts += [t['baseline_mm'], t['cap_top_left_mm']]
    for l in e.get('lines') or []:
        pts += l['points']
    for key in ('regions', 'fills', 'masks'):
        for r in e.get(key) or []:
            for lp in r['loops']:
                pts += lp
    for el in e.get('ellipses') or []:
        c = el['centre']
        pts += [[c[0] - el['rx_mm'], c[1] - el['ry_mm']], [c[0] + el['rx_mm'], c[1] + el['ry_mm']]]
    xs, ys = [p[0] for p in pts], [p[1] for p in pts]
    return min(xs), min(ys), max(xs), max(ys)


def middle(e):
    bb = outline(e)
    return [(bb[0] + bb[2]) / 2, (bb[1] + bb[3]) / 2]


def frame_middle(e):
    f = e['text_frame_mm']
    return [sum(p[0] for p in f) / len(f), sum(p[1] for p in f) / len(f)]


def text_middle(t):
    a, b, c = math.radians(t['rotation_deg']), t['baseline_mm'], t['cap_top_left_mm']
    return [(b[0] + c[0]) / 2 + math.cos(a) * t['width_mm'] / 2, (b[1] + c[1]) / 2 + math.sin(a) * t['width_mm'] / 2]


def go(e, m, leaders=True):
    """One element through a motion. Its texts and its text box keep their shape; what does not
    move stays as it is written."""
    if e.get('arcs'):
        raise SystemExit('%s has arcs: to_model.py does not move those' % e['id'])
    r = lambda p: [round(p[0], 3), round(p[1], 3)]
    same = lambda old, new: all(p is q for p, q in zip(old, new))
    for l in e.get('lines') or []:
        new = m.poly(l['points'], l['closed'])
        if not same(l['points'], new):
            l['points'] = [r(p) for p in new]
    for key in ('regions', 'fills', 'masks'):
        for x in e.get(key) or []:
            for n, lp in enumerate(x['loops']):
                new = m.poly(lp, True)
                if not same(lp, new):
                    x['loops'][n] = [r(p) for p in new]
    for el in e.get('ellipses') or []:
        new = m.at(el['centre'])
        if new is not el['centre']:
            el['centre'] = r(new)
    for i, t in enumerate(e.get('texts') or []):
        dx, dy = m.by(text_middle(t))
        if dx == 0 and dy == 0 and i not in m.words:
            continue
        if i in m.words:
            words, times = m.words[i]
            a, wide = math.radians(t['rotation_deg']), t['width_mm'] * times
            dx -= math.cos(a) * (wide - t['width_mm']) / 2
            dy -= math.sin(a) * (wide - t['width_mm']) / 2
            t['text'], t['width_mm'] = words, round(wide, 3)
        t['baseline_mm'] = r([t['baseline_mm'][0] + dx, t['baseline_mm'][1] + dy])
        t['cap_top_left_mm'] = r([t['cap_top_left_mm'][0] + dx, t['cap_top_left_mm'][1] + dy])
    if e.get('text_frame_mm'):
        f = e['text_frame_mm']
        dx, dy = m.by(frame_middle(e))
        if dx or dy:
            e['text_frame_mm'] = [r([p[0] + dx, p[1] + dy]) for p in f]
    if leaders:
        for l in e.get('leaders') or []:
            new = [m.at(p) for p in l['points']]
            if not same(l['points'], new):
                l['points'] = [r(p) for p in new]
                l['tip'] = l['points'][-1]


AFTER = {'excluded': ('comment', 'calibration'),
         'texts': ('comment', 'calibration', 'excluded', 'lines', 'arcs', 'ellipses', 'regions', 'fills', 'masks')}


def put(e, key, value):
    """A new key of an element, where the data has it."""
    old = list(e.items())
    at = max(i for i, (k, _) in enumerate(old) if k in AFTER[key]) + 1
    e.clear()
    e.update(old[:at] + [(key, value)] + old[at:])


def say(e, words):
    if e.get('moved'):
        raise SystemExit('%s says already what moved it: %s' % (e['id'], e['moved']))
    e['moved'] = words


# ================================================================ the dashboard's records
def mm(p):
    return [p[0] * PT, H - p[1] * PT]


def pt(p):
    return [p[0] / PT, (H - p[1]) / PT]


def pieces(d):
    """A path as its pieces: [the letters, the points in mm, closed]."""
    out, nums, letter = [], [], None
    for tok in TOKEN.findall(d):
        if tok == 'Z':
            out[-1][2] = True
        elif tok in 'MLC':
            letter = tok
        else:
            nums.append(float(tok))
            if len(nums) == (6 if letter == 'C' else 2):
                pts = [mm(nums[i:i + 2]) for i in range(0, len(nums), 2)]
                if letter == 'M':
                    out.append([['M'], pts, False])
                    letter = 'L'
                else:
                    out[-1][0].append(letter)
                    out[-1][1] += pts
                nums = []
    return out


def path_of(ps):
    d = ''
    for letters, pts, closed in ps:
        q, i = [pt(p) for p in pts], 0
        for c in letters:
            n = 3 if c == 'C' else 1
            d += c + ' '.join('%s %s' % (items.n2(x), items.n2(y)) for x, y in q[i:i + n])
            i += n
        d += 'Z' if closed else ''
    return d


def grown(bb, old, new):
    """An outline that went with its points."""
    a, b = items.box(old), items.box(new)
    return [items.r2(v + b[i] - a[i]) for i, v in enumerate(bb)]


def record_text_middle(t):
    x = t['x'] + t['dx'] * t['w'] / 2 + t['dy'] * 0.36 * t['z']
    y = t['y'] + t['dy'] * t['w'] / 2 - t['dx'] * 0.36 * t['z']
    return mm([x, y])


def extent(it):
    return items.box([q for g in it['g'] for q in (g['bb'][:2], g['bb'][2:])] + [q for t in it['tx'] for q in items.text_box(t)])


def go_record(it, e, m, tips=None, went=None):
    """The dashboard's record of an element through the motion the element went through. With
    `tips` (where the element's leaders pointed before) its leaders are drawn again from the
    element; with `went` (which tip went how far) they go along with their tips as they are."""
    before = extent(it) if it['g'] or it['tx'] else None
    for g in it['g']:
        if g.get('r') == 'leader' and (tips is not None or went is not None):
            continue
        ps = pieces(g['d'])
        old, still = [pt(p) for _, pts, _ in ps for p in pts], True
        for piece in ps:
            new = m.poly(piece[1], piece[2])
            still = still and all(p is q for p, q in zip(piece[1], new))
            piece[1] = new
        if still:
            continue
        g['d'] = path_of(ps)
        g['bb'] = grown(g['bb'], old, [pt(p) for _, pts, _ in ps for p in pts])
        if 'e' in g:
            c = pt(m.at(mm(g['e'][:2])))
            g['e'] = [items.r2(c[0]), items.r2(c[1])] + g['e'][2:]
    for i, t in enumerate(it['tx']):
        dx, dy = m.by(record_text_middle(t))
        if dx == 0 and dy == 0 and i not in m.words:
            continue
        dx, dy = dx / PT, -dy / PT
        if i in m.words:
            words, times = m.words[i]
            wide = t['w'] * times
            dx -= t['dx'] * (wide - t['w']) / 2
            dy -= t['dy'] * (wide - t['w']) / 2
            t['s'], t['w'] = words, items.r2(wide)
        t['x'], t['y'] = items.r2(t['x'] + dx), items.r2(t['y'] + dy)
    if tips is not None:
        leaders(it, e, tips)
    if went is not None:
        leaders_along(it, went)
    if before:
        after = extent(it)
        for key in ('bb', 'rect'):
            it[key] = [items.r2(v + after[i] - before[i]) for i, v in enumerate(it[key])]


def leaders(it, e, tips):
    """A note's leaders, drawn again from the element: the line, and a head of the size it had."""
    lead = [g for g in it['g'] if g.get('r') == 'leader']
    lines, heads = [g for g in lead if not g['f']], [g for g in lead if g['f']]
    want = [[pt(p) for p in l['points']] for l in e['leaders']]
    if len(lines) != 1 or len(heads) != len(want):
        raise SystemExit('%s: its leaders on the dashboard are not as expected' % e['id'])
    lines[0]['d'] = ''.join(items.path(p) for p in want)
    lines[0]['bb'] = items.box([q for p in want for q in p])
    for h in heads:
        old = pieces(h['d'])[0][1]
        n = min(range(len(tips)), key=lambda j: min(math.dist(tips[j], q) for q in old))
        head = items.head(want[n][-1], want[n][-2], None, math.dist(old[0], old[1]) / PT)
        h['d'], h['bb'] = head['d'], head['bb']


def real_leaders(e):
    """A note's leaders, and apart from them the open arrowheads Bluebeam lists among them: three
    points, the tip of a leader in the middle."""
    tips = [l['points'][-1] for l in e['leaders']]
    heads = [l for l in e['leaders'] if len(l['points']) == 3 and
             any(t is not l['points'][-1] and math.dist(l['points'][1], t) < 0.01 for t in tips)]
    return [l for l in e['leaders'] if not any(l is h for h in heads)], heads


def leaders_along(it, went):
    """A note's leaders on the dashboard where their tips went a little: a line's end goes with its
    tip, an arrowhead goes whole."""
    by = lambda p: next((d for t, d in went.items() if math.dist(p, t) < 0.05), None)
    for g in it['g']:
        if g.get('r') != 'leader':
            continue
        ps, far = pieces(g['d']), False
        old = [pt(p) for _, pts, _ in ps for p in pts]
        for piece in ps:
            pts = piece[1]
            if g['f'] or (len(pts) == 3 and by(pts[1])):            # a filled head, or an open one
                d = next((by(p) for p in pts if by(p)), None)
                if d:
                    piece[1], far = [[p[0] + d[0], p[1] + d[1]] for p in pts], True
            elif by(pts[-1]):
                d = by(pts[-1])
                pts[-1], far = [pts[-1][0] + d[0], pts[-1][1] + d[1]], True
        if far:
            g['d'] = path_of(ps)
            g['bb'] = grown(g['bb'], old, [pt(p) for _, pts, _ in ps for p in pts])


# ================================================================ dimensions
def dimension(e, a2, b2, wider=0.0):
    """Where the points of a dimension go when its ends go to a2 and b2: along it the arrowheads
    stay as they are at their ends and the gap for the figure stays in the middle, `wider` by as
    much as the figure is; across it nothing changes."""
    a, b = e['lines'][0]['points'][0], e['lines'][1]['points'][0]
    long, long2 = math.dist(a, b), math.dist(a2, b2)
    u, u2 = [(b[i] - a[i]) / long for i in (0, 1)], [(b2[i] - a2[i]) / long2 for i in (0, 1)]
    n, n2 = (-u[1], u[0]), (-u2[1], u2[0])
    ts = lambda p: ((p[0] - a[0]) * u[0] + (p[1] - a[1]) * u[1], (p[0] - a[0]) * n[0] + (p[1] - a[1]) * n[1])
    lo, hi = None, None
    for l in e['lines'][2:]:
        if l['closed'] or len(l['points']) != 2:
            continue
        (t0, s0), (t1, s1) = ts(l['points'][0]), ts(l['points'][1])
        if abs(s1 - s0) > 0.05 * max(abs(t1 - t0), 1e-9):
            continue
        t0, t1 = min(t0, t1), max(t0, t1)
        if -0.01 * long <= t0 and t1 <= 1.01 * long and not (t0 < 0.1 * long and t1 > 0.9 * long):
            if t0 < 0.1 * long:
                lo = t1
            elif t1 > 0.9 * long:
                hi = t0
    knots = [(0.0, 0.0), (long, long2)]
    if lo is not None and hi is not None and lo < hi:
        mid, half = (lo + hi) / 2 * long2 / long, (hi - lo) / 2 + wider / 2
        knots[1:1] = [(lo, max(0.0, mid - half)), (hi, min(long2, mid + half))]

    def along(t):
        if t <= 0:
            return t
        if t >= long:
            return long2 + t - long
        for (t0, v0), (t1, v1) in zip(knots, knots[1:]):
            if t <= t1:
                return v0 + (v1 - v0) * (t - t0) / (t1 - t0) if t1 > t0 else v0
        return long2

    def to(p):
        t, s = ts(p)
        t = along(t)
        return [a2[0] + u2[0] * t + n2[0] * s, a2[1] + u2[1] * t + n2[1] * s]

    def whole(pts, closed):
        own = {(round(p[0], 2), round(p[1], 2)) for p in pts}
        if not closed or len(own) != 3:
            return None
        tip = min(pts, key=lambda p: min(abs(ts(p)[0]), abs(ts(p)[0] - long)))       # an arrowhead: whole, with its tip
        q = to(tip)
        if math.dist(q, tip) < 1e-7:
            return pts
        return [[p[0] + q[0] - tip[0], p[1] + q[1] - tip[1]] for p in pts]

    return Motion(to, whole)


def dimension_ends(plan, e, put):
    """Where the two measured points of a dimension go, and what it measures there, in the model's
    millimetres. A dimension along a direction of the plan: an end beside a line goes onto it; with
    one end only beside a line the other goes as far the same way, so that it measures what it did.
    One that runs askew stays."""
    a, b = e['lines'][0]['points'][0], e['lines'][1]['points'][0]
    A, B = plan.here(a), plan.here(b)
    d, long = (B[0] - A[0], B[1] - A[1]), math.dist(A, B)
    axis = 0 if abs(d[0]) >= SQUARE * long else 1 if abs(d[1]) >= SQUARE * long else None
    if axis is None:
        return a, b, long
    if 'ends' in put:
        sa, sb = [min(put['ends'], key=lambda v: abs(v - c[axis])) for c in (A, B)]
    else:
        sa, sb = plan.line(A[axis], axis), plan.line(B[axis], axis)
    if sa is not None and sb is not None and sa != sb:
        A[axis], B[axis] = plan.onto(A[axis], axis, sa), plan.onto(B[axis], axis, sb)
    elif sa is not None and sb is None:
        A[axis], B[axis] = plan.onto(A[axis], axis, sa), B[axis] + sa - A[axis]
    elif sb is not None and sa is None:
        A[axis], B[axis] = A[axis] + sb - B[axis], plan.onto(B[axis], axis, sb)
    else:
        return a, b, long
    A[1 - axis] = B[1 - axis] = (A[1 - axis] + B[1 - axis]) / 2         # square to the plan, as what it measures is
    a2, b2 = plan.page(A), plan.page(B)
    if math.dist(a, a2) < 1e-7 and math.dist(b, b2) < 1e-7:
        return a, b, long
    return a2, b2, abs(B[axis] - A[axis])


def figure(old, value):
    """A dimension's figure for what it measures now, written as the old one is; None where the
    old one still says it."""
    m = FIGURE.match(old or '')
    if not m:
        return None
    places = len(m.group(2)) - 1 if m.group(2) else 0
    was = float(m.group(1).replace(',', '') + (m.group(2) or ''))
    if abs(value - was) <= max(0.75 * 10 ** -places, 0.06):
        return None
    new = '{:,.{}f} mm'.format(round(value, places), places)
    return None if new == old else new


def advance(words):
    return sum(ADVANCE[c] for c in words)


# ================================================================ one plan
def kind(e):
    """How a markup takes part: 'dim', 'note' (its leaders point at the sketch), 'points' (a sketch:
    each corner for itself), 'whole' (a circle or a small symbol: by its middle), or None."""
    if e.get('excluded') or e.get('mark') or e.get('view_title'):
        return None
    if e['category'] == 'dim':
        return 'dim' if len(e.get('lines') or []) >= 2 else None
    if e['category'] == 'text':
        return 'note' if e.get('leaders') else None
    if e['category'] not in ('sketch', 'shape', 'line', 'region'):
        return None
    if e.get('ellipses') and not e.get('lines') and not e.get('regions'):
        return 'whole'
    bb = outline(e)
    return 'whole' if max(bb[2] - bb[0], bb[3] - bb[1]) < SMALL_MM else 'points'


def boxed(plan, e, to):
    """A motion that takes an element's outline, across and along, to a box given the same way."""
    pts = [plan.here(p) for p in (outline(e)[:2], outline(e)[2:])]
    lo, hi = [min(p[i] for p in pts) for i in (0, 1)], [max(p[i] for p in pts) for i in (0, 1)]

    def one(p):
        m = plan.here(p)
        return plan.page([to[i] + (m[i] - lo[i]) * (to[i + 2] - to[i]) / (hi[i] - lo[i]) for i in (0, 1)])
    return Motion(one)


def grids(plan, d, listed, defs, by_name, report):
    """The grids of a plan onto the model's: line, bubble and name together, and the line the view lists."""
    for g, out in zip(listed, defs):
        a, b = plan.here(g['line'][0]), plan.here(g['line'][1])
        axis = 1 if abs(b[0] - a[0]) > abs(b[1] - a[1]) else 0       # the coordinate the line keeps
        now = (a[axis] + b[axis]) / 2
        true = plan.line(now, axis)
        if true is None or abs(true - now) < 1e-6:
            continue
        zero = plan.page([0, 0])
        there = plan.page([true - now if axis == 0 else 0, true - now if axis == 1 else 0])
        dx, dy = there[0] - zero[0], there[1] - zero[1]
        for n in g['els']:
            e = d['elements'][n]
            go(e, slide(dx, dy))
            go_record(by_name[e['markup']], e, slide(dx, dy))
            LOG.append((e['id'], 'grid', abs(true - now), ''))
        out['line_mm'] = [[round(p[0] + dx, 3), round(p[1] + dy, 3)] for p in out['line_mm']]
        report.append('%s grid %s: %.1f mm onto the model\'s' % (plan.key, g['name'], abs(true - now)))


def plan_elements(plan, d, mine, by_name, report):
    """Every markup of one plan through its motion."""
    moved, figures, takes = 0, [], {}
    unknown = (set(plan.put) | set(plan.keep)) - {e['id'] for e in mine if kind(e)}
    if unknown:
        raise SystemExit('plans.json: %s has nothing to do with %s' % (plan.key, sorted(unknown)))
    for e in mine:
        put, how = plan.put.get(e['id'], {}), kind(e)
        if how is None:
            continue
        plan.used = set()
        it, tips, went, old, new = by_name[e['markup']], None, None, None, None
        if 'box' in put:
            m = boxed(plan, e, put['box'])
        elif how == 'points':
            m = Motion(lambda p, keep=plan.keep.get(e['id']): plan.true(p, keep))
        elif how == 'whole':
            c = middle(e)
            q = plan.true(c)
            m = slide(q[0] - c[0], q[1] - c[1])
        elif how == 'note':
            (real, heads), m, went = real_leaders(e), STILL(), {}
            was = [l['points'][-1] for l in real]
            for l, p in zip(real, was):
                q = plan.page(put['tip']) if 'tip' in put else plan.true(p)
                if math.dist(p, q) < 1e-7:
                    continue
                m.far = max(m.far, math.dist(p, q))
                went[tuple(p)] = (q[0] - p[0], q[1] - p[1])
                l['points'][-1] = [round(q[0], 3), round(q[1], 3)]
                l['tip'] = l['points'][-1]
            if not went:
                continue
            for h in heads:                     # an open arrowhead goes with the tip it is at
                by = went.get(tuple(h['points'][1]))
                if by:
                    h['points'] = [[round(p[0] + by[0], 3), round(p[1] + by[1], 3)] for p in h['points']]
                    h['tip'] = h['points'][-1]
            if 'tip' in put:                    # sent somewhere else: its leader is drawn again, head and all
                if heads:
                    raise SystemExit('%s has open arrowheads: to_model.py does not point those anew' % e['id'])
                tips, went = was, None
        else:
            a, b = e['lines'][0]['points'][0], e['lines'][1]['points'][0]
            a2, b2, value = dimension_ends(plan, e, put)
            old = e['texts'][0]['text'] if e.get('texts') else e['comment']
            new = figure(old, value)
            if a2 is a and b2 is b and not new:
                continue
            times = advance(new) / advance(old) if new and e.get('texts') else 1.0
            m = dimension(e, a2, b2, e['texts'][0]['width_mm'] * (times - 1) if e.get('texts') else 0.0)
            if new and e.get('texts'):
                m.words[0] = (new, times)
        if how != 'note' or 'box' in put:
            go(e, m)
        if new:
            if e['comment'] != old or it['ct'] != old:
                raise SystemExit('%s: its comment is not its figure' % e['id'])
            e['comment'] = it['ct'] = new
        go_record(it, e, m, tips, went)
        far = m.far * plan.k
        if not far and not new:
            continue
        why = put.get('why') or (plan.sketched or READS % plan.lines_used() if new else
                                 TRUED % (plan.lines_used(), int(round(far))) if far >= SAY_MM else None)
        if why:
            say(e, why.replace('{old}', old or '').replace('{new}', new or ''))
            it['moved'] = e['moved']
        LOG.append((e['id'], how, far, e.get('moved', '')))
        moved += 1
        if new:
            figures.append('%s %s -> %s' % (e['id'], old, new))
        if 'takes' in put:
            takes[e['id']] = put['takes']
    by_id = {e['id']: e for e in d['elements']}
    for i, other in takes.items():
        take(by_id[i], by_id[other], by_name)
    report.append('%s: %d markups onto the model\'s lines%s' % (plan.key, moved, '; ' + ', '.join(figures) if figures else ''))


def take(e, typed, by_name):
    """A figure typed beside a dimension becomes the dimension's own: it goes level with the middle
    of the dimension, as far from its line as it was typed."""
    a, b = next(l['points'] for l in e['lines'][2:] if not l['closed'] and len(l['points']) == 2)
    mid, c = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2], frame_middle(typed)
    upright = abs(b[0] - a[0]) < abs(b[1] - a[1])
    dx, dy = (0.0, mid[1] - c[1]) if upright else (mid[0] - c[0], 0.0)
    r = lambda p: [round(p[0] + dx, 3), round(p[1] + dy, 3)]
    if e.get('texts') or typed.get('excluded'):
        raise SystemExit('%s cannot take %s' % (e['id'], typed['id']))
    put(e, 'texts', [dict(t, baseline_mm=r(t['baseline_mm']), cap_top_left_mm=r(t['cap_top_left_mm'])) for t in typed['texts']])
    put(typed, 'excluded', PLANS['taken'])
    it, other = by_name[e['markup']], by_name[typed['markup']]
    before = extent(it)
    it['tx'] = [dict(t, x=items.r2(t['x'] + dx / PT), y=items.r2(t['y'] - dy / PT)) for t in other['tx']]
    after = extent(it)
    for key in ('bb', 'rect'):
        it[key] = [items.r2(v + after[i] - before[i]) for i, v in enumerate(it[key])]
    other['sup'] = PLANS['taken']
    LOG.append((typed['id'], 'taken', 0.0, PLANS['taken']))


# ================================================================ a plan drawn again
def redraw(key, spec, d, by_name, report):
    """A plan sketched to no scale: every markup to where plans.json has it, at the plan's scale."""
    plan = Plan(key, dict(spec, u=[1, 0], v=[0, 1], lines=[]))
    view = next(v for v in d['views'] if v['id'] == key)
    if float(view['scale']) != plan.k:
        raise SystemExit('%s is drawn again 1:%g and its view is 1:%g' % (key, plan.k, view['scale']))
    by_id = {e['id']: e for e in d['elements']}
    listed = set(spec['boxes']) | set(spec['rings']) | set(spec['notes']) | set(spec['stays'])
    mine = {e['id'] for e in d['elements'] if e.get('view') == key}
    if listed != mine:
        raise SystemExit('plans.json: %s does not list %s' % (key, sorted(listed ^ mine)))

    def done(e, m, why, tips=None):
        say(e, why)
        it = by_name[e['markup']]
        go_record(it, e, m, tips)
        it['moved'] = e['moved']
        LOG.append((e['id'], 'drawn again', m.far * plan.k, why))

    for i, box in spec['boxes'].items():
        e = by_id[i]
        bb, to = outline(e), [plan.page(box['box'][:2]), plan.page(box['box'][2:])]
        m = Motion(lambda p, bb=bb, to=to: [to[0][n] + (p[n] - bb[n]) * (to[1][n] - to[0][n]) / (bb[n + 2] - bb[n]) for n in (0, 1)])
        go(e, m)
        done(e, m, box.get('why', spec['why']))
    for i, ring in spec['rings'].items():
        e = by_id[i]
        was = e['lines'][0]['points']
        if len(e['lines']) != 1 or len(was) != len(ring['points']):
            raise SystemExit('plans.json: %s has %d corners' % (i, len(was)))
        there = [plan.page(q) for q in ring['points']]
        m = Motion(lambda p, was=was, there=there: there[min(range(len(was)), key=lambda n: math.dist(was[n], p))])
        go(e, m)
        done(e, m, ring.get('why', spec['why']))
    for i, note in spec['notes'].items():
        e = by_id[i]
        tips = [l['points'][-1] for l in e['leaders']]
        if 'tip' in note:               # the whole note goes with what it points at
            q = plan.page(note['tip'])
            m = slide(q[0] - tips[0][0], q[1] - tips[0][1])
            go(e, m)
        else:                           # the note to its place, each leader a short way out of it and on to its tip
            c, q = frame_middle(e), plan.page(note['at'])
            m = slide(q[0] - c[0], q[1] - c[1])
            if len(note['leaders']) != len(e['leaders']):
                raise SystemExit('plans.json: %s has %d leaders' % (i, len(e['leaders'])))
            for l, lead in zip(e['leaders'], note['leaders']):
                start, elbow = l['points'][0], l['points'][1]
                way = math.dist(start, elbow)
                l['points'] = [start, [start[n] + (elbow[n] - start[n]) * lead['land_mm'] / way for n in (0, 1)]]
            go(e, m)
            for l, lead in zip(e['leaders'], note['leaders']):
                tip = plan.page(lead['tip'])
                l['points'].append([round(tip[0], 3), round(tip[1], 3)])
                l['tip'] = l['points'][-1]
        done(e, m, spec['why'], tips)
    view['grids'] = [{'name': g['name'], 'line_mm': [[items.r2(c) for c in plan.page(q)] for q in g['line']],
                      'note': spec['grid_note']} for g in spec['grids']]
    report.append('%s: drawn again to the model, %d markups' % (key, len(listed) - len(spec['stays'])))


# ================================================================ a grid's name
def rename(d, g, by_name):
    """The bubble of a grid that says another name than the model's: the model's name on it."""
    if len(g['says']) != len(g['name']):
        raise SystemExit('views.json: %s and %s are not as long' % (g['says'], g['name']))

    def write(runs, key):
        at = 0
        for t in runs:
            t[key] = g['name'][at:at + len(t[key])]
            at += len(t[key])

    for n in g['els']:
        e = d['elements'][n]
        if e['category'] != 'text' or ''.join(t['text'] for t in e['texts']) != g['says']:
            continue
        it = by_name[e['markup']]
        if ''.join(t['s'] for t in it['tx']) != g['says'] or e['comment'] != g['says'] or it['ct'] != g['says']:
            raise SystemExit('%s: the bubble does not read %s everywhere' % (e['id'], g['says']))
        write(e['texts'], 'text')
        write(it['tx'], 's')
        e['comment'] = it['ct'] = g['name']
        say(e, RENAMED % (g['says'], g['name']))
        it['moved'] = e['moved']
        LOG.append((e['id'], 'renamed', 0.0, e['moved']))
        return
    raise SystemExit('views.json: none of %s is a bubble that says %s' % (g['els'], g['says']))


# ================================================================ a sheet
def build(sid, d, recs, listed):
    """One sheet: its plans onto the model's lines. `listed`: its views as views.json has them.
    What was done comes back, a line for each plan."""
    report = []
    by_name = {r['nm']: r for r in recs if r['type'] == 'item'}
    for v, view in zip(listed, d['views']):
        places = [(v, view, lambda e, i=view['id']: e.get('view') == i)]
        places += [(p, part, lambda e, i=part['id']: e.get('part') == i) for p, part in zip(v.get('parts', []), view.get('parts', []))]
        for src, out, within in places:
            for g in src.get('grids', []):
                if g.get('says'):
                    rename(d, g, by_name)
            if out['id'] not in PLANS['plans']:
                continue
            plan = Plan(out['id'], PLANS['plans'][out['id']])
            if float(view['scale']) != plan.k:
                raise SystemExit('plans.json: %s is sketched 1:%g and views.json says 1:%g' % (out['id'], plan.k, view['scale']))
            grids(plan, d, src.get('grids', []), out.get('grids', []), by_name, report)
            plan_elements(plan, d, [e for e in d['elements'] if within(e)], by_name, report)
        if view['id'] in PLANS['redrawn']:
            redraw(view['id'], PLANS['redrawn'][view['id']], d, by_name, report)
    return report
