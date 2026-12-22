"""The schedule of bearings on S-0011, set out from the engineer's PDF of it.

On the markups the schedule is a crossed box with the words BEARING SCHEDULE pointing at it: the
engineer kept its place and sent the schedule itself afterwards, a spreadsheet printed to PDF.
`read_schedule.py` reads that PDF into bearing_schedule.json - the rules of the table and the text
of every cell, as one table. `bearing_schedule` here sets it out in the box, and `details.build`
takes it in like a detail drawn again: the rules are lines, every cell is an element.

  * The table is as tall as the box and stands in its middle, so its letters are a little
    smaller than on the PDF's A4 pages (`scale`).
  * `texts` has a cell's words piece by piece where the PDF has them - the letters set low or
    high as small pieces of their own - for the window, the DXF files and the list of texts.
  * `notes` says what Revit is to make of them: one note for the cell, a paragraph for each of
    its lines, the low and high letters as subscripts and superscripts of the note itself
    (`sub`, `sup`: where in the paragraph, and how many letters). Text no rules hold in - the
    footnotes - is one paragraph that wraps at the table's width, in italics as on the PDF.
  * Every note says which text style its letters have (`type`) and keeps to it (`own_type`),
    whatever text type is chosen for all notes: a table has no room for letters of another
    size, and a note with an opaque background would hide its rules.

Not drawn: the logo in the top left cell (a picture), the black band behind the column
headings and the grey shading of some rows (letters on a fill do not show on a drawing: the
headings are bold between their rules), and the spreadsheet's own page footer.

A new revision of the schedule: run read_schedule.py on its PDF, then add_views.py.
"""
import json
import os

HERE = os.path.dirname(os.path.abspath(__file__))
PT = 25.4 / 72
SHEET, VIEW, SOURCE, VIEW_SCALE = 'S-0011', 'S-0011-V6', 'S-0011/99', 20
# the engineer's crossed box: left, foot, right and top, mm on the sheet
BOX = (53.809, 135.59, 248.049, 532.79)
# the box, its two diagonals and the words pointing at it
PLACE = ('S-0011/99', 'S-0011/100', 'S-0011/101', 'S-0011/102')
STOOD = 'Kept the place of the schedule of bearings, which stands here now'
BY, DATE = 'schedule', '2026-12-22 12:00'
THIN, WIDE = 'L2', 'L64'            # the line styles details.py draws a table with
THICK_PT = 1.1                      # a rule at least this thick on the PDF is one of the heavy ones
CAP = 0.716                         # the height of Arial's capitals, of its size
MARGIN = 1.5                        # what a wrapped note keeps clear of the table's edge, mm


def rnd(p):
    return [round(p[0], 3), round(p[1], 3)]


def load():
    with open(os.path.join(HERE, 'bearing_schedule.json'), encoding='utf-8') as f:
        return json.load(f)


def scale(data):
    """Millimetres on the sheet for a point of the PDF: the table as tall as the box."""
    s = (BOX[3] - BOX[1]) / data['size_pt'][1]
    if data['size_pt'][0] * s > BOX[2] - BOX[0]:
        raise SystemExit('the schedule of bearings is too wide for its box at the height of the box')
    return s


def kind(block, piece):
    """What letters a piece is set in: their size on the PDF, bold, italic."""
    return piece.get('size', block['size']), bool(piece.get('bold')), bool(piece.get('italic'))


def text_styles(styles):
    """The text styles of the schedule's letters: kind -> style. The ones styles.json does not
    have are added to it, numbered on from its last (`details.build` asks first, so that they
    are there when the uses are counted)."""
    data = load()
    s = scale(data)
    have = {t['name']: t for t in styles['texts']}
    last = max(int(t['id'][1:]) for t in styles['texts'])
    out = {}
    for size, bold, italic in sorted({kind(b, p) for b in data['blocks'] for l in b['lines'] for p in l['pieces']}, key=lambda k: (-k[0], k[1], k[2])):
        mm = size * s
        name = 'MK Arial %s%.2f #000000' % ('Bold ' if bold else 'Italic ' if italic else '', mm)
        if name not in have:
            last += 1
            have[name] = {'id': 'T%d' % last, 'name': name, 'font': 'Arial', 'bold': bold, 'size_pt': round(mm / PT, 2),
                          'font_size_mm': round(mm, 3), 'cap_height_mm': round(CAP * mm, 3), 'width_factor': 1.0, 'colour': '#000000', 'uses': 0}
            if italic:
                have[name]['italic'] = True
            styles['texts'].append(have[name])
        out[size, bold, italic] = have[name]
    return out


class Schedule:
    """What `details.build` and `add_views.board_details` ask of a detail."""

    def __init__(self, data, parts):
        self.sheet, self.view, self.source, self.scale = SHEET, VIEW, SOURCE, float(VIEW_SCALE)
        self.name = 'Schedule of bearings'
        self.about = 'Schedule of bearings, from %s (in the place of #%s)' % (data['file'], SOURCE.split('/')[1])
        self.by, self.date = BY, DATE
        self.moves = {}
        self.parts = parts

    def elements(self):
        return self.parts


def bearing_schedule(styles):
    """The schedule in its box: one element of rules, then an element for every cell's text."""
    data = load()
    s = scale(data)
    style = text_styles(styles)
    wide, tall = data['size_pt']
    left, top = (BOX[0] + BOX[2]) / 2 - wide * s / 2, BOX[3]
    at = lambda x, y: (left + x * s, top - y * s)

    lines = []
    for way, a, b, where, thick in data['rules']:
        ends = [at(a, where), at(b, where)] if way == 'h' else [at(where, a), at(where, b)]
        lines.append({'layer': 'MK-LINES', 'style': WIDE if thick >= THICK_PT else THIN, 'closed': False, 'points': [rnd(p) for p in ends]})
    parts = [{'kind': 'Polyline', 'category': 'line', 'comment': 'Schedule of bearings: the rules of the table', 'lines': lines}]

    blocks = data['blocks']
    for n, b in enumerate(blocks):
        main = style[kind(b, b['lines'][0]['pieces'][0])]
        centre = b['align'] == 'centre'
        middle = at((b['cell'][0] + b['cell'][2]) / 2, 0)[0]
        texts, paragraphs = [], []
        for line in b['lines']:
            if line['pieces'][0].get('script'):
                raise SystemExit('a line of the schedule starts with a letter set low or high: %r' % line['pieces'][0]['text'])
            if centre and len(line['pieces']) != 1:
                raise SystemExit('a centred line of the schedule is in pieces: %r' % ''.join(p['text'] for p in line['pieces']))
            words, para = '', {}
            for p in line['pieces']:
                t = style[kind(b, p)]
                x, y = at(p['x'], p.get('base', line['base']))
                width = p['w'] * s
                if centre:
                    x = middle - width / 2
                one = {'layer': 'MK-TEXT', 'type': t['id'], 'text': p['text'], 'baseline_mm': rnd((x, y)), 'rotation_deg': 0.0,
                       'width_mm': round(width, 3), 'cap_top_left_mm': rnd((x, y + t['cap_height_mm']))}
                if centre:
                    one['centred'] = True
                texts.append(one)
                if p.get('script'):
                    para.setdefault(p['script'], []).append([len(words), len(p['text'])])
                words += p['text']
            paragraphs.append(dict([('text', words)], **dict(para, **({'italic': True} if main.get('italic') else {}))))
        first = b['lines'][0]
        head = at(min(l['pieces'][0]['x'] for l in b['lines']), first['base'])
        note = {'at_mm': rnd((middle if centre else head[0], head[1] + main['cap_height_mm'])), 'width_mm': 0, 'room_mm': 0}
        if centre:
            note['align'] = 'centre'
        if b['flow']:
            # free to wrap anew at the table's width, down to the text under it or the rule under all of it
            under = [o for o in blocks[n + 1:] if o['flow'] and o['cell'] == b['cell']]
            floor = under[0]['lines'][0]['base'] - under[0]['size'] * CAP if under else b['cell'][3]
            note['width_mm'] = round(left + wide * s - MARGIN - head[0], 3)
            note['room_mm'] = round((floor - first['base']) * s + main['cap_height_mm'], 3)
            if any('sub' in p or 'sup' in p for p in paragraphs):
                raise SystemExit('a footnote of the schedule has letters set low or high')
            paragraphs = [dict(paragraphs[0], text=' '.join(p['text'] for p in paragraphs))]
        note.update(type=main['id'], own_type=True, paragraphs=paragraphs)
        parts.append({'kind': 'Text', 'category': 'text', 'comment': ' '.join(p['text'] for p in paragraphs), 'texts': texts, 'notes': [note]})
    return Schedule(data, parts)
