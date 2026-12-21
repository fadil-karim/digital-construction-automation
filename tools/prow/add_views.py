"""Build DCAutomate's content/prow from the PRoW markups hand-over folder.

    python3 tools/prow/add_views.py <PRoW-markups-for-Revit folder> content/prow

What it does, and nothing else:
  * copies the dashboard (index.html, img/, data/) and data/revit (index, styles, sheets);
  * adds the views of every sheet from tools/prow/views.json: one viewport per view, with its
    title, scale and the rectangle it takes on the sheet. S-0015 keeps the eleven panels it
    already has. Each element gets the view it lies in (by the centre of its outline; where
    two views overlap, the smaller one), so the Revit buttons and the dashboard agree;
  * wraps the dashboard's data files in scripts, so the page opens straight from disk
    (a browser will not fetch files from a file:// page), and patches index.html to load
    them that way and to draw the viewports.
"""
import json, os, re, shutil, sys

PT = 25.4 / 72
SRC, OUT = sys.argv[1], sys.argv[2]
HERE = os.path.dirname(os.path.abspath(__file__))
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


def main():
    rv_src, rv_out = os.path.join(SRC, 'data', 'revit'), os.path.join(OUT, 'revit')
    db_src, db_out = os.path.join(SRC, 'dashboard'), os.path.join(OUT, 'dashboard')
    for d in (rv_out, db_out):
        if os.path.isdir(d):
            shutil.rmtree(d)
    os.makedirs(os.path.join(rv_out, 'sheets'))
    os.makedirs(os.path.join(db_out, 'data'))
    shutil.copy(os.path.join(rv_src, 'styles.json'), rv_out)
    shutil.copy(os.path.join(rv_src, 'SCHEMA.md'), rv_out)
    shutil.copytree(os.path.join(db_src, 'img'), os.path.join(db_out, 'img'))
    index = json.load(open(os.path.join(rv_src, 'index.json'), encoding='utf-8'))
    H = 594.078
    for s in index['sheets']:
        sid = s['id']
        d = json.load(open(os.path.join(rv_src, 'sheets', sid + '.json'), encoding='utf-8'))
        if sid in VIEWS:
            if d['views']:
                raise SystemExit(sid + ' has views already')
            views = []
            for v in VIEWS[sid]:
                r = v['rect']
                view = {'id': sid + '-' + v['key'], 'title': v['title'], 'rect_mm': r, 'scale': v['scale'],
                        'origin_mm': [r[0], r[1]], 'axes': {'x': [1, 0], 'y': [0, 1]},
                        'frame': "the view's bottom-left corner", 'note': v.get('note', ''),
                        'title_elements': ['%s/%d' % (sid, n) for n in v.get('title_els', [])]}
                if 'title_scale' in v:
                    view['title_scale'] = v['title_scale']
                if 'measure' in v:
                    view['measure'] = v['measure']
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
        s['views'] = len(d['views'])
        with open(os.path.join(rv_out, 'sheets', sid + '.json'), 'w', encoding='utf-8') as f:
            json.dump(d, f, ensure_ascii=False, separators=(',', ':'))
        # the dashboard's copy of the sheet
        recs = json.load(open(os.path.join(db_src, 'data', sid + '.json'), encoding='utf-8'))
        by_name = {e['markup']: e for e in d['elements']}
        if sid in VIEWS:
            vrecs = []
            for v in d['views']:
                r = v['rect_mm']
                vrec = {'type': 'view', 'id': v['id'], 'sheet': sid, 'title': v['title'],
                        'rect': [round(r[0] / PT, 2), round((H - r[3]) / PT, 2), round(r[2] / PT, 2), round((H - r[1]) / PT, 2)],
                        'scale': v['scale'], 'base': [round(r[0] / PT, 2), round((H - r[1]) / PT, 2)],
                        'axes': {'x': [1, 0], 'y': [0, -1]}, 'frame': v['frame'], 'note': v['note']}
                if 'title_scale' in v:
                    vrec['title_scale'] = v['title_scale']
                vrecs.append(vrec)
            first_item = next((i for i, r in enumerate(recs) if r['type'] == 'item'), len(recs))
            recs[first_item:first_item] = vrecs
        for r in recs:
            if r['type'] != 'item':
                continue
            e = by_name.get(r.get('nm'))
            if e and e.get('view'):
                r['v'] = e['view']
            if e and e.get('view_title'):
                r['vt'] = 1
        write_data(db_out, 'data/%s.json' % sid, recs)
    with open(os.path.join(rv_out, 'index.json'), 'w', encoding='utf-8') as f:
        json.dump(index, f, ensure_ascii=False, indent=1)
    for name in ('sheets.json', 'dxf-template.json'):
        write_data(db_out, 'data/' + name, json.load(open(os.path.join(db_src, 'data', name), encoding='utf-8')))
    html = open(os.path.join(db_src, 'index.html'), encoding='utf-8').read()
    # the drawing register the dashboard shows (Handover & checks): every drawing of the set,
    # with the number and title the Create Sheets button gives a sheet that is not in the model
    titles = {s['id']: s['title'] for s in index['sheets']}
    register = []
    for no, sid, title in re.findall(r"\['(\d+)', '(S-\d{4})', '([^']*)'\]", html):
        register.append({'no': int(no), 'id': sid, 'number': 'HTR-GHD-PR-BD-DR-' + sid,
                         'title': titles.get(sid, title), 'data': sid in titles})
    if len(register) < len(titles):
        raise SystemExit('index.html: the drawing register (REG) was not found')
    with open(os.path.join(rv_out, 'register.json'), 'w', encoding='utf-8') as f:
        json.dump(register, f, ensure_ascii=False, indent=1)
    with open(os.path.join(db_out, 'index.html'), 'w', encoding='utf-8', newline='\n') as f:
        f.write(patch_html(html))


def write_data(db_out, url, obj):
    body = dump_records(obj) if isinstance(obj, list) else json.dumps(obj, ensure_ascii=False, separators=(',', ':'))
    with open(os.path.join(db_out, url[:-5] + '.js'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('(window.PROW_DATA = window.PROW_DATA || {})[%s] =\n%s;\n' % (json.dumps(url), body))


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
]


def patch_html(html):
    for old, new in PATCHES:
        if html.count(old) != 1:
            raise SystemExit('index.html: expected one of\n' + old)
        html = html.replace(old, new)
    if '#showRemoved' in html and "$('#showVp').onchange" not in html:
        html = html.replace("""$('#showRemoved').onchange""", """$('#showVp').onchange = e => { S.showVp = e.target.checked; persist(); render(); };
$('#showRemoved').onchange""", 1)
    return html


main()
