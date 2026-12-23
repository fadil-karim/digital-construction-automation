#!/usr/bin/env python3
"""Reads what the plans are brought to out of the model's IFC file, for tools/prow/to_model.py.

    python3 tools/prow/read_model.py <model.ifc> [tools/prow/model.json]

The hand-over folder has the model as an IFC file (source/model). Some of the engineer's plans
were sketched over it by eye: this takes from the model what such a plan shows - where the grids
are, and the outline in plan of every part of the abutments, the deck and the gabion walls - so
that to_model.py can put the sketches on it.

  * Everything is measured in the bridge's own grids: x from grid BA along grid B1 towards BB, y
    from B1 towards B2, z as in the model; millimetres, to a tenth.
  * `grids`: BA and BB by their x, B1 and B2 by their y. `bearing_deg` is the way x points, on the
    model's shared coordinates, counted from their east towards their north.
  * `parts`: `{"what", "type", "id", "x": [from, to], "y": [from, to], "z": [from, to]}`, and `ring`
    where the outline in plan is not that rectangle (the gabion walls: the corners of what the part
    covers on the ground, one after the other). A round part - a pile, a bollard - has `centre`
    and `diameter` instead. `id` is the element's number in Revit.
  * Left out: the trusses and their bracing, the deck's stiffeners, the handrails, the ground,
    and whatever stands far from the bridge (eight columns do).
  * `from` says which file this was read from and when Revit wrote it. Nothing else of the file's
    header is kept.

Needs ifcopenshell and numpy; nothing else in tools/prow does. A newer model: export it to IFC,
run this on it, then add_views.py - which stops where a plan no longer agrees with it.
"""
import json
import math
import os
import re
import sys

NEAR_MM = 15000.0          # a part further than this from the bridge is not the bridge's
WHAT = (                   # the type's name has this in it -> what the part is
    ('Abutment', 'abutment'), ('Pile Cap', 'pile cap'), ('BORED PILE', 'pile'), ('Blinding', 'blinding'),
    ('300 Cast in situ Concrete', 'base slab'), ('300 Cast Insitu Concrete', 'wall'), ('Gabion', 'gabion wall'),
    ('6 PLATE', 'deck plate'), ('UB254', 'end beam'), ('Bollard', 'bollard'))
ORDER = [w for _, w in WHAT]
ROUND = ('pile', 'bollard')


def header(path):
    with open(path, encoding='utf-8', errors='replace') as f:
        head = f.read(4000)
    name = re.search(r"FILE_NAME\('([^']*)','([^']*)',\([^)]*\),\([^)]*\),'[^']*','([^']*)'", head)
    saves = re.search(r'NumberOfSaves: (\d+)', head)
    if not name:
        raise SystemExit('the file has no FILE_NAME in its header')
    out = {'file': name.group(1), 'written': name.group(2), 'by': name.group(3)}
    if saves:
        out['saves'] = int(saves.group(1))
    return out


def grid_lines(f, np):
    """Every grid's line by its name, two points each, in the model's shared coordinates (mm)."""
    import ifcopenshell.util.placement as placement
    out = {}
    for g in f.by_type('IfcGrid'):
        m = placement.get_local_placement(g.ObjectPlacement)
        for axes in (g.UAxes, g.VAxes, g.WAxes):
            for a in axes or []:
                c = a.AxisCurve
                if not c.is_a('IfcPolyline'):
                    raise SystemExit('grid %s is not a straight line of two points' % a.AxisTag)
                pts = [p.Coordinates for p in c.Points]
                out.setdefault(a.AxisTag, [(m @ np.array([p[0], p[1], p[2] if len(p) > 2 else 0.0, 1.0]))[:2] for p in pts])
    return out


def meet(a, b):
    p, r, q, s = a[0], a[1] - a[0], b[0], b[1] - b[0]
    cross = lambda u, v: u[0] * v[1] - u[1] * v[0]
    return p + cross(q - p, s) / cross(r, s) * r


def outline(v, faces, np):
    """What a part covers in plan, as a ring of points: the faces that look down lie side by side
    under all of it, so the edges only one of them has are its outline."""
    count = {}
    for tri in faces:
        a, b, c = (v[i] for i in tri)
        if (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]) < -1.0:        # it looks down
            for p, q in ((a, b), (b, c), (c, a)):
                kp, kq = tuple(np.round(p[:2], 1)), tuple(np.round(q[:2], 1))
                if kp != kq:
                    count[(kp, kq)] = count.get((kp, kq), 0) + 1
    edges = {e for e in count if (e[1], e[0]) not in count}
    if not edges:
        return None
    nxt = {}
    for a, b in edges:
        if a in nxt:
            return None                                 # more than one outline: not a plain part
        nxt[a] = b
    start = min(nxt)
    ring, at = [start], nxt[start]
    while at != start:
        if at not in nxt or len(ring) > len(nxt):
            return None
        ring.append(at)
        at = nxt[at]
    if len(ring) != len(nxt):
        return None
    return [[float(p[0]), float(p[1])] for p in ring]


def corners(ring):
    """A ring without the points on its straight runs."""
    out = []
    for i, p in enumerate(ring):
        a, b = ring[i - 1], ring[(i + 1) % len(ring)]
        if abs((p[0] - a[0]) * (b[1] - p[1]) - (p[1] - a[1]) * (b[0] - p[0])) > 1.0:
            out.append(p)
    return out


def main():
    try:
        import numpy as np
        import ifcopenshell
        import ifcopenshell.geom
    except ImportError as e:
        raise SystemExit('this needs ifcopenshell and numpy (pip install ifcopenshell numpy): %s' % e)
    src = sys.argv[1]
    out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(os.path.dirname(os.path.abspath(__file__)), 'model.json')
    f = ifcopenshell.open(src)
    lines = grid_lines(f, np)
    for name in ('BA', 'BB', 'B1', 'B2'):
        if name not in lines:
            raise SystemExit('the model has no grid ' + name)
    o = meet(lines['B1'], lines['BA'])
    ex = meet(lines['B1'], lines['BB']) - o
    span = float(np.linalg.norm(ex))
    ex = ex / span
    ey = np.array([-ex[1], ex[0]])
    width = float((meet(lines['B2'], lines['BA']) - o) @ ey)
    if abs(float((meet(lines['B2'], lines['BB']) - o) @ ey) - width) > 0.5 or abs(float((meet(lines['B2'], lines['BA']) - o) @ ex)) > 0.5:
        raise SystemExit('grids BA, BB, B1 and B2 are not a rectangle')
    r1 = lambda x: round(float(x), 1) + 0.0

    settings = ifcopenshell.geom.settings()
    settings.set('use-world-coords', True)
    it = ifcopenshell.geom.iterator(settings, f, 1)
    parts = []
    if not it.initialize():
        raise SystemExit('the file has no geometry')
    while True:
        shape = it.get()
        el = f.by_guid(shape.guid)
        kind = el.ObjectType or ''
        what = next((w for key, w in WHAT if key in kind), None)
        if what:
            w = np.array(shape.geometry.verts).reshape(-1, 3) * 1000.0
            d = w[:, :2] - o
            v = np.column_stack([d @ ex, d @ ey, w[:, 2]])
            lo, hi = v.min(0), v.max(0)
            if hi[0] > -NEAR_MM and lo[0] < span + NEAR_MM and hi[1] > -NEAR_MM and lo[1] < width + NEAR_MM:
                part = {'what': what, 'type': kind, 'id': int(el.Tag), 'x': [r1(lo[0]), r1(hi[0])], 'y': [r1(lo[1]), r1(hi[1])],
                        'z': [r1(lo[2]), r1(hi[2])]}
                ring = outline(v, np.array(shape.geometry.faces).reshape(-1, 3), np)
                if ring is None:
                    if what in ROUND or what == 'gabion wall':
                        raise SystemExit('%s %s: what it covers in plan is not one outline' % (what, el.Tag))
                elif what in ROUND:
                    cx, cy = sum(p[0] for p in ring) / len(ring), sum(p[1] for p in ring) / len(ring)
                    radii = [math.hypot(p[0] - cx, p[1] - cy) for p in ring]
                    if len(ring) < 12 or max(radii) - min(radii) > 1.0:
                        raise SystemExit('%s %s is not round' % (what, el.Tag))
                    part['centre'] = [r1(cx), r1(cy)]
                    part['diameter'] = round(2 * max(radii))
                else:
                    ring = corners(ring)
                    if len(ring) != 4 or any(min(abs(p[0] - lo[0]), abs(p[0] - hi[0])) > 0.5 or min(abs(p[1] - lo[1]), abs(p[1] - hi[1])) > 0.5
                                             for p in ring):
                        part['ring'] = [[r1(p[0]), r1(p[1])] for p in ring]
                parts.append(part)
        if not it.next():
            break
    parts.sort(key=lambda p: (p['x'][0] > span / 2, ORDER.index(p['what']), p['y'][0], p['id']))
    doc = {
        'from': header(src),
        'frame': 'millimetres; x from grid BA along grid B1 towards BB, y from B1 towards B2, z as in the model',
        'grids': {'BA': 0.0, 'BB': r1(span), 'B1': 0.0, 'B2': r1(width)},
        'bearing_deg': round(math.degrees(math.atan2(ex[1], ex[0])), 4),
        'parts': parts}
    body = json.dumps(doc, ensure_ascii=False, indent=1)
    body = re.sub(r'\[\s+(-?[\d.]+),\s+(-?[\d.]+)\s+\]', r'[\1, \2]', body)        # a pair of numbers on one line
    body = re.sub(r'\[\s+((?:\[-?[\d.]+, -?[\d.]+\],?\s*)+)\]', lambda m: '[' + ' '.join(m.group(1).split()) + ']', body)
    with open(out, 'w', encoding='utf-8', newline='\n') as fo:
        fo.write(body + '\n')
    print('%s: %d parts; BA to BB %.1f, B1 to B2 %.1f' % (out, len(parts), span, width))


if __name__ == '__main__':
    main()
