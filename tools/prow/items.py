"""Dashboard records made from the Revit data: the details drawn again, their hatches, and what the
engineer's own markups look like after `details.build` moved or left them out.

The dashboard counts in PDF points, y down, from the page's top left corner; the Revit data in
millimetres, y up, from its bottom left. A path may hold only M, L, C and Z: that is all the
dashboard's DXF export reads.
"""
import math

import hatches

PT = 25.4 / 72
H = 594.078
HEAD = 2.4                  # an arrowhead's length, mm


def n2(v):
    s = ('%.2f' % v).rstrip('0').rstrip('.')
    return '0' if s in ('', '-0') else s


def r2(v):
    v = round(v, 2)
    return 0.0 if v == 0 else v


def px(p):
    return p[0] / PT, (H - p[1]) / PT


def path(points, closed=False):
    return 'M' + 'L'.join('%s %s' % (n2(x), n2(y)) for x, y in points) + ('Z' if closed else '')


def box(points):
    xs, ys = [p[0] for p in points], [p[1] for p in points]
    return [r2(min(xs)), r2(min(ys)), r2(max(xs)), r2(max(ys))]


def curve(c, r, a0, a1):
    """An arc as Bezier curves of a quarter turn at most; centre and radius in mm, degrees."""
    n = max(1, int(math.ceil(abs(a1 - a0) / 90.0 - 1e-9)))
    step = math.radians((a1 - a0) / n)
    k = 4.0 / 3.0 * math.tan(step / 4)
    at = lambda a: (c[0] + r * math.cos(a), c[1] + r * math.sin(a))
    pts, out = [at(math.radians(a0))], []
    out.append('M%s %s' % tuple(n2(v) for v in px(pts[0])))
    for i in range(n):
        a = math.radians(a0) + i * step
        b = a + step
        p, q = at(a), at(b)
        h1 = p[0] - k * r * math.sin(a), p[1] + k * r * math.cos(a)
        h2 = q[0] + k * r * math.sin(b), q[1] - k * r * math.cos(b)
        out.append('C' + ' '.join(n2(v) for w in (h1, h2, q) for v in px(w)))
        pts += [at(a + step * j / 6) for j in range(1, 7)]
    return ''.join(out), box([px(p) for p in pts])


def stroke(style):
    """Colour, width and dashes of a line style, as the dashboard has them."""
    out = {'s': style['colour'], 'f': None, 'w': r2(style['weight_mm'] / PT)}
    if style['dash_mm']:
        out['da'] = [r2(d / PT) for d in style['dash_mm']]
    return out


def head(tip, frm, colour, side=None):
    """An arrowhead at a leader's tip; side: Bluebeam's, three equal sides."""
    d = math.dist(tip, frm) or 1.0
    u = (tip[0] - frm[0]) / d, (tip[1] - frm[1]) / d
    long, half = (side * math.sqrt(3) / 2, side / 2) if side else (HEAD / PT, HEAD / PT / 5)
    b = tip[0] - u[0] * long, tip[1] - u[1] * long
    pts = [(b[0] - u[1] * half, b[1] + u[0] * half), tip, (b[0] + u[1] * half, b[1] - u[0] * half)]
    return {'d': path(pts + pts[:1], True), 's': colour, 'f': colour, 'w': 0.37, 'bb': box(pts), 'r': 'leader', 'l': None}


def text(t, style):
    a = math.radians(t['rotation_deg'])
    x, y = px(t['baseline_mm'])
    out = {'s': t['text'], 'x': r2(x), 'y': r2(y), 'dx': round(math.cos(a), 4), 'dy': round(-math.sin(a), 4) or 0.0,
           'z': style['size_pt'], 'f': 'bold' if style['bold'] else 'sans', 'fn': 'Arial-BoldMT' if style['bold'] else 'ArialMT',
           'c': style['colour'], 'w': r2(t['width_mm'] / PT), 'wf': style['width_factor'], 'asc': 1.039, 'desc': -0.324, 'l': t['layer']}
    if style.get('italic'):
        # the window slants it; a DXF file's text has the one upright style
        out.update(fn='Arial-ItalicMT', it=1)
    return out


def text_box(t):
    """The corners of a line of text."""
    up, down = t['z'] * 0.72, -t['z'] * 0.2
    return [(t['x'] + s * t['w'] * t['dx'] + h * t['dy'], t['y'] + s * t['w'] * t['dy'] - h * t['dx']) for s in (0, 1) for h in (up, down)]


def item(e, i, about, styles, patterns):
    """The dashboard's item for a new element; patterns: region type -> its record on the sheet."""
    lines, texts, regions = styles
    g, pts = [], []
    for r in e.get('regions', []):
        kind, loops = regions[r['type']], [[px(p) for p in lp] for lp in r['loops']]
        one = {'d': ''.join(path(lp, True) for lp in loops), 's': None, 'f': kind['solid_colour'], 'w': 0}
        if r['boundary_style']:
            one.update(stroke(lines[r['boundary_style']]), f=kind['solid_colour'])
        one['bb'] = box([p for lp in loops for p in lp])
        if r['type'] in patterns:
            one['pf'] = patterns[r['type']]['id']
        if r['fill_rule'] == 'evenodd':
            one['fr'] = 'evenodd'
        one.update(l='MK-HATCH', rl=r['layer'])
        g.append(one)
    for l in e.get('lines', []):
        p = [px(q) for q in l['points']]
        g.append(dict({'d': path(p, l['closed'])}, **dict(stroke(lines[l['style']]), bb=box(p), l=l['layer'])))
    for a in e.get('arcs', []):
        d, bb = curve(a['centre'], a['radius_mm'], a['from_deg'], a['to_deg'])
        g.append(dict({'d': d}, **dict(stroke(lines[a['style']]), bb=bb, l=a['layer'])))
    for f in e.get('fills', []):
        loops = [[px(p) for p in lp] for lp in f['loops']]
        g.append({'d': ''.join(path(lp, True) for lp in loops), 's': None, 'f': f['colour'], 'w': 0,
                  'bb': box([p for lp in loops for p in lp]), 'l': f['layer']})
    tx = [text(t, texts[t['type']]) for t in e.get('texts', [])]
    for l in e.get('leaders', []):
        p, colour = [px(q) for q in l['points']], tx[0]['c']
        g.append({'d': path(p), 's': colour, 'f': None, 'w': 0.37, 'bb': box(p), 'r': 'leader', 'l': None})
        g.append(head(p[-1], p[-2], colour))
    for one in g:
        pts += [one['bb'][:2], one['bb'][2:]]
    for t in tx:
        pts += text_box(t)
    bb = box(pts)
    layer = {'region': 'MK-HATCH', 'dim': 'MK-DIM', 'text': 'MK-TEXT'}.get(e['category'], 'MK-LINES')
    out = {'type': 'item', 'i': i, 'nm': e['markup'], 'k': e['kind'], 't': 'Redrawn', 'sj': about, 'it': '', 'cat': e['category'],
           'lay': layer, 'ex': None, 'au': e['author'], 'dt': e['date'], 'ct': e['comment'] or '', 'sc': None, 'rt': None, 'grp': None,
           'bb': bb, 'rect': bb, 'g': g, 'tx': tx, 'rd': 1}
    return out


def pattern(pid, region, hatch, loops):
    """A pattern record that draws a hatch over all its regions on a sheet in one piece."""
    xs, ys = [p[0] for lp in loops for p in lp], [p[1] for lp in loops for p in lp]
    x0, y0, x1, y1 = min(xs) - 1, min(ys) - 1, max(xs) + 1, max(ys) + 1
    w, h = (x1 - x0) / PT, (y1 - y0) / PT
    rel = lambda p: ((p[0] - x0) / PT, (y1 - p[1]) / PT)
    d = ''.join(path([rel(a), rel(b)]) for a, b in hatches.strokes(hatch['lines'], x0, y0, x1, y1))
    return {'type': 'pattern', 'id': pid, 'name': region['name'], 'x': r2(x0 / PT), 'y': r2((H - y1) / PT), 'w': r2(w), 'h': r2(h),
            'bg': region['background'], 'g': [
                {'d': path([(0, 0), (w, 0), (w, h), (0, h)], True), 's': None, 'f': region['background'], 'w': 0},
                {'d': d, 's': region['pattern_colour'], 'f': None, 'w': 0.3}], 'dxf': hatch['dxf']}


def move(it, e, far):
    """An engineer's own note that `details.build` moved: its box and words go along, its leader is drawn again."""
    dx, dy = far[0] / PT, -far[1] / PT
    leads = [g for g in it['g'] if g.get('r') == 'leader']
    for g in it['g']:
        if g.get('r') == 'leader':
            continue
        nums = g['d'].replace('M', ' M ').replace('L', ' L ').replace('C', ' C ').replace('Z', ' Z ').split()
        out, k = '', 0
        for w in nums:
            if w in 'MLCZ':
                out, k = out + w, 0
                continue
            out += (' ' if out[-1] not in 'MLCZ' else '') + n2(float(w) + (dx if k % 2 == 0 else dy))
            k += 1
        g['d'] = out
        g['bb'] = [r2(v + (dx if j % 2 == 0 else dy)) for j, v in enumerate(g['bb'])]
    for t in it['tx']:
        t['x'], t['y'] = r2(t['x'] + dx), r2(t['y'] + dy)
    if leads:
        line, arrow = leads
        p = [px(q) for q in e['leaders'][0]['points']]
        line['d'], line['bb'] = path(p), box(p)
        tip = head(p[-1], p[-2], None, 9.0 * line['w'])
        arrow['d'], arrow['bb'] = tip['d'], tip['bb']
        it['rd'] = 1
    pts = [q for g in it['g'] for q in (g['bb'][:2], g['bb'][2:])] + [q for t in it['tx'] for q in text_box(t)]
    it['bb'] = box(pts)
    it['rect'] = it['bb']
    it['moved'] = e['moved']


def notes(it):
    """A copied note that is a real one now: text, on the text's own layers."""
    it.update(k='Text', cat='text', lay='MK-TEXT')
    for g in it['g']:
        if g.get('l'):
            g['l'] = 'MK-TEXTBOX' if g['s'] else 'MK-TEXT'
    for t in it['tx']:
        t['l'] = 'MK-TEXT'
