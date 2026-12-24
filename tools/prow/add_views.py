"""Build DCAutomate's content/prow from the PRoW markups hand-over folder.

    python3 tools/prow/add_views.py <PRoW-markups-for-Revit folder> content/prow [--page <folder>]

What it does, and nothing else:
  * copies the dashboard's data (data/) and data/revit (index, styles, sheets);
  * adds the views of every sheet from tools/prow/views.json: one viewport per view, with its
    title, scale and the rectangle it takes on the sheet. S-0015 keeps the eleven panels it
    already has. Each element gets the view it lies in (by the centre of its outline; where
    two views overlap, the smaller one), so the Revit side and the window agree;
  * gives the views what views.json knows about them beyond that: what each is (plan, section,
    elevation), the grids AK drew on it, the sections AK marked on it and the view each one is,
    and the parts of a view that shows two places side by side. The elements that are those
    grid bubbles and section marks are marked as such;
  * details.py: draws the details that were pasted onto the PDFs as pictures again, as elements
    like the others, and says which notes and lists the copied notes make up;
  * hatches.py: gives every hatch its true lines and writes them as a Revit pattern file
    (revit/PRoW hatches.pat, also offered on the dashboard's Handover page);
  * items.py: brings the dashboard's copy of the sheets into line with all that;
  * to_model.py: puts the plans that were sketched by eye on the lines of the model (model.json,
    which read_model.py reads from the model's IFC file) and of the engineer's own figures
    (plans.json): corners, dimension ends and the figures that go with them, grid names, and the
    whole of S-0030's plan, on the Revit data and the dashboard's copy alike;
  * writes what the PRoW Bridge window draws from: the dashboard's data as plain JSON, its
    pictures as PNG (Windows draws those without a codec of its own to install; the pictures of
    the sheets as Revit has them today are left out), and its Handover page as data
    (handover.py).

The browser page itself is no longer part of DCAutomate. `--page <folder>` still writes it, as
v1.9 shipped it (index.html patched to open from disk, the data wrapped in scripts, the pictures
as they came): tests/DCAutomate.Tests/ProwDxfTests.cs checks the window's DXF files against the
ones that page saves, and tools/prow/dxf_golden.js makes those from it.

The hand-over folder is read only; run it again after changing any file here.
"""
import json, math, os, re, shutil, sys

PT = 25.4 / 72
SRC, OUT = sys.argv[1], sys.argv[2]
PAGE = sys.argv[sys.argv.index('--page') + 1] if '--page' in sys.argv else None
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)            # `python3 -I` leaves the script's own folder out
sys.dont_write_bytecode = True
import details, handover, hatches, items, to_model  # noqa: E402

H = 594.078                         # the sheets' height, mm
MONTHS = ('January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December')
VIEWS = json.load(open(os.path.join(HERE, 'views.json'), encoding='utf-8'))
TITLE_BLOCK_X = 697.0      # the title block column starts here on every sheet
NEAR_MM = 12.0             # an element just outside a view still belongs to it


def outline(e):
    pts = []
    for t in e.get('texts', []):
        pts += [t['baseline_mm'], t['cap_top_left_mm']]
    for l in e.get('lines', []):
        pts += l['points']
    for key in ('regions', 'fills', 'masks'):
        for r in e.get(key, []):
            for lp in r['loops']:
                pts += lp
    for el in e.get('ellipses', []):
        c = el['centre']
        pts += [[c[0] - el['rx_mm'], c[1] - el['ry_mm']], [c[0] + el['rx_mm'], c[1] + el['ry_mm']]]
    if e.get('image_rect_mm'):
        r = e['image_rect_mm']
        pts += [[r[0], r[1]], [r[2], r[3]]]
    if not pts:
        return None
    xs = [p[0] for p in pts]
    ys = [p[1] for p in pts]
    return min(xs), min(ys), max(xs), max(ys)


def view_of(e, views):
    bb = outline(e)
    if not bb:
        return None
    cx, cy = (bb[0] + bb[2]) / 2, (bb[1] + bb[3]) / 2
    area = lambda r: (r[2] - r[0]) * (r[3] - r[1])
    inside = [v for v in views if v['rect_mm'][0] <= cx <= v['rect_mm'][2] and v['rect_mm'][1] <= cy <= v['rect_mm'][3]]
    if inside:
        return min(inside, key=lambda v: area(v['rect_mm']))['id']
    if cx >= TITLE_BLOCK_X:
        return None
    dist = lambda r: max(r[0] - cx, 0, cx - r[2]) + max(r[1] - cy, 0, cy - r[3])
    near = min(views, key=lambda v: dist(v['rect_mm']))
    return near['id'] if dist(near['rect_mm']) <= NEAR_MM else None


def dump_records(recs):
    return '[\n' + ',\n'.join(json.dumps(r, ensure_ascii=False, separators=(',', ':')) for r in recs) + '\n]'


def add_views(sid, d):
    """The views of views.json on one sheet of the Revit data, and every element's own view."""
    if d['views']:
        raise SystemExit(sid + ' has views already')
    views = []
    for v in VIEWS[sid]:
        r = v['rect']
        view = {'id': sid + '-' + v['key'], 'title': v['title'], 'rect_mm': r, 'scale': v['scale'],
                'origin_mm': v.get('origin', [r[0], r[1]]), 'axes': {'x': [1, 0], 'y': [0, 1]},
                'frame': v.get('frame', "the view's bottom-left corner"), 'note': v.get('note', ''),
                'title_elements': ['%s/%d' % (sid, n) for n in v.get('title_els', [])]}
        if 'title_scale' in v:
            view['title_scale'] = v['title_scale']
        if 'build_scale' in v:
            view['build_scale'] = v['build_scale']
        if 'measure' in v:
            view['measure'] = v['measure']
        if 'kind' in v:
            view['kind'] = v['kind']
        views.append(view)
    d['views'] = views
    titles = {t for v in views for t in v['title_elements']}
    for e in d['elements']:
        e.pop('view', None)
        vid = view_of(e, views)
        if vid:
            e['view'] = vid
        if e['id'] in titles:
            e['view_title'] = True
    for v, view in zip(VIEWS[sid], views):
        marks(sid, d, v, view)


KINDS = ('plan', 'section', 'elevation', 'schedule', 'notes')
SAYS = 'The bubble on the PDF says %s; in the model this is grid %s, and that is its name here.'
SAY_BOTH = 'The PDF has the bubbles of %s and %s the other way round than the model; they are named here as the model has them.'
ON_LINE_MM = 0.6            # a grid lies along the line AK drew for it to within this
AT_MARK_MM = 2.0            # an end of a section line lies this near a point of its mark


def marks(sid, d, v, view):
    """What views.json says of one view beyond its place: grids, section marks, parts."""
    here = lambda what: SystemExit('views.json %s: %s' % (view['id'], what))
    if v.get('kind') is not None and v['kind'] not in KINDS:
        raise here('kind "%s"' % v['kind'])
    r = view['rect_mm']
    inside = lambda p, rect, by=0.0: rect[0] - by <= p[0] <= rect[2] + by and rect[1] - by <= p[1] <= rect[3] + by

    def elements(nums, mark, what):
        els = []
        for n in nums:
            if not 0 <= n < len(d['elements']) or d['elements'][n]['id'] != '%s/%d' % (sid, n):
                raise here('%s names element %s, which the sheet does not have' % (what, n))
            e = d['elements'][n]
            if e.get('view') != view['id']:
                raise here('%s names %s, which is in %s' % (what, e['id'], e.get('view')))
            if e.get('mark') not in (None, mark):
                raise here('%s names %s, which is a %s mark already' % (what, e['id'], e['mark']))
            e['mark'] = mark
            els.append(e)
        return els

    def grids(listed, rect):
        out = []
        for g in listed:
            a, b = g['line']
            if a == b or not inside(a, rect, 1.0) or not inside(b, rect, 1.0):
                raise here('grid %s does not lie in its view' % g['name'])
            els = elements(g['els'], 'grid', 'grid ' + g['name'])
            near = min((line_distance(a, b, l['points']) for e in els for l in e.get('lines', []) if len(l['points']) == 2),
                       default=None)
            if near is None or near > ON_LINE_MM:
                raise here('grid %s is not along a line of its elements (%s mm off)' % (g['name'], near))
            one = {'name': g['name'], 'line_mm': g['line']}
            if g.get('says'):
                # the model's name, with a word on what the PDF says: one for two that changed places
                pair = next((x for x in listed if x.get('says') == g['name'] and x['name'] == g['says']), None)
                if pair is None:
                    one['note'] = SAYS % (g['says'], g['name'])
                elif listed.index(pair) > listed.index(g):
                    one['note'] = SAY_BOTH % tuple(sorted((g['name'], g['says'])))
                if g.get('note'):
                    raise here('grid %s has a note and says %s' % (g['name'], g['says']))
            if g.get('note'):
                one['note'] = g['note']
            out.append(one)
        if len({g['name'] for g in out}) != len(out):
            raise here('a grid is listed twice')
        return out

    if v.get('grids'):
        view['grids'] = grids(v['grids'], r)
    if v.get('cuts'):
        view['cuts'] = []
        for c in v['cuts']:
            a, b = c['line']
            els = elements(c['els'], 'cut', 'section ' + c['letter'])
            pts = [p for e in els for l in e.get('lines', []) for p in l['points']]
            for end in (a, b):
                if not pts or min(math.hypot(end[0] - p[0], end[1] - p[1]) for p in pts) > AT_MARK_MM:
                    raise here('section %s: the end %s is not at its mark' % (c['letter'], end))
            along = [b[0] - a[0], b[1] - a[1]]
            look = c['look']
            if abs(math.hypot(*look) - 1) > 1e-9 or abs(along[0] * look[0] + along[1] * look[1]) > 1e-6 * math.hypot(*along):
                raise here('section %s: it looks along %s, which is not square to its line' % (c['letter'], look))
            to = None
            if c.get('to'):
                to = '%s-%s' % (sid, c['to'])
                if not any(x['id'] == to and x.get('kind') == 'section' for x in d['views']):
                    raise here('section %s is drawn in %s, which is not a section of the sheet' % (c['letter'], to))
            one = {'letter': c['letter'], 'line_mm': c['line'], 'look': look, 'to': to}
            if c.get('note'):
                one['note'] = c['note']
            view['cuts'].append(one)
        if len({c['letter'] for c in view['cuts']}) != len(view['cuts']):
            raise here('a section is marked twice')
    if v.get('parts'):
        view['parts'] = []
        for p in v['parts']:
            pr = p['rect']
            if not (r[0] <= pr[0] < pr[2] <= r[2] and r[1] <= pr[1] < pr[3] <= r[3]):
                raise here('part %s does not lie in its view' % p['key'])
            if any(pr[0] < q['rect_mm'][2] and q['rect_mm'][0] < pr[2] for q in view['parts']):
                raise here('part %s overlaps another' % p['key'])
            part = {'id': '%s-%s' % (sid, p['key']), 'title': p['title'], 'rect_mm': pr, 'grids': grids(p.get('grids', []), pr)}
            view['parts'].append(part)


def add_parts(d):
    """Every element of a view shown in parts gets the part it lies in (by the centre of its outline)."""
    for view in d['views']:
        for part in view.get('parts', []):
            r = part['rect_mm']
            for e in d['elements']:
                bb = outline(e) if e.get('view') == view['id'] else None
                if bb and r[0] <= (bb[0] + bb[2]) / 2 <= r[2] and r[1] <= (bb[1] + bb[3]) / 2 <= r[3]:
                    e['part'] = part['id']


def line_distance(a, b, pts):
    """How far the ends of a-b lie from the line through two points, at most."""
    (x0, y0), (x1, y1) = pts
    n = math.hypot(x1 - x0, y1 - y0)
    if n < 1e-9:
        return None
    return max(abs((p[0] - x0) * (y1 - y0) - (p[1] - y0) * (x1 - x0)) / n for p in (a, b))


def board_views(sid, d, recs):
    """The same views as records of the dashboard's sheet, before its first item."""
    vrecs = []
    for v in d['views']:
        r, o = v['rect_mm'], v['origin_mm']
        vrec = {'type': 'view', 'id': v['id'], 'sheet': sid, 'title': v['title'],
                'rect': [round(r[0] / PT, 2), round((H - r[3]) / PT, 2), round(r[2] / PT, 2), round((H - r[1]) / PT, 2)],
                'scale': v['scale'], 'base': [round(o[0] / PT, 2), round((H - o[1]) / PT, 2)],
                'axes': {'x': [1, 0], 'y': [0, -1]}, 'frame': v['frame'], 'note': v['note']}
        if 'title_scale' in v:
            vrec['title_scale'] = v['title_scale']
        if 'kind' in v:
            vrec['kind'] = v['kind']
        vrecs.append(vrec)
    first_item = next((i for i, r in enumerate(recs) if r['type'] == 'item'), len(recs))
    recs[first_item:first_item] = vrecs


def board_details(sid, d, recs, styles, hatch, new, moved):
    """What details.build did to one sheet, on the dashboard's copy of it."""
    by_name = {e['markup']: e for e in d['elements']}
    mine = [r for r in recs if r['type'] == 'item']
    for r in mine:
        e = by_name.get(r['nm'])
        if not e:
            continue
        if e.get('view'):
            r['v'] = e['view']
        if e.get('view_title'):
            r['vt'] = 1
        if e.get('mark'):
            r['mk'] = e['mark']
        if e['id'] in details.RETIRED:
            r['sup'] = details.RETIRED[e['id']]
        if e['id'] in moved:
            items.move(r, e, moved[e['id']])
        if e['id'] in details.COPIED:
            items.notes(r)
    if not new:
        return
    regions = {r['id']: r for r in styles['region_types']}
    kinds = {}
    for e, _ in new:
        for r in e.get('regions', []):
            if regions[r['type']]['fill_pattern']:
                kinds.setdefault(r['type'], []).extend(r['loops'])
    drawn = {t: items.pattern('%s-r%d' % (sid, n), regions[t], hatch[regions[t]['fill_pattern']], loops)
             for n, (t, loops) in enumerate(kinds.items(), 1)}
    first = next(i for i, r in enumerate(recs) if r['type'] != 'sheet' and r['type'] != 'pattern')
    recs[first:first] = list(drawn.values())
    tables = [{x['id']: x for x in styles[k]} for k in ('lines', 'texts')] + [regions]
    for e, detail in new:
        about = getattr(detail, 'about', None) or 'Drawn again from the picture (#%s)' % detail.source.split('/')[1]
        r = items.item(e, len(mine), about, tables, drawn)
        if e['id'] != '%s/%d' % (sid, r['i']):
            raise SystemExit('%s is item %d on the dashboard' % (e['id'], r['i']))
        r['v'] = e['view']
        if e.get('view_title'):
            r['vt'] = 1
        if e.get('excluded'):
            r['sup'] = e['excluded']
        mine.append(r)
        recs.append(r)
    stats = recs[0]['stats']
    # the pasted pictures something stands in the place of now: a detail drawn again, or a schedule
    sources = {detail.source for _, detail in new}
    pasted = [e for e in d['elements'] if e['id'] in sources and e['category'] in ('image', 'snapshot')]
    stats['images'] -= sum(1 for e in pasted if e['category'] == 'image')
    stats['redrawn'] = len(pasted)


def with_layers(template, names):
    """The dashboard's empty DXF with more layers in it, made like its last one."""
    text, seed = template['dxf'], int(template['seed'], 16)
    n = int(re.search(r'\n  2\nLAYER\n  5\n1\n330\n0\n100\nAcDbSymbolTable\n 70\n(\d+)\n', text).group(1))
    start = text.rindex('  0\nLAYER\n  5\n', 0, text.index('MK-REGION-PATTERN'))
    end = text.index('  0\nENDTAB', start)
    last, more = text[start:end], ''
    old = next(x for x in template['layers'] if x['name'] == 'MK-REGION-PATTERN')
    for x in names:
        one = re.sub(r'(LAYER\n  5\n)[0-9A-F]+', lambda m: m.group(1) + '%X' % seed, last, count=1)
        one = one.replace(old['name'], x['name']).replace(old['desc'], x['desc'])
        if one.count(x['name']) != 1 or one.count(x['desc']) != 1:
            raise SystemExit('dxf-template.json: the layer table is not as expected')
        more += one
        seed += 1
    text = text[:end] + more + text[end:]
    text = text.replace('AcDbSymbolTable\n 70\n%d\n  0\nLAYER\n' % n, 'AcDbSymbolTable\n 70\n%d\n  0\nLAYER\n' % (n + len(names)))
    text = re.sub(r'(\$HANDSEED\n\s*5\n)[0-9A-F]+', lambda m: m.group(1) + '%X' % seed, text)
    template.update(dxf=text, seed='%X' % seed, layers=template['layers'] + names)


def main():
    rv_src, rv_out = os.path.join(SRC, 'data', 'revit'), os.path.join(OUT, 'revit')
    db_src, db_out = os.path.join(SRC, 'dashboard'), os.path.join(OUT, 'dashboard')
    load = lambda *path: json.load(open(os.path.join(*path), encoding='utf-8'))
    index, styles = load(rv_src, 'index.json'), load(rv_src, 'styles.json')
    sheets, boards = {}, {}
    for s in index['sheets']:
        sid = s['id']
        sheets[sid] = load(rv_src, 'sheets', sid + '.json')
        boards[sid] = load(db_src, 'data', sid + '.json')
        if sid in VIEWS:
            add_views(sid, sheets[sid])
        s['views'] = len(sheets[sid]['views'])
    every = hatches.build(styles, [r for recs in boards.values() for r in recs if r['type'] == 'pattern'])
    new, moved = details.build(styles, sheets, index)
    for d in sheets.values():
        add_parts(d)
    off = to_model.check()
    for sid, recs in boards.items():
        board_details(sid, sheets[sid], recs, styles, {h['id']: h for h in every}, new.get(sid), moved)
        if sid in VIEWS:
            for line in to_model.build(sid, sheets[sid], recs, VIEWS[sid]):
                print(line)
            board_views(sid, sheets[sid], recs)
    for (at, what), mm in sorted(off.items()):
        print('%s abutment: the model has %s %s mm from where the plans have it' % (at, what, mm))
    if '--moved' in sys.argv:
        for i, how, far, says in to_model.LOG:
            print('%-12s %-12s %6.1f  %s' % (i, how, far, says))
    template = load(db_src, 'data', 'dxf-template.json')
    with_layers(template, [x for x in styles['layers'] if x['name'] in {n for n, _ in details.LAYERS}])
    listed = load(db_src, 'data', 'sheets.json')
    for s in listed:
        s['stats'] = boards[s['id']][0]['stats']

    for d in (rv_out, db_out):
        if os.path.isdir(d):
            shutil.rmtree(d)
    os.makedirs(os.path.join(rv_out, 'sheets'))
    for sid, d in sheets.items():
        with open(os.path.join(rv_out, 'sheets', sid + '.json'), 'w', encoding='utf-8') as f:
            json.dump(d, f, ensure_ascii=False, separators=(',', ':'))
    with open(os.path.join(rv_out, 'index.json'), 'w', encoding='utf-8') as f:
        json.dump(index, f, ensure_ascii=False, indent=1)
    with open(os.path.join(rv_out, 'styles.json'), 'w', encoding='utf-8') as f:
        json.dump(styles, f, ensure_ascii=False, indent=1)
    with open(os.path.join(rv_out, hatches.FILE_NAME), 'w', encoding='ascii', newline='') as f:
        f.write(hatches.pat_text(every))
    schema = open(os.path.join(rv_src, 'SCHEMA.md'), encoding='utf-8').read()
    with open(os.path.join(rv_out, 'SCHEMA.md'), 'w', encoding='utf-8', newline='\n') as f:
        f.write(patch(schema, SCHEMA_PATCHES, 'SCHEMA.md'))
    html = open(os.path.join(db_src, 'index.html'), encoding='utf-8').read()
    # the drawing register (Handover and checks): every drawing of the set, with the number and
    # title Create Sheets gives a sheet that is not in the model
    titles = {s['id']: s['title'] for s in index['sheets']}
    register = []
    for no, sid, title in re.findall(r"\['(\d+)', '(S-\d{4})', '([^']*)'\]", html):
        register.append({'no': int(no), 'id': sid, 'number': 'HTR-GHD-PR-BD-DR-' + sid,
                         'title': titles.get(sid, title), 'data': sid in titles})
    if len(register) < len(titles):
        raise SystemExit('index.html: the drawing register (REG) was not found')
    with open(os.path.join(rv_out, 'register.json'), 'w', encoding='utf-8') as f:
        json.dump(register, f, ensure_ascii=False, indent=1)

    files = {'data/%s.json' % sid: recs for sid, recs in boards.items()}
    files['data/sheets.json'] = listed
    files['data/dxf-template.json'] = template
    files['data/hatches.json'] = {
        'file': hatches.FILE_NAME, 'pat': hatches.pat_text(every),
        'hatches': [{'id': h['id'], 'name': h['name'], 'what': h['what'], 'where': h['where'],
                     'lines': [[round(v, 5) for v in l[:5]] + [[round(v, 5) for v in l[5]]] for l in h['lines']]} for h in every]}
    page = patch(html, PATCHES, 'index.html')
    if PAGE:
        write_page(PAGE, db_src, page, files)
    bridge = next(s for s in listed if s['id'] == 'S-0015')['bridge']['checks']
    files['data/handover.json'] = handover.build(page, bridge, handover_edits)
    write_window(db_out, db_src, files)


def write_page(out, db_src, page, files):
    """The browser page as v1.9 shipped it, for checking the window's exports against."""
    if os.path.isdir(out):
        shutil.rmtree(out)
    os.makedirs(os.path.join(out, 'data'))
    shutil.copytree(os.path.join(db_src, 'img'), os.path.join(out, 'img'))
    for url, obj in files.items():
        body = dump_records(obj) if isinstance(obj, list) else json.dumps(obj, ensure_ascii=False, separators=(',', ':'))
        with open(os.path.join(out, url[:-5] + '.js'), 'w', encoding='utf-8', newline='\n') as f:
            f.write('(window.PROW_DATA = window.PROW_DATA || {})[%s] =\n%s;\n' % (json.dumps(url), body))
    with open(os.path.join(out, 'index.html'), 'w', encoding='utf-8', newline='\n') as f:
        f.write(page)


PICTURE_COLOURS = 32        # the drawings are line work: this many colours keep them crisp and small


def write_window(db_out, db_src, files):
    """What the PRoW Bridge window reads: plain JSON, and the pictures as PNG."""
    from PIL import Image
    os.makedirs(os.path.join(db_out, 'data'))
    os.makedirs(os.path.join(db_out, 'img'))
    wanted = set()

    def picture(path):
        if not path:
            return path
        if not path.startswith('img/') or not path.endswith('.webp'):
            raise SystemExit('a picture is not img/….webp: ' + path)
        wanted.add(path)
        return path[:-5] + '.png'

    def sheet_record(rec):
        rec = dict(rec)
        for key in ('clean', 'marked', 'thumb'):
            if key in rec:
                rec[key] = picture(rec[key])
        if isinstance(rec.get('existing'), dict):
            # the pictures of the sheets as Revit has them stay behind: Revit is open beside the window
            rec['existing'] = {k: v for k, v in rec['existing'].items() if k not in ('img', 'thumb')}
        return rec

    for url, obj in files.items():
        if isinstance(obj, list):
            obj = [sheet_record(r) if r.get('type') == 'sheet' or url == 'data/sheets.json' else r for r in obj]
            body = dump_records(obj)
        else:
            body = json.dumps(obj, ensure_ascii=False, separators=(',', ':'))
        with open(os.path.join(db_out, url), 'w', encoding='utf-8', newline='\n') as f:
            f.write(body + '\n')
    for path in sorted(wanted):
        im = Image.open(os.path.join(db_src, path)).convert('RGB')
        im = im.quantize(PICTURE_COLOURS, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE)
        im.save(os.path.join(db_out, path[:-5] + '.png'), 'PNG', optimize=True)


def handover_edits(blocks):
    """What is no longer so on the hand-over page, and what the section marks added to its checks."""
    notes = next(b for i, b in enumerate(blocks) if b['t'] == 'boxes' and blocks[i - 1].get('text') == 'Notes for the handover')
    rows = notes['boxes'][0]['rows']
    gone = [r for r in rows if r['name'] in ('Drawing tool', 'Revit build')]
    if len(gone) != 2:
        raise SystemExit('index.html: the hand-over notes are not as expected')
    for r in gone:
        rows.remove(r)
    rows.append({'name': 'Revit build', 'runs': [{'s': 'PRoW Bridge draws the markups in Revit from this data: millimetres, '
                                                        'per sheet and per view, each view true to size. Most are built at the '
                                                        'scale they are sketched at; S-0033\'s joint plans (1:20) and S-0030\'s '
                                                        'plan and section (1:100) at the scale they are meant at.'}]})
    checks = next(b for b in blocks if b['t'] == 'checks')['items']
    one = lambda title, words: checks.append({'title': title, 'runs': [{'s': words}]})
    scales = [c for c in checks if c['title'] == 'Sketches are calibrated 1:20, not the title scale']
    if len(scales) != 1:
        raise SystemExit('index.html: the check on the sketches\' scale is not as expected')
    scales[0]['runs'].append({'s': ' S-0033\'s two joint plans are the exception: they are S-0031\'s and S-0032\'s plans at 86.6 %, '
                                   'which is 1:23.094, so their Bluebeam figures read 86.6 % of the lengths. A DXF of one of them '
                                   'is made at that scale and comes out true.'})
    made = to_model.MODEL['from']
    day = '%d %s %s' % (int(made['written'][8:10]), MONTHS[int(made['written'][5:7]) - 1], made['written'][:4])
    one('Plans put on the model\'s lines',
        'AK sketched the plans by eye and over prints, and some of their dimensions were indicative. They are corrected to '
        'the Revit model as it was exported on %s (its IFC file, save %d): %d markups, of which the ones that went 5 mm or '
        'more or read differently now say so. S-0033\'s joint plans are built true at 1:20 and their dimensions read what '
        'the model has (950, 5,400, 1,000, 300, 700, 650, 350), with the joint plates where AK\'s 1550, 1550 and 3300 put '
        'them. S-0030\'s plan was sketched to no one scale: it is drawn again at 1:100, and its section, sketched at about '
        '1:54, is built true at 1:100. S-0040\'s 435 from grid to pile is the model\'s 450, S-0032\'s 945 is 950, and the two '
        'dimensions without a figure on S-0011\'s plinth detail measure 250 and 350. Elsewhere corners and dimension ends that '
        'were a few millimetres off are on their lines. If the model has changed since that export, the plans want '
        'correcting again from a new one.' % (day, made['saves'], len({i for i, _, _, _ in to_model.LOG})))
    one('Left as AK drew it, where the model has something else',
        'Not changed to the model, because it looks meant: the deck 3,300 wide (3,280 in the model); the end beams, which the '
        'joint details on S-0033 draw as RHS 200x100x16 where the model has UB254x146x43; the 10 mm between the '
        'joint\'s hatched strip and the first deck panel on S-0033; the abutment sections on S-0031 and S-0032, which give 1,556 '
        'from the underside of the pile cap to the top of the wall where the model has 1,545 at the west abutment and 1,211 '
        'at the east (S-0032\'s sections are copies of S-0031\'s); the bearing plinths, bearing plates and joint plates, which '
        'the model does not have; and the wall south of the east abutment on S-0030\'s plan, where the model has no gabion '
        'wall. The model\'s east abutment stands 3.5 mm nearer the span than the 350 and 650 from grid BB that the plans '
        'keep. S-0020\'s markups lie on a print of the bridge at 22.5 m and stay where AK put them.')
    one('B1 and B2 change places on the plans',
        'On the plans of S-0011, S-0031, S-0032, S-0033 and S-0040 the bubble on the north truss line says B1 and the one on '
        'the south line says B2. In the model the north line is B2, and sections A-A on S-0031 and S-0032 are drawn that way '
        'too. PRoW Bridge follows the model: the bubbles on those plans carry the model\'s names, so a plan lines up on the '
        'model\'s grids the right way round (by the names on the PDF it lands turned half round) and sections A-A are cut '
        'where their marks are, looking the way their arrows point. One for AK: the bearing location plan on S-0011 has the '
        'fixed bearing (TYPE 1.6) and the one held in one axis (TYPE 1.2) on that north line. If they were set out by the '
        'name B1 and not by the side of the bridge, they belong on the other truss line.')
    one('Section C-C is marked beyond the abutment',
        'On S-0031 and S-0032 the C-C mark sits about 200 mm beyond the end of the abutment, so a section cut there shows '
        'that end from outside and cuts nothing. It is built where it is marked; drag its line in Revit if it should cut the abutment.')
    one('BA on the far abutment',
        'On the PDF the plan of the east abutment on S-0033 and the north abutment on S-0040 carry a BA bubble. That abutment '
        'is on grid BB (S-0011, S-0032): the bubble says BB here, and BB is the grid PRoW Bridge lines those plans up on.')


PATCHES = [
    # load data/x.json from data/x.js with a script tag: works from disk and from a server
    ("""async function getJSON(url, label) {
  if (!cache[url]) cache[url] = fetchBytes(url, label).then(b => JSON.parse(new TextDecoder().decode(b)));
  return cache[url];
}
async function getImage(url, label) {
  if (!cache[url]) cache[url] = fetchBytes(url, label).then(b => URL.createObjectURL(new Blob([b], {type: 'image/webp'})));
  return cache[url];
}""",
     """const PROW = window.PROW_DATA || (window.PROW_DATA = {});
function loadScript(src) {
  return new Promise((ok, no) => { const s = document.createElement('script'); s.src = src; s.onload = ok; s.onerror = () => no(new Error(src)); document.head.appendChild(s); });
}
async function getJSON(url, label) {        // data/x.json is shipped as data/x.js, so the page also works opened from disk
  if (!cache[url]) cache[url] = (async () => {
    if (!(url in PROW)) { setLoad(label); await loadScript(url.replace(/\\.json$/, '.js')); }
    if (!(url in PROW)) throw new Error(url);
    return PROW[url];
  })();
  return cache[url];
}
async function getImage(url, label) { return url; }"""),
    # viewports: one dashed frame per view, under the selection highlight
    ("""      <g id="rm"></g>""", """      <g id="rm"></g>
      <g id="vp"></g>"""),
    (""".xo{opacity:.18}""", """.xo{opacity:.18}
#vp rect{fill:none;stroke:#2563eb;stroke-width:1.2;stroke-dasharray:8 5;vector-effect:non-scaling-stroke}
#vp text{font:600 13px Inter,system-ui,sans-serif;fill:#2563eb;paint-order:stroke;stroke:#fff;stroke-width:3px}
#vp .on rect{stroke-width:2.6;stroke-dasharray:none}
.row .vw{font-style:normal;font-weight:600;color:#2563eb}"""),
    ("""  $('#rm').innerHTML = S.showRemoved ? removed.join('') : '';
  drawUI(); drawHL();""",
     """  $('#rm').innerHTML = S.showRemoved ? removed.join('') : '';
  $('#vp').innerHTML = S.showVp ? (D.views || []).map(v => { const r = v.rect; return `<g class="${S.vsel[id] === v.id ? 'on' : ''}"><rect x="${r[0]}" y="${r[1]}" width="${r[2] - r[0]}" height="${r[3] - r[1]}"/><text x="${r[0] + 6}" y="${r[1] + 18}">${esc(v.title)}${v.scale ? ' · 1:' + v.scale : ''}${v.title_scale ? ' (titled 1:' + v.title_scale + ')' : ''}</text></g>`; }).join('') : '';
  drawUI(); drawHL();"""),
    ("""sheets: [], data: {}, cur: null, bg: 'clean', tool: 'pan', showRemoved: false,""",
     """sheets: [], data: {}, cur: null, bg: 'clean', tool: 'pan', showRemoved: false, showVp: true,"""),
    ("""'th', 'showRemoved', 'ptab'];""", """'th', 'showRemoved', 'showVp', 'ptab'];"""),
    ("""      <label class="tog"><input type="checkbox" id="showRemoved"> Show removed lines""",
     """      <label class="tog"><input type="checkbox" id="showVp"> Show viewports — one per view on the sheet, as the Revit buttons make them</label>
      <label class="tog"><input type="checkbox" id="showRemoved"> Show removed lines"""),
    ("""  $('#showRemoved').checked = S.showRemoved;""", """  $('#showRemoved').checked = S.showRemoved; $('#showVp').checked = S.showVp;"""),
    ("""  $('#rows').innerHTML = rows.map(it => {
    const inc = included(S.cur, it);""",
     """  const vt = Object.fromEntries((D.views || []).map(v => [v.id, v.title]));
  $('#rows').innerHTML = rows.map(it => {
    const inc = included(S.cur, it);"""),
    ("""<div class="k"><i>${esc(it.k)}</i> · <span""",
     """<div class="k"><i>${esc(it.k)}</i>${it.v && vt[it.v] ? ` · <i class="vw">${esc(vt[it.v])}${it.vt ? ' (title)' : ''}</i>` : ''} · <span"""),
    ("""$('#showRemoved').onchange""", """$('#showVp').onchange = e => { S.showVp = e.target.checked; persist(); render(); };
$('#showRemoved').onchange"""),
    # details that were pasted as pictures and are drawn again: they stand in for the picture,
    # leaders and all; what they replace shows with the removed lines
    ("""    if (it.cat === 'image') {
      const r = it.rect;""", """    if (it.cat === 'image') {
      if (it.sup && !S.showRemoved) continue;
      const r = it.rect;"""),
    ("""Image · not in DXF</text>`);""", """${it.sup ? 'Pasted picture · drawn again' : 'Image · not in DXF'}</text>`);"""),
    ("""// sketch replaced by the model bridge: shown only with removed lines""",
     """// replaced by the model bridge or by a detail drawn again: shown only with removed lines"""),
    ("""      if (g.r === 'leader' || (it.ex && !inc""", """      if (g.r === 'leader' && it.rd) { groups['MK-TEXT'].push(pathEl(g, cls)); continue; }
      if (g.r === 'leader' || (it.ex && !inc"""),
    ("""    if (!included(S.cur, it) && it.cat === 'arrow' && !S.showRemoved) continue;""",
     """    if (!included(S.cur, it) && (it.cat === 'arrow' || it.sup) && !S.showRemoved) continue;"""),
    ("""(it.sup ? 'replaced by the model bridge' : it.ex""", """(it.sup ? (it.k.endsWith('(replaced)') ? 'replaced by the model bridge' : lower(it.sup)) : it.ex"""),
    ("""function itemDesc(it) {""", """const lower = t => t.charAt(0).toLowerCase() + t.slice(1);
function itemDesc(it) {"""),
    ("""can't go to DXF.` : '');""", """can't go to DXF.` : '') + (st.redrawn ? ` ${st.redrawn} pasted detail${st.redrawn > 1 ? 's are' : ' is'} drawn again as lines, hatches, notes and dimensions, leaders shown.` : '');"""),
    ("""${m.scale ? ` · calibrated 1:${m.scale}` : ''}${m.flattened""",
     """${m.stats?.redrawn ? ` · ${m.stats.redrawn} pasted detail${m.stats.redrawn > 1 ? 's' : ''} drawn again` : ''}${m.scale ? ` · calibrated 1:${m.scale}` : ''}${m.flattened"""),
    ("""Show removed lines — pointing lines and any sketch replaced by the model (grey, never exported)""",
     """Show removed lines — pointing lines, any sketch replaced by the model and what a redrawn detail replaced (grey, never exported)"""),
    # Handover: the hatches as a Revit pattern file
    ("""  <h2>S-0015 construction sequence — bridge redrawn to the model</h2>""",
     """  <h2>Hatch patterns for Revit</h2>
  <p class="lede">Every hatch on the PDFs as a Revit fill pattern at its size on paper, the ones inside the pasted details included. All <b id="patn"></b> are in one file.</p>
  <div class="box">
    <p style="margin-top:0">In Revit: <b>Manage &gt; Additional Settings &gt; Fill Patterns</b>, pick <b>Drafting</b> and click <b>New</b>, then <b>Custom</b> and <b>Browse</b> (<b>Import</b> in some versions) to the file. Revit lists the patterns in it and takes one at a time; leave its scale at 1. A filled region type then picks the pattern by its name.</p>
    <div class="btns"><button class="btn" id="pat-save">Save the pattern file</button></div>
    <div class="msg" id="patmsg" role="status"></div>
  </div>
  <div class="pats" id="pats"></div>
  <p class="note">Each box is 40 × 24 mm on paper.</p>

  <h2>S-0015 construction sequence — bridge redrawn to the model</h2>"""),
    (""".big{font:""", """.pats{display:grid;grid-template-columns:repeat(auto-fill,minmax(160px,1fr));gap:12px;margin:14px 0 6px}
.pat{border:1px solid var(--line);border-radius:10px;overflow:hidden;font-size:13px}
.pat svg{display:block;width:100%;background:#fff;border-bottom:1px solid var(--line)}
.pat div{padding:8px 10px}.pat b{display:block;font-size:14px}.pat i{font-style:normal;color:var(--mute)}
.big{font:"""),
    ("""  <h2>Checks worth doing before drawing up</h2>
  <ol class="checks">""", """  <h2>Checks worth doing before drawing up</h2>
  <ol class="checks">
    <li><b>Durbar plate, 400 or 350?</b>A red 350 is written over the 400 on S-0033's durbar plan. The figures under it add up to 400 (85 + 40 + 75 + 50 + 100 + 50) and S-0033 says 400 three times, so the redrawn plan and section keep 400.</li>
    <li><b>Redrawn details on S-0033 that don't agree</b>The section calls the angle 200x20x10 and Detail 2 calls it L200x200x10; it is drawn 200 × 200 × 10. The stubs lie flat on the joint plan (200 wide) and stand upright in section A-A (200 deep). The capping plate starts 120 from the back of the wall on the plan and about 173 in the section. The 1785 on the plan starts 180 short of the extended panel, which is 1605 long.</li>
    <li><b>Bearing plinth section on S-0011</b>The copied section's 700 wide bearing plates don't fit between 350 and 350, so the bearing is drawn to the plan beside it (300 plates, 200 pad). Its beam is still the 300 × 500 of the copied section, where S-0020 and S-0033 now have the 200 × 100.</li>
    <li><b>Bearing schedule, item 64 for bearing C</b>The schedule's PDF (TBC-1 P01) cuts bearing C's special requirements off at the foot of their cell, after "not less than 6 kN (PD". The table on S-0011 finishes the sentence with "6703 cl. 4.4.2).", the words bearing B's ends with, and the row is a line taller for it. Have it confirmed against the spreadsheet the PDF was made from.</li>
    <li><b>Schedule of pile reactions on S-0040</b>The engineer's schedule (TBC-3 P01; its file is named a draft and its notes call the pile actions preliminary) stands where the pasted table of pile loads was, in the letters of the bearing schedule. It is far wider than that table of three rows, so the pile head detail stands 60 mm further right than its pasted picture. Its key to the axes is a coloured picture on the PDF and is drawn again here in black: compare it with the PDF. The pasted table had a column MZ; the schedule gives FX, FY, FZ, MX and MY, and the resultants FH and M. The pile schedule beside it still has the engineer's blanks for the coordinates and the cut off level.</li>"""),
    ("""function say(t) { $('#expmsg').textContent = t; }""",
     """function say(t) { $(document.body.classList.contains('info') ? '#patmsg' : '#expmsg').textContent = t; }"""),
    ("""// ---------------------------------------------------------------- handover register""",
     """// ---------------------------------------------------------------- hatch patterns
function patStrokes(lines, w, h) {          // what pattern lines draw in a box of w x h mm; the box clips them
  const cs = [[0, 0], [w, 0], [0, h], [w, h]]; let d = '';
  for (const [ang, ox, oy, shift, off, dashes] of lines) {
    const a = ang * Math.PI / 180, ux = Math.cos(a), uy = Math.sin(a);
    const ks = cs.map(p => ((p[1] - oy) * ux - (p[0] - ox) * uy) / off);
    for (let k = Math.floor(Math.min(...ks)); k <= Math.ceil(Math.max(...ks)); k++) {
      const x = ox + k * (shift * ux - off * uy), y = oy + k * (shift * uy + off * ux);
      const ts = cs.map(p => (p[0] - x) * ux + (p[1] - y) * uy), lo = Math.min(...ts), hi = Math.max(...ts);
      const put = (s, e) => { if (e > lo && s < hi) d += `M${(x + s * ux).toFixed(2)} ${(h - y - s * uy).toFixed(2)}L${(x + e * ux).toFixed(2)} ${(h - y - e * uy).toFixed(2)}`; };
      if (!dashes.length) { put(lo, hi); continue; }
      const per = dashes.reduce((p, q) => p + q, 0);
      for (let t = Math.floor(lo / per) * per; t < hi; t += per) { let s = t; dashes.forEach((q, i) => { if (i % 2 === 0) put(s, s + q); s += q; }); }
    }
  }
  return d;
}
async function renderHatches() {
  const url = 'data/hatches.json';
  try { if (!PROW[url]) await loadScript('data/hatches.js'); } catch (e) { say('The pattern list could not be loaded.'); return; }
  const f = PROW[url], W = 40, T = 24;
  $('#patn').textContent = f.hatches.length;
  $('#pats').innerHTML = f.hatches.map(p => `<div class="pat"><svg viewBox="0 0 ${W} ${T}" role="img" aria-label="${esc(p.name)}"><path d="${patStrokes(p.lines, W, T)}" fill="none" stroke="#000" stroke-width=".13"/></svg><div><b>${esc(p.name)}</b>${esc(p.what)}<br><i>${esc(p.where)}</i></div></div>`).join('');
  $('#pat-save').onclick = () => saveFiles([{name: f.file, text: f.pat}], f.file.replace(/\\.pat$/, '.zip'));
}

// ---------------------------------------------------------------- handover register"""),
    ("""renderList(); renderRegister(); renderBridge();""", """renderList(); renderRegister(); renderBridge(); renderHatches();"""),
]

SCHEMA_PATCHES = [
    ("""  `dash_mm` uses positive numbers, starting with a dash.""",
     """  `dash_mm` uses positive numbers, starting with a dash. L80 to L83 came with the redrawn details."""),
    ("""* `texts[]`: `{id: "T17", name, font: "Arial", bold, size_pt, font_size_mm, cap_height_mm, width_factor, colour, uses}`.
  One `TextNoteType` each. `font_size_mm` is the em size on paper; `cap_height_mm` the height of a
  capital letter. Find out which of the two Revit's Text Size means, by measuring a test note.""",
     """* `texts[]`: `{id: "T17", name, font: "Arial", bold, italic?, size_pt, font_size_mm, cap_height_mm, width_factor, colour, uses}`.
  One `TextNoteType` each. `font_size_mm` is the em size on paper; `cap_height_mm` the height of a
  capital letter. Find out which of the two Revit's Text Size means, by measuring a test note.
  T91 to T97 came with the schedule of bearings, T98 to T103 with the schedule of pile reactions.
  Their slanted ones and the ones of their small letters are there to show the PDF's lines; in
  Revit those are a note's formatting (see Note)."""),
    ("""* `fill_patterns[]`: `{id: "MK-CROSS", region, dxf_name, grids: [FillGrid], pat: ".pat text"}`.
  Drafting patterns at paper scale. Each grid is""",
     """* `fill_patterns[]`: `{id: "MK-CROSS", region, dxf_name, dxf_scale, name: "PRoW Fill Crosshatch",
  grids: [FillGrid], pat: ".pat text"}`. Drafting patterns at paper scale, their lines taken from
  the PDF's own tiles (the redrawn details: measured off the pictures). `PRoW hatches.pat` beside
  this file holds all of them under their `name`, ready for Revit's Fill Patterns dialog. Each grid is"""),
    ("""### View (S-0015 only)
""", """### View

S-0015's come with the data; the others' are from `tools/prow/views.json` (`title_elements`: the
elements that are the view's own title). Those also say, where it is so:

* `title_scale`: the scale in the view's title, where the view is sketched at another one.
* `build_scale`: the scale the view is to be made at in Revit, where its `scale` is no drawing
  scale: S-0033's joint plans are S-0031's and S-0032's at 86.6 % (`scale` 23.094, built 1:20) and
  S-0030's section is sketched at 1:54.25 (built 1:100). `scale` stays what turns the page's
  millimetres into the model's, so what is built is true to size and larger or smaller than on the
  page; its notes keep their paper size.
* `kind`: `"plan"`, `"section"` or `"elevation"` for a view of the model, `"schedule"` or `"notes"`
  for a table or a block of notes. A view without one is a detail, a key or a sketch: drawn, not cut
  from the model.
* `grids[]`: `{"name": "B1", "line_mm": [[x, y], [x, y]], "note"?}`: a grid AK drew on the view, by
  the name it has in the model. Where the bubble on the PDF says another (the plans have B1 and B2
  the other way round than the model), `note` says so and the bubble's text is the model's name.
  S-0030's plan, which is drawn again, lists the model's grids where they run through it although
  none is drawn there (`note`).
* `cuts[]`: `{"letter": "A", "line_mm": [[x, y], [x, y]], "look": [dx, dy], "to": "S-0031-V2" | null,
  "note"?}`: a section marked on the view. Its line runs from the head of the mark to its tail,
  `look` is the way its arrows point (a unit vector, y up) and `to` the view on the same sheet
  that shows it (null where it is on another sheet).
* `parts[]`: `{"id": "S-0040-V1W", "title", "rect_mm", "grids": [Grid]}`: where one view shows two
  places side by side, nearer to each other than they are, each place with its own grids.
"""),
    ("""One per Bluebeam markup, or per generated bridge part on S-0015.
""", """One per Bluebeam markup, per generated bridge part on S-0015, or per piece of a detail drawn again
(`author` "redrawn"; `markup` is the picture's name with a number: `FOXLFDEBQQBFDMGO.12`). The
details that sat on the PDFs as pictures are drawn by `tools/prow/details.py`: hatches first, then
linework, dimensions and notes, measured to read right at their view's scale.

The two schedules are the engineer's own (`author` "schedule"; `markup` is the name of the markup
that kept the schedule's place, with a number): `tools/prow/read_schedule.py` reads a schedule's
PDF into a file beside it, and `tools/prow/schedule.py` sets that out on the sheet: one element
with every rule of the table, then one per cell. A cell's `texts` are its words where the PDF has
them, its `comment` the words in one line, and its `notes` the one Revit note it makes.

* The schedule of bearings on S-0011 (`bearing_schedule.json`) stands in the empty box AK kept for
  it, a little smaller than on the PDF so that it fits.
* The schedule of pile reactions on S-0040 (`pile_reactions.json`) stands where the pasted table of
  pile loads was: its two pages side by side, in the letters of the schedule of bearings. Its key
  to the axes, a picture on the PDF, is drawn again after the cells: one element with the three
  arrows (lines, and `fills` for their heads), then one for each of its words. The pile head
  detail stands 60 mm to the right of its pasted picture to make room.
"""),
    (""""texts": [Text], "lines": [Line], "ellipses": [Ellipse], "regions": [Region], "fills": [Fill],
 "masks": [Mask], "leaders": [Leader], "text_frame_mm": [[x, y], …],
""", """"texts": [Text], "lines": [Line], "arcs": [Arc], "ellipses": [Ellipse], "regions": [Region], "fills": [Fill],
 "masks": [Mask], "leaders": [Leader], "text_frame_mm": [[x, y], …], "notes": [Note],
"""),
    ("""* `excluded`: present on arrows (pointing lines, drawn natively in Revit) and pasted images. Don't
  draw these.""", """* `excluded`: the reason an element is left out. "Arrow - pointing line, …" stands on arrows: they
  become leaders in Revit, or stay a line where no note is near. "Pasted image …" is a picture
  nobody has drawn again. Any other reason means something else took its place: a picture or
  snapshot that is drawn again now, a correction that is worked into the drawing, the table of
  pile loads drawn again from its picture until the engineer's schedule came (its ten pieces keep
  their numbers, so that a model they were built in still knows them). Don't draw those."""),
    ("""* `view` (S-0015): the panel the element belongs to; `view_frame: true` marks the panel's own
  border rectangle.
* `moved` (S-0015): what the bridge redraw did to this markup (moved under a post, snapped to
  the 1,250 grid, …).""", """* `view`: the view (S-0015: the panel) the element belongs to; `view_frame: true` marks the panel's
  own border rectangle, `view_title: true` the title of the view.
* `part`: the part of its view it lies in, where the view has parts.
* `mark`: `"grid"` on the bubble, line and name of a grid, `"cut"` on the head, tail, arrows and
  letters of a section mark. In a view of the model these are the model's own grids and
  sections, so they are not drawn again there.
* `moved`: what the bridge redraw on S-0015 did to this markup (moved under a post, snapped to
  the 1,250 grid, …), that a note of S-0033 went along with the detail drawn again, or what
  putting the plans on the model's lines did to it (below)."""),
    (""" "cap_top_left_mm": [28.088, 485.566]}
```
""", """ "cap_top_left_mm": [28.088, 485.566], "centred": true?}
```

`centred` (redrawn details): the text is centred on its place, in a table's cell or as a title, and
has to stay so whatever the size of the text type it gets.
"""),
    ("""**Region** (a filled region):
""", """**Arc** (redrawn details): `{"layer", "style", "centre": [x, y], "radius_mm", "from_deg", "to_deg"}`,
anticlockwise from the first angle to the second.

**Region** (a filled region):
"""),
    ("""## Fidelity notes
""", """**The plans and the model.** AK sketched the plans by eye and over prints, and some of their
dimensions were indicative. `tools/prow/to_model.py` puts them on the lines of the model
(`tools/prow/model.json`, which `read_model.py` reads from the model's IFC file; its `from` says
which file and which save) and, where the model has nothing, of AK's own figures
(`tools/prow/plans.json` lists the lines and the plans). A corner within 15 mm of a line is on it,
the ends of a dimension are on the lines they were clicked beside and its figure says what it
measures there, a grid's bubble, line and name are the model's. S-0033's joint plates and the three
dimensions beside them are where AK's typed 1550, 1550 and 3300 put them (the typed figures are
`excluded`: their dimensions carry them now), and S-0030's plan is drawn again to the model at
1:100. A markup that went 5 mm or more, or reads differently, says so in `moved`. What the model
has otherwise than AK is listed in the hand-over's checks, not changed.

**Note** (the notes copied in from other drawings, and the cells of the engineer's schedules): the
Revit notes the element's text makes up, so that nobody has to guess from the lines. `texts` still
holds the lines as they are on the PDF.

```json
{"at_mm": [595.905, 120.487], "width_mm": 87.381, "room_mm": 48.189, "align": "centre"?,
 "paragraphs": [{"text": "CONSTRUCTION", "bold": true},
                {"text": "WORKING IN OR NEAR TO WATER (…", "list": "1", "number": 1}]}

{"at_mm": [109.652, 454.954], "width_mm": 0, "room_mm": 0, "type": "T92", "own_type": true,
 "paragraphs": [{"text": "Vertical"}, {"text": "NEd,ser", "sub": [[1, 6]]}]}
```

* `at_mm`: the top left of the first line's capitals (the top middle with `align: "centre"`).
  `width_mm`: where the text wraps; 0: nowhere, each paragraph is a line of its own (a cell, and
  a note of the schedule of pile reactions, whose lines fill the width of their page).
  `room_mm`: how far down it may reach; 0: nothing is said about that.
* `list`: `"1"` numbered, `"a"` lettered; `number`: the item's place in its list; `level: 1`: one
  step in (a list under a list, or a line in with an item's text). `"\\n"` in a text starts a new
  line of the same paragraph; an empty text is an empty line.
* `type`: the text style of its letters, bold where that is; without it they are those of most of
  the element's lines. `own_type: true`: the note keeps to that size whatever text type the user
  chose for all notes - a cell has no room for larger letters, and an opaque note would hide the
  rules around it.
* `italic: true`: the paragraph is slanted. `sub`, `sup`: the letters of the paragraph set low and
  high, each `[where they start in its text, how many]`.

## Fidelity notes
"""),
    ("""* `default_export: false`: sketch-to-scale and snapshot content (MK-SKETCH, MK-SNAPSHOT). Skip it
  unless the user switches it on.""",
     """* `default_export: false`: sketch-to-scale and snapshot content (MK-SKETCH, MK-SNAPSHOT). In a view
  of the model skip it unless the user switches it on: the model shows the bridge itself. In a
  drafting view draw it: nothing else shows the bridge there, and the view's dimensions and notes
  would stand around nothing."""),
]


def patch(text, patches, name):
    for old, new in patches:
        if text.count(old) != 1:
            raise SystemExit('%s: expected one of\n%s' % (name, old))
        text = text.replace(old, new)
    return text


main()
