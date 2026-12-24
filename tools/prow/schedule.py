"""The engineer's schedules on the drawings, each set out from the PDF it came as.

Two of them, and both came after the markups: on the markups each has its place kept, and the
schedule itself arrived later, a spreadsheet printed to PDF. `read_schedule.py` reads such a PDF
into a file here - the rules of the table and the text of every cell, as one table. `set_out`
puts it on its sheet, and `details.build` takes it in like a detail drawn again: the rules are
lines, every cell is an element.

  * The schedule of bearings, S-0011 (bearing_schedule.json). Its place is a crossed box with the
    words BEARING SCHEDULE pointing at it. The table is as tall as the box and stands in its
    middle, page under page, so its letters are a little smaller than on the PDF's A4 pages.
  * The schedule of pile reactions, S-0040 (pile_reactions.json). Its place was a pasted table of
    three rows with no figures in it, which details.py drew again until the schedule came (the
    pieces of that are still in the data, left out: details.pile_loads). The
    schedule is far more than those three rows - two tables, the key to the actions, the key to
    the axes, the notes. Its two pages stand side by side from the sheet's frame, under the
    plan, and its letters are those of the schedule of bearings: the smallest the drawings have
    (AK's own notes are that size), where the room the pasted table had would have made them a
    fifth smaller. So it is wider than that room, and the pile head detail beside it stands
    further right than its pasted picture (details.ASIDE).

For both:

  * `texts` has a cell's words piece by piece where the PDF has them - the letters set low or
    high as small pieces of their own - for the window, the DXF files and the list of texts.
  * `notes` says what Revit is to make of them: one note for the cell, a paragraph for each of
    its lines, the low and high letters as subscripts and superscripts of the note itself
    (`sub`, `sup`: where in the paragraph, and how many letters). Text no rules hold in - the
    footnotes, the notes, a table's title - is in the letters the PDF has it in. On the
    schedule of bearings it is one paragraph that wraps anew at the table's width, which is a
    twentieth more than its longest line. The notes of the pile reactions fill the width of
    their page to a hair (their longest line is wider than a note may be there): a paragraph
    that wraps anew could come out a line longer in Revit's letters and stand on the note under
    it, so there every line of the PDF stays a line, as in a cell (`wraps`).
  * Every note says which text style its letters have (`type`) and keeps to it (`own_type`),
    whatever text type is chosen for all notes: a table has no room for letters of another
    size, and a note with an opaque background would hide its rules.

Not drawn: the logo in the top left cell (a picture), the black band behind the column
headings and the grey shading of some rows (letters on a fill do not show on a drawing: the
headings are bold between their rules), and the spreadsheet's own page footer. The one other
picture, the key to the axes on the second page of the pile reactions, is drawn again
(`axes_key`): three arrows and their words, black like everything else on a drawing.

A new revision of a schedule: run read_schedule.py on its PDF, then add_views.py.
"""
import json
import math
import os

HERE = os.path.dirname(os.path.abspath(__file__))
PT = 25.4 / 72
BY = 'schedule'
THIN, WIDE = 'L2', 'L64'            # the line styles details.py draws a table with
THICK_PT = 1.1                      # a rule at least this thick on the PDF is one of the heavy ones
CAP = 0.716                         # the height of Arial's capitals, of its size
MARGIN = 1.5                        # what a wrapped note keeps clear of the table's edge, mm


class Place:
    """Where a schedule stands: its file here, its sheet and view, the markup that kept its place
    (`source`) with everything else that did (`place`: these are no longer drawn, for the reason
    `stood`), its room on the sheet (`box`: left, foot, right and top, mm) and how it takes it -
    page under page and as tall as the box; or the pages `beside` each other, `gap_pt` apart, in
    the middle of the box, with letters as high as another schedule's (`letters`: its own size
    in points, the other schedule, the size there). `drawn`: the pictures of the PDF that are
    drawn again, by their number in the file's `pictures`. `wraps`: text no rules hold in is one
    paragraph that wraps anew at the table's width; without it, it keeps the PDF's lines.
    `date`: when it was set out."""

    def __init__(self, **said):
        self.beside, self.gap_pt, self.letters, self.drawn, self.wraps = False, 0.0, None, {}, True
        self.__dict__.update(said)


def rnd(p):
    return [round(p[0], 3), round(p[1], 3)]


def load(place):
    with open(os.path.join(HERE, place.data), encoding='utf-8') as f:
        return json.load(f)


def parts_of(data, place):
    """What stands beside each other: (from, to) down the table. One part unless the pages do."""
    starts = data['pages'] if place.beside else [0.0]
    return list(zip(starts, starts[1:] + [data['size_pt'][1]]))


def across(data, place):
    """How wide a schedule is, in points: its pages beside each other where they are."""
    parts = len(parts_of(data, place))
    return parts * data['size_pt'][0] + (parts - 1) * place.gap_pt


def scale(data, place):
    """Millimetres on the sheet for a point of the PDF: the table as tall as its box, or with
    letters as high as the other schedule's."""
    box = place.box
    if place.letters:
        own, other, theirs = place.letters
        s = scale(load(other), other) * theirs / own
    else:
        s = (box[3] - box[1]) / data['size_pt'][1]
    if across(data, place) * s > box[2] - box[0] + 1e-6 or max(b - a for a, b in parts_of(data, place)) * s > box[3] - box[1] + 1e-6:
        raise SystemExit('the %s does not fit its room' % place.name.lower())
    return s


class Setting:
    """Where on the sheet a point of the table is."""

    def __init__(self, data, place):
        self.s = scale(data, place)
        self.wide, self.tall = data['size_pt']
        self.parts = parts_of(data, place)
        box = place.box
        self.pitch = self.wide + place.gap_pt if place.beside else 0.0
        self.left = (box[0] + box[2]) / 2 - across(data, place) * self.s / 2
        self.top = (box[1] + box[3]) / 2 + max(b - a for a, b in self.parts) * self.s / 2

    def part(self, y):
        """The part a height of the table is in; a height two parts share is the lower part's."""
        return max(k for k, (a, b) in enumerate(self.parts) if k == 0 or y >= a - 0.01)

    def at(self, x, y, k=None):
        if k is None:
            k = self.part(y)
        return (self.left + (x + k * self.pitch) * self.s, self.top - (y - self.parts[k][0]) * self.s)

    def right(self, k):
        """The right edge of a part."""
        return self.left + (self.wide + k * self.pitch) * self.s


def kind(block, piece):
    """What letters a piece is set in: their size on the PDF, bold, italic."""
    return piece.get('size', block['size']), bool(piece.get('bold')), bool(piece.get('italic'))


def text_styles(styles):
    """The text styles of the schedules' letters: for each schedule, kind -> style. The ones
    styles.json does not have are added to it, numbered on from its last (`details.build` asks
    first, so that they are there when the uses are counted); the schedules go in the order they
    came, so that the styles of the first keep their numbers."""
    have = {t['name']: t for t in styles['texts']}
    last = max(int(t['id'][1:]) for t in styles['texts'])
    out = {}
    for place in SCHEDULES:
        data = load(place)
        s = scale(data, place)
        kinds = {kind(b, p) for b in data['blocks'] for l in b['lines'] for p in l['pieces']}
        kinds |= {k for n in place.drawn for k in place.drawn[n].kinds}
        mine = out[place.name] = {}
        for size, bold, italic in sorted(kinds, key=lambda k: (-k[0], k[1], k[2])):
            mm = size * s
            name = 'MK Arial %s%.2f #000000' % ('Bold ' if bold else 'Italic ' if italic else '', mm)
            if name not in have:
                last += 1
                have[name] = {'id': 'T%d' % last, 'name': name, 'font': 'Arial', 'bold': bold, 'size_pt': round(mm / PT, 2),
                              'font_size_mm': round(mm, 3), 'cap_height_mm': round(CAP * mm, 3), 'width_factor': 1.0, 'colour': '#000000', 'uses': 0}
                if italic:
                    have[name]['italic'] = True
                styles['texts'].append(have[name])
            mine[size, bold, italic] = have[name]
    return out


class Schedule:
    """What `details.build` and `add_views.board_details` ask of a detail."""

    def __init__(self, place, data, parts):
        self.sheet, self.view, self.source, self.scale = place.sheet, place.view, place.source, float(place.view_scale)
        self.name = place.name
        self.about = '%s, from %s (in the place of #%s)' % (place.name, data['file'], place.source.split('/')[1])
        self.by, self.date = BY, place.date
        self.moves = {}
        self.parts = parts

    def elements(self):
        return self.parts


def rules(data, place, to):
    """The rules of the table as lines. Where two pages that stand beside each other met in the
    one table, the rule between them is the foot of the one and the top of the other again, each
    as thick as the PDF has it."""
    style = lambda thick: WIDE if thick >= THICK_PT else THIN
    lines = []
    line = lambda thick, a, b: lines.append({'layer': 'MK-LINES', 'style': style(thick), 'closed': False, 'points': [rnd(a), rnd(b)]})
    for way, a, b, where, thick in data['rules']:
        if way == 'h':
            k = to.part(where)
            if k and abs(where - to.parts[k][0]) <= 0.01:
                foot, top = data['edges'][k - 1]
                line(foot, to.at(a, where, k - 1), to.at(b, where, k - 1))
                thick = top
            line(thick, to.at(a, where, k), to.at(b, where, k))
        else:
            for k, (start, end) in enumerate(to.parts):
                lo, hi = max(a, start), min(b, end)
                if hi - lo > 0.01:
                    line(thick, to.at(where, lo, k), to.at(where, hi, k))
    return lines


def set_out(place, styles):
    """A schedule in its place: one element of rules, then an element for every cell's text, then
    the pictures that are drawn again."""
    data = load(place)
    to = Setting(data, place)
    s = to.s
    style = text_styles(styles)[place.name]
    parts = [{'kind': 'Polyline', 'category': 'line', 'comment': '%s: the rules of the table' % place.name, 'lines': rules(data, place, to)}]

    blocks = data['blocks']
    for n, b in enumerate(blocks):
        k = to.part((b['cell'][1] + b['cell'][3]) / 2)
        at = lambda x, y: to.at(x, y, k)
        main = style[kind(b, b['lines'][0]['pieces'][0])]
        centre = b['align'] == 'centre'
        middle = at((b['cell'][0] + b['cell'][2]) / 2, 0)[0]
        texts, paragraphs = [], []
        for line in b['lines']:
            if line['pieces'][0].get('script'):
                raise SystemExit('a line of the %s starts with a letter set low or high: %r' % (place.name.lower(), line['pieces'][0]['text']))
            # a centred line in pieces (a letter set low in it) is centred as a whole
            start, end = line['pieces'][0]['x'], line['pieces'][-1]['x'] + line['pieces'][-1]['w']
            words, para = '', {}
            for p in line['pieces']:
                t = style[kind(b, p)]
                x, y = at(p['x'], p.get('base', line['base']))
                width = p['w'] * s
                if centre:
                    x = middle - width / 2 if len(line['pieces']) == 1 else middle + (p['x'] - (start + end) / 2) * s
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
        if b['flow'] and place.wraps:
            # free to wrap anew at the table's width, down to the text under it or the rule under all of it
            under = [o for o in blocks[n + 1:] if o['flow'] and o['cell'] == b['cell']]
            floor = under[0]['lines'][0]['base'] - under[0]['size'] * CAP if under else b['cell'][3]
            note['width_mm'] = round(to.right(k) - MARGIN - head[0], 3)
            note['room_mm'] = round((floor - first['base']) * s + main['cap_height_mm'], 3)
            if any('sub' in p or 'sup' in p for p in paragraphs):
                raise SystemExit('a footnote of the %s has letters set low or high' % place.name.lower())
            paragraphs = [dict(paragraphs[0], text=' '.join(p['text'] for p in paragraphs))]
        note.update(type=main['id'], own_type=True, paragraphs=paragraphs)
        parts.append({'kind': 'Text', 'category': 'text', 'comment': ' '.join(p['text'] for p in paragraphs), 'texts': texts, 'notes': [note]})

    if sorted(place.drawn) != list(range(len(data['pictures']))):
        raise SystemExit('the %s has %d pictures below its head, and %d of them are drawn again' % (place.name.lower(), len(data['pictures']), len(place.drawn)))
    for n, box in enumerate(data['pictures']):
        k = to.part((box[1] + box[3]) / 2)
        parts += place.drawn[n](box, lambda x, y: to.at(box[0] + x, box[1] + y, k), s, style)
    return Schedule(place, data, parts)


# ================================================================ the key to the axes
# Arial's widths, in thousandths of its size, of the letters the key is written in (the bold
# capitals of the axes; the rest is details.ARIAL)
BOLD = {'X': 667, 'Y': 667, 'Z': 611}


def axes_key(box, at, s, style):
    """The picture on the second page of the pile reactions, drawn again: the three axes the
    forces and moments are given about, as arrows from one point, and their words. Places are
    points of the PDF from the picture's top left corner, as measured on it; the picture's
    colours (green, red, blue) are not a drawing's, and its letters are Arial here like the
    rest of the schedule."""
    from details import ARIAL
    if abs(box[2] - box[0] - 194.16) > 0.5 or abs(box[3] - box[1] - 84.0) > 0.5:
        raise SystemExit('the picture of the pile reactions is not the key to the axes that is drawn again: %g x %g pt'
                         % (round(box[2] - box[0], 2), round(box[3] - box[1], 2)))
    origin = (101.1, 64.45)
    tips = (('Z', (101.1, 17.7)), ('X', (163.1, 64.45)), ('Y', (129.3, 43.9)))
    head, half, dot = 6.0, 2.95, 1.98
    lines, fills = [], []
    for _, tip in tips:
        length = math.hypot(tip[0] - origin[0], tip[1] - origin[1])
        u = ((tip[0] - origin[0]) / length, (tip[1] - origin[1]) / length)
        back = (tip[0] - head * u[0], tip[1] - head * u[1])
        lines.append({'layer': 'MK-LINES', 'style': WIDE, 'closed': False, 'points': [rnd(at(*origin)), rnd(at(*back))]})
        fills.append({'layer': 'MK-LINES', 'colour': '#000000', 'loops': [[
            rnd(at(*tip)), rnd(at(back[0] - half * u[1], back[1] + half * u[0])), rnd(at(back[0] + half * u[1], back[1] - half * u[0]))]]})
    fills.append({'layer': 'MK-LINES', 'colour': '#000000', 'loops': [[
        rnd(at(origin[0] + dot * math.cos(math.radians(a)), origin[1] + dot * math.sin(math.radians(a)))) for a in range(0, 360, 30)]]})
    parts = [{'kind': 'Polyline', 'category': 'line', 'comment': 'Key to the axes: X longitudinal, Y transverse, Z vertical', 'lines': lines, 'fills': fills}]

    letters, words = style[axes_key.kinds[0]], style[axes_key.kinds[1]]

    def label(text, t, x, base, hold='left'):
        """One label: `x` is where it starts, ends (`right`) or has its middle (`centre`)."""
        widths = BOLD if t['bold'] else ARIAL
        width = sum(widths[ch] for ch in text) / 1000.0 * t['font_size_mm']
        px, py = at(x, base)
        left = px - (width if hold == 'right' else width / 2 if hold == 'centre' else 0.0)
        one = {'layer': 'MK-TEXT', 'type': t['id'], 'text': text, 'baseline_mm': rnd((left, py)), 'rotation_deg': 0.0,
               'width_mm': round(width, 3), 'cap_top_left_mm': rnd((left, py + t['cap_height_mm']))}
        note = {'at_mm': rnd((px if hold == 'centre' else left, py + t['cap_height_mm'])), 'width_mm': 0, 'room_mm': 0}
        if hold == 'centre':
            one['centred'] = True
            note['align'] = 'centre'
        note.update(type=t['id'], own_type=True, paragraphs=[{'text': text}])
        parts.append({'kind': 'Text', 'category': 'text', 'comment': text, 'texts': [one], 'notes': [note]})

    # the capitals keep the middle of their height where the picture has it
    rise = letters['cap_height_mm'] / s / 2
    label('Z', letters, 100.94, 8.0 + rise, 'centre')
    label('vertical', words, 93.98, 27.68, 'right')
    label('+ve = compression', words, 93.98, 39.5, 'right')
    label('-ve = tension (uplift)', words, 93.98, 49.7, 'right')
    label('Y', letters, 132.14, 37.34 + rise)
    label('transverse', words, 142.34, 40.64)
    label('X', letters, 167.66, 63.5 + rise)
    label('longitudinal', words, 132.98, 77.96, 'centre')
    return parts


# the letters the key is written in: the capitals of the axes like the schedule's heading, the
# words like its notes, upright
axes_key.kinds = ((12.96, True, False), (8.4, False, False))


# ================================================================ the schedules
BEARINGS = Place(
    name='Schedule of bearings', data='bearing_schedule.json', sheet='S-0011', view='S-0011-V6', source='S-0011/99', view_scale=20,
    date='2026-12-22 12:00',
    box=(53.809, 135.59, 248.049, 532.79),          # the engineer's crossed box
    place=('S-0011/99', 'S-0011/100', 'S-0011/101', 'S-0011/102'),      # the box, its two diagonals and the words pointing at it
    stood='Kept the place of the schedule of bearings, which stands here now')
PILES = Place(
    name='Schedule of pile reactions', data='pile_reactions.json', sheet='S-0040', view='S-0040-V4', source='S-0040/62', view_scale=20,
    date='2026-12-24 12:00',
    box=(23.0, 23.0, 312.0, 180.0),                 # between the sheet's frame, the plan above and the pile head detail, which made room
    beside=True, gap_pt=10.0, letters=(9.12, BEARINGS, 7.44), drawn={0: axes_key}, wraps=False,
    place=('S-0040/62',),                           # the pasted table
    stood='Kept the place of the schedule of pile reactions, which stands here now')
# in the order they came: the text styles and the elements of the first keep their numbers
SCHEDULES = (BEARINGS, PILES)


def bearing_schedule(styles):
    return set_out(BEARINGS, styles)


def pile_reactions(styles):
    return set_out(PILES, styles)
