"""Build DCAutomate's content/prow from the PRoW markups hand-over folder.

    python3 tools/prow/add_views.py <PRoW-markups-for-Revit folder> content/prow

What it does, and nothing else:
  * copies the dashboard (index.html, img/, data/) and data/revit (index, styles, sheets);
  * adds the views of every sheet from tools/prow/views.json: one viewport per view, with its
    title, scale and the rectangle it takes on the sheet. S-0015 keeps the eleven panels it
    already has. Each element gets the view it lies in (by the centre of its outline; where
    two views overlap, the smaller one), so the Revit buttons and the dashboard agree;
  * details.py: draws the details that were pasted onto the PDFs as pictures again, as elements
    like the others, and says which notes and lists the copied notes make up;
  * hatches.py: gives every hatch its true lines and writes them as a Revit pattern file
    (revit/PRoW hatches.pat, also offered on the dashboard's Handover page);
  * items.py: brings the dashboard's copy of the sheets into line with all that;
  * wraps the dashboard's data files in scripts, so the page opens straight from disk
    (a browser will not fetch files from a file:// page), and patches index.html to load
    them that way, to draw the viewports and to show the new parts.

The hand-over folder is read only; run it again after changing any file here.
"""
import json, os, re, shutil, sys

PT = 25.4 / 72
SRC, OUT = sys.argv[1], sys.argv[2]
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)            # `python3 -I` leaves the script's own folder out
sys.dont_write_bytecode = True
import details, hatches, items  # noqa: E402

H = 594.078                         # the sheets' height, mm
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


def board_views(sid, d, recs):
    """The same views as records of the dashboard's sheet, before its first item."""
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
        r = items.item(e, len(mine), 'Drawn again from the picture (#%s)' % detail.source.split('/')[1], tables, drawn)
        if e['id'] != '%s/%d' % (sid, r['i']):
            raise SystemExit('%s is item %d on the dashboard' % (e['id'], r['i']))
        r['v'] = e['view']
        if e.get('view_title'):
            r['vt'] = 1
        mine.append(r)
        recs.append(r)
    stats = recs[0]['stats']
    sources = {detail.source for _, detail in new}
    stats['images'] -= sum(1 for e in d['elements'] if e['id'] in sources and e['category'] == 'image')
    stats['redrawn'] = len(sources)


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
    for sid, recs in boards.items():
        board_details(sid, sheets[sid], recs, styles, {h['id']: h for h in every}, new.get(sid), moved)
        if sid in VIEWS:
            board_views(sid, sheets[sid], recs)
    template = load(db_src, 'data', 'dxf-template.json')
    with_layers(template, [x for x in styles['layers'] if x['name'] in {n for n, _ in details.LAYERS}])
    listed = load(db_src, 'data', 'sheets.json')
    for s in listed:
        s['stats'] = boards[s['id']][0]['stats']

    for d in (rv_out, db_out):
        if os.path.isdir(d):
            shutil.rmtree(d)
    os.makedirs(os.path.join(rv_out, 'sheets'))
    os.makedirs(os.path.join(db_out, 'data'))
    shutil.copytree(os.path.join(db_src, 'img'), os.path.join(db_out, 'img'))
    for sid, d in sheets.items():
        with open(os.path.join(rv_out, 'sheets', sid + '.json'), 'w', encoding='utf-8') as f:
            json.dump(d, f, ensure_ascii=False, separators=(',', ':'))
        write_data(db_out, 'data/%s.json' % sid, boards[sid])
    with open(os.path.join(rv_out, 'index.json'), 'w', encoding='utf-8') as f:
        json.dump(index, f, ensure_ascii=False, indent=1)
    with open(os.path.join(rv_out, 'styles.json'), 'w', encoding='utf-8') as f:
        json.dump(styles, f, ensure_ascii=False, indent=1)
    with open(os.path.join(rv_out, hatches.FILE_NAME), 'w', encoding='ascii', newline='') as f:
        f.write(hatches.pat_text(every))
    write_data(db_out, 'data/sheets.json', listed)
    write_data(db_out, 'data/dxf-template.json', template)
    write_data(db_out, 'data/hatches.json', {
        'file': hatches.FILE_NAME, 'pat': hatches.pat_text(every),
        'hatches': [{'id': h['id'], 'name': h['name'], 'what': h['what'], 'where': h['where'],
                     'lines': [[round(v, 5) for v in l[:5]] + [[round(v, 5) for v in l[5]]] for l in h['lines']]} for h in every]})
    schema = open(os.path.join(rv_src, 'SCHEMA.md'), encoding='utf-8').read()
    with open(os.path.join(rv_out, 'SCHEMA.md'), 'w', encoding='utf-8', newline='\n') as f:
        f.write(patch(schema, SCHEMA_PATCHES, 'SCHEMA.md'))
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
        f.write(patch(html, PATCHES, 'index.html'))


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
    <li><b>Bearing plinth section on S-0011</b>The copied section's 700 wide bearing plates don't fit between 350 and 350, so the bearing is drawn to the plan beside it (300 plates, 200 pad). Its beam is still the 300 × 500 of the copied section, where S-0020 and S-0033 now have the 200 × 100.</li>"""),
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
    ("""* `fill_patterns[]`: `{id: "MK-CROSS", region, dxf_name, grids: [FillGrid], pat: ".pat text"}`.
  Drafting patterns at paper scale. Each grid is""",
     """* `fill_patterns[]`: `{id: "MK-CROSS", region, dxf_name, dxf_scale, name: "PRoW Fill Crosshatch",
  grids: [FillGrid], pat: ".pat text"}`. Drafting patterns at paper scale, their lines taken from
  the PDF's own tiles (the redrawn details: measured off the pictures). `PRoW hatches.pat` beside
  this file holds all of them under their `name`, ready for Revit's Fill Patterns dialog. Each grid is"""),
    ("""### View (S-0015 only)
""", """### View

S-0015's come with the data; the others' are from `tools/prow/views.json` (`title_elements`: the
elements that are the view's own title).
"""),
    ("""One per Bluebeam markup, or per generated bridge part on S-0015.
""", """One per Bluebeam markup, per generated bridge part on S-0015, or per piece of a detail drawn again
(`author` "redrawn"; `markup` is the picture's name with a number: `FOXLFDEBQQBFDMGO.12`). The
details that sat on the PDFs as pictures are drawn by `tools/prow/details.py`: hatches first, then
linework, dimensions and notes, measured to read right at their view's scale.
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
  snapshot that is drawn again now, a correction that is worked into the drawing. Don't draw those."""),
    ("""* `view` (S-0015): the panel the element belongs to; `view_frame: true` marks the panel's own
  border rectangle.
* `moved` (S-0015): what the bridge redraw did to this markup (moved under a post, snapped to
  the 1,250 grid, …).""", """* `view`: the view (S-0015: the panel) the element belongs to; `view_frame: true` marks the panel's
  own border rectangle, `view_title: true` the title of the view.
* `moved`: what the bridge redraw on S-0015 did to this markup (moved under a post, snapped to
  the 1,250 grid, …), or that a note of S-0033 went along with the detail drawn again."""),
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
""", """**Note** (the notes copied in from other drawings): the Revit notes the element's text makes up, so
that nobody has to guess from the lines. `texts` still holds the lines as they are on the PDF.

```json
{"at_mm": [595.905, 120.487], "width_mm": 87.381, "room_mm": 48.189, "align": "centre"?,
 "paragraphs": [{"text": "CONSTRUCTION", "bold": true},
                {"text": "WORKING IN OR NEAR TO WATER (…", "list": "1", "number": 1}]}
```

* `at_mm`: the top left of the first line's capitals (the top middle with `align: "centre"`).
  `width_mm`: where the text wraps. `room_mm`: how far down it may reach.
* `list`: `"1"` numbered, `"a"` lettered; `number`: the item's place in its list; `level: 1`: one
  step in (a list under a list, or a line in with an item's text). `"\\n"` in a text starts a new
  line of the same paragraph; an empty text is an empty line.

## Fidelity notes
"""),
]


def patch(text, patches, name):
    for old, new in patches:
        if text.count(old) != 1:
            raise SystemExit('%s: expected one of\n%s' % (name, old))
        text = text.replace(old, new)
    return text


main()
