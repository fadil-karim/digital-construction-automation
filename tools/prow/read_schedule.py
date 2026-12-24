#!/usr/bin/env python3
"""Reads one of the engineer's schedules off the PDF it was printed to, for tools/prow/schedule.py.

    python3 tools/prow/read_schedule.py <schedule.pdf> <tools/prow/its name.json>

    Bedhampton_PRoW_Bearing_Schedule_PD6703_P01_for_drawing.pdf     bearing_schedule.json
    Bedhampton_PRoW_Piling_Schedule_DRAFT_ForDrawingP01.pdf         pile_reactions.json

A schedule (the bearings' is PD 6703:2009 Annex A, Table A.1; the piles' is the characteristic
pile reactions) comes from the engineer as a spreadsheet printed to PDF: A4 pages, each with the
head of the table again. What is written here is one table: the first page, and under it what
every further page has below its repeated head. `pages` says where each page's own part starts,
and `edges` how thick the two rules were that are one rule there now, for a schedule whose pages
are to stand beside each other.

  * Rules are the thin boxes a spreadsheet prints for the borders of its cells. Runs in one line
    are joined, and ends are brought onto the rules they meet.
  * Text is read letter by letter, each letter into the cell whose rules are around it, so the
    words of a cell stay together however they were wrapped. A line is the letters of a cell on
    one baseline, with the small ones set low or high beside them as its subscripts and
    superscripts. Where no rules part them (the footnotes, the notes, a table's title) a
    paragraph ends where the letters change, and at a line that ends a sentence - unless the
    next line follows as closely as the lines inside a paragraph do: "(BS EN 1990 cl." ends a
    line, not a note. Words far apart on one line (the numbers over the columns) are each on
    their own.
  * Left out: what is printed outside the table (the page footer), fills (the black band behind
    the headings, the grey shading: text over them would not show on a drawing) and pictures.
    The logo of the first page is only said to be left out; a picture further down is listed
    in `pictures` with the room it takes, for schedule.py to draw again if it knows it.
  * A cell whose text is cut off at its foot, or runs over the rule under it, cannot be drawn like
    that. COMPLETED below gives the words a cut cell ends with; the row is then made as much
    taller as it needs, and everything under it moves down. Each such change is in the file's
    "changes", in words.

What it writes: `size_pt` (the table's width and height), `pages` (how far down each page's own
part starts), `edges` (for each page after the first: how thick the foot of the page before it
and the rule under its own repeated head are on the PDF - in the one table they are one thin
rule between two rows), `pictures` (left, top, right, foot of each one below the first page's head),
`rules` ("h" or "v", from, to, where, how thick), `blocks` (a cell's text: the cell, `align`,
`flow` for text no rules hold in - it may wrap anew -, the size of its letters, and its lines,
each with its baseline and its pieces; a piece set low or high has `script`, and its own size
and baseline), `changes` and `left_out`.
Lengths are PDF points (1/72 inch), x to the right, y down, from the table's top left corner.
Needs pdfplumber; nothing else in tools/prow does.
"""
import json
import os
import re
import sys

# A cell cut off on the PDF, known by its last line there: the lines that finish it. The words are
# those of the cell beside it, which says the same of its own bearing.
COMPLETED = {
    'than 6 kN (PD': ['6703 cl. 4.4.2).'],
}

THIN = 2.2              # a filled box no thicker than this is a rule
NEAR = 1.6              # how far an end may be from the rule it meets
CLEAR = 1.2             # how far above the rule under it a cell's last baseline is, as the spreadsheet prints its rows
TIGHT = 0.9             # nearer than this, the line is on the rule: it ran out of its row
APART = 2.5             # letters of one line further apart than this many times their size are not one text
CLOSE = 0.12            # a line no further below the one above than the lines of a paragraph are, and this, goes on with it
WIDE = 1.5              # a line this many times further down starts a paragraph, whatever the one above ends with


def grey(colour):
    if colour is None:
        return 0.0
    if isinstance(colour, (list, tuple)):
        return float(colour[0]) if colour else 0.0
    return float(colour)


def page_parts(page):
    """A page's rules as [kind, from, to, at, thickness] and its letters."""
    h = float(page.height)
    rules = []
    for r in list(page.rects) + [c for c in page.curves if len(c.get('pts') or ()) in (4, 5)]:
        if not r.get('fill') or grey(r.get('non_stroking_color')) > 0.6:
            continue
        x0, x1, y0, y1 = float(r['x0']), float(r['x1']), float(r['top']), float(r['bottom'])
        w, t = x1 - x0, y1 - y0
        if t <= THIN and w > 3 * t:
            rules.append(['h', x0, x1, (y0 + y1) / 2, t])
        elif w <= THIN and t > 3 * w:
            rules.append(['v', y0, y1, (x0 + x1) / 2, w])
    letters = []
    for c in page.chars:
        m = c['matrix']
        if abs(m[1]) > 1e-6 or abs(m[2]) > 1e-6:
            raise SystemExit('text that is not level on page %d' % page.page_number)
        font = c['fontname'].split('+')[-1]
        letters.append({'t': c['text'], 'x0': float(c['x0']), 'x1': float(c['x1']), 'base': h - float(m[5]), 'size': round(float(c['size']), 2),
                        'bold': 'Bold' in font, 'italic': 'Italic' in font or 'Oblique' in font})
    pictures = [[float(i['x0']), float(i['top']), float(i['x1']), float(i['bottom'])] for i in page.images]
    return rules, letters, pictures


def text_rows(letters):
    """The page's text line by line: (baseline to half a point, the words on it)."""
    rows = {}
    for c in letters:
        rows.setdefault(round(c['base'] * 2) / 2, []).append(c)
    return [(y, ''.join(c['t'] for c in sorted(rows[y], key=lambda c: c['x0'])).strip()) for y in sorted(rows)]


def joined(rules):
    """Runs of one rule in one line as one rule; ends brought onto the rules they meet."""
    out = []
    for kind in 'hv':
        lines = {}
        for r in rules:
            if r[0] != kind:
                continue
            at = next((k for k in lines if abs(k - r[3]) <= 0.8), r[3])
            lines.setdefault(at, []).append(r)
        for at in sorted(lines):
            run = None
            for r in sorted(lines[at], key=lambda r: r[1]):
                if run is not None and r[1] <= run[2] + NEAR:
                    run[2], run[4] = max(run[2], r[2]), max(run[4], r[4])
                else:
                    run = [kind, r[1], r[2], at, r[4]]
                    out.append(run)
    for r in out:
        across = sorted(o[3] for o in out if o[0] != r[0] and o[1] - NEAR <= r[3] <= o[2] + NEAR)
        for k in (1, 2):
            near = [a for a in across if abs(a - r[k]) <= NEAR]
            if near:
                r[k] = min(near, key=lambda a: abs(a - r[k]))
    return [r for r in out if r[2] - r[1] > NEAR]


def stretch(rules, letters, y, more, pages=(), pictures=()):
    """Makes room: everything below y moves down by `more`, and what crosses y grows by it."""
    for r in rules:
        if r[0] == 'h':
            if r[3] > y:
                r[3] += more
        else:
            r[1], r[2] = (r[1] + more if r[1] > y else r[1]), (r[2] + more if r[2] > y else r[2])
    for c in letters:
        if c['base'] > y:
            c['base'] += more
    for k, start in enumerate(pages):
        if start > y:
            pages[k] += more
    for p in pictures:
        p[1], p[3] = (p[1] + more if p[1] > y else p[1]), (p[3] + more if p[3] > y else p[3])


def cell_of(rules, box, x, y):
    """The cell a point is in: the nearest rules around it that pass it, else the table's edge."""
    left = max([r[3] for r in rules if r[0] == 'v' and r[3] <= x and r[1] - NEAR <= y <= r[2] + NEAR] or [box[0]])
    right = min([r[3] for r in rules if r[0] == 'v' and r[3] >= x and r[1] - NEAR <= y <= r[2] + NEAR] or [box[2]])
    top = max([r[3] for r in rules if r[0] == 'h' and r[3] <= y and r[1] - NEAR <= x <= r[2] + NEAR] or [box[1]])
    foot = min([r[3] for r in rules if r[0] == 'h' and r[3] >= y and r[1] - NEAR <= x <= r[2] + NEAR] or [box[3]])
    return (round(left, 2), round(top, 2), round(right, 2), round(foot, 2))


def lines_of(letters):
    """A cell's letters as its lines, top to bottom: each the pieces of one baseline, with the
    small letters set low or high beside them."""
    size = max(c['size'] for c in letters if c['t'].strip())      # the small ones are never the most of a cell by rule: "max. NEd,ser"
    main = [c for c in letters if c['size'] >= 0.8 * size]
    small = [c for c in letters if c['size'] < 0.8 * size]
    if not main:
        main, small = small, []
    bases = []
    for c in sorted(main, key=lambda c: c['base']):
        if not bases or c['base'] - bases[-1] > 1.0:
            bases.append(c['base'])
    rows = [[b, []] for b in bases]
    for c in main:
        min(rows, key=lambda r: abs(r[0] - c['base']))[1].append((c, ''))
    for c in small:
        row = min(rows, key=lambda r: abs(r[0] - c['base']))
        if abs(row[0] - c['base']) > 0.75 * size:
            raise SystemExit('a small letter %r with no line to belong to' % c['t'])
        row[1].append((c, 'sub' if c['base'] > row[0] + 0.3 else 'sup'))
    lines = []
    for base, row in rows:
        row.sort(key=lambda p: p[0]['x0'])
        pieces = []
        for c, script in row:
            p = pieces[-1] if pieces else None
            if p is None or p['script'] != script or p['bold'] != c['bold'] or p['italic'] != c['italic'] or abs(p['size'] - c['size']) > 0.01:
                p = {'x': c['x0'], 'x1': c['x1'], 'base': c['base'], 'size': c['size'], 'text': '', 'script': script, 'bold': c['bold'], 'italic': c['italic']}
                pieces.append(p)
            elif c['x0'] - p['x1'] > 0.3 * c['size'] and not p['text'].endswith(' ') and c['t'] != ' ':
                p['text'] += ' '
            p['text'] += c['t']
            p['x1'] = max(p['x1'], c['x1'])
        # the blanks at a line's two ends are not its words
        while pieces and not pieces[-1]['text'].strip():
            pieces.pop()
        while pieces and not pieces[0]['text'].strip():
            pieces.pop(0)
        if not pieces:
            continue
        last = pieces[-1]
        cut = len(last['text']) - len(last['text'].rstrip())
        if cut:
            last['x1'] -= sum(c['x1'] - c['x0'] for c, _ in row[-cut:])
            last['text'] = last['text'].rstrip()
        first = pieces[0]
        lead = len(first['text']) - len(first['text'].lstrip())
        if lead:
            first['x'] += sum(c['x1'] - c['x0'] for c, _ in row[:lead])
            first['text'] = first['text'].lstrip()
        lines.append({'base': base, 'pieces': pieces})
    return size, lines


def words(line):
    return ''.join(p['text'] for p in line['pieces'])


def letters_of(line):
    """What letters a line starts in: their size, bold, italic."""
    p = line['pieces'][0]
    return p['size'], p['bold'], p['italic']


def ends_sentence(line):
    return bool(re.search(r'[.!?]$', words(line)))


def paragraphs(lines):
    """The lines of text no rules hold in, as its paragraphs. Inside a paragraph the lines follow
    each other at one pitch, known from a line that ends no sentence and the line under it."""
    pairs = list(zip(lines, lines[1:]))
    inside = [b['base'] - a['base'] for a, b in pairs if letters_of(a) == letters_of(b) and not ends_sentence(a)]
    pitch = min(inside) if inside else None
    out = [[lines[0]]]
    for a, b in pairs:
        gap = b['base'] - a['base']
        if (letters_of(a) != letters_of(b) or (pitch is not None and gap > WIDE * pitch)
                or (ends_sentence(a) and (pitch is None or gap > pitch + CLOSE))):
            out.append([])
        out[-1].append(b)
    return out


def twin(blocks, letters, text, like):
    """Where a line says `text` in letters like those of the piece `like`: its start and its
    letters. The words that finish a cut cell are taken from there, so they are as wide as the PDF
    has them."""
    for b in blocks:
        for line in b['lines']:
            p = line['pieces'][0]
            if len(line['pieces']) != 1 or p['text'] != text or abs(p['size'] - like['size']) > 0.01 or (p['bold'], p['italic']) != (like['bold'], like['italic']):
                continue
            same = sorted((c for c in letters if abs(c['base'] - p['base']) < 0.01 and p['x'] - 0.01 <= c['x0'] and c['x1'] <= p['x1'] + 0.01),
                          key=lambda c: c['x0'])
            if ''.join(c['t'] for c in same).replace(' ', '') == text.replace(' ', ''):
                return p['x'], same
    raise SystemExit('the words %r, which finish a cut cell, stand nowhere else in the table in the same letters' % text)


def apart(letters):
    """A cell's letters, in more than one lot where they are one line with wide gaps in it."""
    inked = sorted((c for c in letters if c['t'].strip()), key=lambda c: c['x0'])
    if not inked or max(c['base'] for c in inked) - min(c['base'] for c in inked) > 1.0:
        return [letters]
    lots = [[inked[0]]]
    for c in inked[1:]:
        if c['x0'] - lots[-1][-1]['x1'] > APART * c['size']:
            lots.append([])
        lots[-1].append(c)
    if len(lots) == 1:
        return [letters]
    return [[c for c in letters if lot[0]['x0'] <= c['x0'] <= lot[-1]['x0']] for lot in lots]


def read(path):
    import pdfplumber
    pdf = pdfplumber.open(path)
    changes, left_out = [], []
    rules, letters = [], []
    pages, edges, later = [0.0], [], []         # where each page's own part starts and what met there; the pictures below the first page's head
    head = None
    for n, page in enumerate(pdf.pages, 1):
        r, c, pictures = page_parts(page)
        r = joined(r)
        if not r:
            raise SystemExit('page %d has no table' % n)
        top = min(x[3] for x in r if x[0] == 'h')
        foot = max(x[3] for x in r if x[0] == 'h')
        outside = [x for x in c if not top - 2 <= x['base'] <= foot + 2]
        for y, s in text_rows(outside):
            if s and n == 1:
                left_out.append('outside the table: ' + s)
        c = [x for x in c if top - 2 <= x['base'] <= foot + 2]
        if pictures and n == 1:
            box = [round(min(p[0] for p in pictures), 1), round(min(p[1] for p in pictures), 1), round(max(p[2] for p in pictures), 1), round(max(p[3] for p in pictures), 1)]
            left_out.append('a picture (the logo), %g x %g pt in the top left cell' % (round(box[2] - box[0], 1), round(box[3] - box[1], 1)))
        if n == 1:
            head = text_rows(c)
            rules, letters = r, c
            continue
        # the head this page repeats: its lines are the first page's, line for line
        mine = text_rows(c)
        same = 0
        while same < min(len(head), len(mine)) and head[same] == mine[same]:
            same += 1
        if same == 0:
            raise SystemExit('page %d does not start with the head of the table' % n)
        start = min(x[3] for x in r if x[0] == 'h' and x[3] > mine[same - 1][0])
        if same < len(mine) and mine[same][0] < start:
            raise SystemExit('page %d: the repeated head ends inside a row' % n)
        end = max(x[3] for x in rules if x[0] == 'h')
        down = end - start
        for x in r:
            if x[0] == 'h':
                if x[3] > start + NEAR:
                    rules.append(['h', x[1], x[2], x[3] + down, x[4]])
            elif x[2] > start + NEAR:
                rules.append(['v', max(x[1], start) + down, x[2] + down, x[3], x[4]])
        for x in c:
            if x['base'] > start:
                x['base'] += down
                letters.append(x)
        pages.append(end)
        edges.append([max(x[4] for x in rules if x[0] == 'h' and abs(x[3] - end) <= 0.8),
                      max(x[4] for x in r if x[0] == 'h' and abs(x[3] - start) <= 0.8)])
        for p in pictures:
            if p[1] > start:
                later.append([p[0], p[1] + down, p[2], p[3] + down])
                left_out.append('a picture on page %d, %g x %g pt: listed in "pictures"' % (n, round(p[2] - p[0], 1), round(p[3] - p[1], 1)))
        # the foot of the page before is a rule between two rows now
        for x in rules:
            if x[0] == 'h' and abs(x[3] - end) <= 0.8:
                x[4] = min(x[4], 0.72)
        changes.append('Page %d follows page %d without its repeated head (%d lines of text).' % (n, n - 1, same))
    rules = joined(rules)

    def table():
        return [min(r[3] for r in rules if r[0] == 'v'), min(r[3] for r in rules if r[0] == 'h'),
                max(r[3] for r in rules if r[0] == 'v'), max(r[3] for r in rules if r[0] == 'h')]

    def blocks():
        box, cells = table(), {}
        for c in letters:
            cells.setdefault(cell_of(rules, box, (c['x0'] + c['x1']) / 2, c['base'] - 0.3 * c['size']), []).append(c)
        out = []
        for cell in sorted(cells, key=lambda k: (k[1], k[0])):
            if not any(c['t'].strip() for c in cells[cell]):
                continue
            lots = apart(cells[cell])
            for lot in lots:
                size, lines = lines_of(lot)
                walled = len(lots) == 1 and all(any(r[0] == 'v' and abs(r[3] - x) <= 0.8 and r[1] - NEAR <= lines[0]['base'] <= r[2] + NEAR for r in rules)
                                                for x in (cell[0], cell[2]))
                out.append({'cell': cell, 'size': size, 'lines': lines, 'walled': walled, 'alone': len(lots) > 1})
        return out

    # the cells cut off on the PDF, finished
    for b in blocks():
        more = COMPLETED.get(words(b['lines'][-1]))
        if not more:
            continue
        last = b['lines'][-1]
        pitch = last['base'] - b['lines'][-2]['base']
        p = last['pieces'][0]
        stretch(rules, letters, b['cell'][3] - 0.01, len(more) * pitch, pages, later)
        for i, text in enumerate(more, 1):
            # as wide as the PDF has these words where they stand in full
            x, same = twin(blocks(), letters, text, p)
            for c in same:
                letters.append(dict(c, x0=c['x0'] - x + p['x'], x1=c['x1'] - x + p['x'], base=last['base'] + i * pitch))
        changes.append('The cell that ends "%s" is cut off at its foot on the PDF. It is finished with "%s", the words the cell beside it ends with, '
                       'and its row is %.1f pt taller for them; what is below moved down.' % (words(last), ' '.join(more), len(more) * pitch))

    # a last line that ran out of its row: room for it above the rule under it
    while True:
        tight = None
        for b in blocks():
            base = b['lines'][-1]['base']
            if base > b['cell'][3] - TIGHT:
                tight = b, base + CLEAR - b['cell'][3]
                break
        if tight is None:
            break
        b, more = tight
        stretch(rules, letters, b['cell'][3] - 0.01, more, pages, later)
        changes.append('The text that ends "%s" runs onto the rule under it on the PDF. Its row is %.1f pt taller; what is below moved down.'
                       % (words(b['lines'][-1])[-48:], more))

    box = table()
    out = {'file': os.path.basename(path), 'size_pt': [round(box[2] - box[0], 2), round(box[3] - box[1], 2)],
           'pages': [round(max(y - box[1], 0.0), 2) for y in pages], 'edges': [[round(a, 2), round(b, 2)] for a, b in edges],
           'pictures': [[round(p[0] - box[0], 2), round(p[1] - box[1], 2), round(p[2] - box[0], 2), round(p[3] - box[1], 2)] for p in later],
           'rules': [], 'blocks': [], 'changes': changes, 'left_out': left_out}
    for r in sorted(rules, key=lambda r: (r[0], r[3], r[1])):
        a, b, at = round(r[1] - (box[0] if r[0] == 'h' else box[1]), 2), round(r[2] - (box[0] if r[0] == 'h' else box[1]), 2), round(r[3] - (box[1] if r[0] == 'h' else box[0]), 2)
        out['rules'].append([r[0], a, b, at, round(r[4], 2)])
    for b in blocks():
        cell = [round(b['cell'][0] - box[0], 2), round(b['cell'][1] - box[1], 2), round(b['cell'][2] - box[0], 2), round(b['cell'][3] - box[1], 2)]
        free = not b['walled'] and not b['alone']
        for para in (paragraphs(b['lines']) if free else [b['lines']]):
            size = max(p['size'] for l in para for p in l['pieces'] if not p['script'])
            gaps = [(l['pieces'][0]['x'] - b['cell'][0], b['cell'][2] - l['pieces'][-1]['x1']) for l in para]
            centred = b['walled'] and all(abs(g[0] - g[1]) <= 2.0 for g in gaps) and any(g[0] > 3.0 for g in gaps)
            if not centred and max(g[0] for g in gaps) - min(g[0] for g in gaps) > 1.0:
                raise SystemExit('lines that neither start together nor are centred: ' + ' / '.join(words(l) for l in para))
            out['blocks'].append({
                'cell': cell, 'align': 'centre' if centred else 'left', 'flow': free, 'size': size,
                'lines': [{'base': round(l['base'] - box[1], 2), 'pieces': [
                    dict({'x': round(p['x'] - box[0], 2), 'w': round(p['x1'] - p['x'], 2), 'text': p['text']},
                         **dict((k, p[k]) for k in ('script', 'bold', 'italic') if p[k]),
                         **({'size': p['size'], 'base': round(p['base'] - box[1], 2)} if p['script'] else
                            {'size': p['size']} if abs(p['size'] - size) > 0.01 else {}))
                    for p in l['pieces']]} for l in para]})
    return out


def main(argv):
    if len(argv) < 3:
        raise SystemExit(__doc__)
    out = read(argv[1])
    to = argv[2]
    with open(to, 'w', encoding='utf-8', newline='\n') as f:
        f.write('{\n')
        keys = list(out)
        for k in keys:
            end = ',\n' if k != keys[-1] else '\n'
            if k in ('rules', 'blocks', 'changes', 'left_out'):
                f.write(' %s: [\n%s\n ]%s' % (json.dumps(k), ',\n'.join('  ' + json.dumps(v, ensure_ascii=False) for v in out[k]), end))
            else:
                f.write(' %s: %s%s' % (json.dumps(k), json.dumps(out[k], ensure_ascii=False), end))
        f.write('}\n')
    print('%s: %g x %g pt, %d rules, %d blocks of text' % (to, out['size_pt'][0], out['size_pt'][1], len(out['rules']), len(out['blocks'])))
    for c in out['changes']:
        print('changed: ' + c)
    for c in out['left_out']:
        print('left out: ' + c)


if __name__ == '__main__':
    main(sys.argv)
