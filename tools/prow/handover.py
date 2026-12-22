"""The hand-over page of the PRoW dashboard as data, for the PRoW Bridge window.

The browser page carried "Handover and checks" as HTML. The window draws the same page from
blocks: headings, paragraphs, boxes of name and value, tables and the list of checks. Text is
kept as runs, so what was bold or lowered stays so.

    {"t": "h", "text": "…"}                          a heading
    {"t": "p", "runs": [Run]}                        a paragraph under a heading
    {"t": "note", "runs": [Run]}                     small print
    {"t": "boxes", "boxes": [Box]}                   boxes side by side
    {"t": "table", "head": ["…"], "rows": [["…"]]}   a table
    {"t": "register"}                                the drawing register (the window fills it in)
    {"t": "hatches"}                                 the hatch patterns (the window draws them)
    {"t": "checks", "items": [{"title": "…", "runs": [Run]}]}

    Box: {"title": "…", "rows": [{"name": "…", "runs": [Run]}], "notes": [[Run]]}
    Run: {"s": "text", "b": true?, "sub": true?}
"""
import html.parser
import re

SECTION = re.compile(r'<section id="v-info"[^>]*>(.*?)</section>', re.S)
VOID = {'br', 'img', 'input', 'hr', 'meta', 'link'}


class Node:
    def __init__(self, tag, attrs):
        self.tag, self.attrs, self.kids = tag, dict(attrs), []

    def cls(self):
        return (self.attrs.get('class') or '').split()

    def all(self, tag):
        for k in self.kids:
            if isinstance(k, Node):
                if k.tag == tag:
                    yield k
                yield from k.all(tag)

    def first(self, tag):
        return next(self.all(tag), None)


class Reader(html.parser.HTMLParser):
    def __init__(self):
        super().__init__(convert_charrefs=True)
        self.root = Node('root', [])
        self.open = [self.root]

    def handle_starttag(self, tag, attrs):
        n = Node(tag, attrs)
        self.open[-1].kids.append(n)
        if tag not in VOID:
            self.open.append(n)

    def handle_endtag(self, tag):
        if tag in VOID:
            return
        if self.open[-1].tag != tag:
            raise SystemExit('index.html: the hand-over page closes <%s> inside <%s>' % (tag, self.open[-1].tag))
        self.open.pop()

    def handle_data(self, data):
        self.open[-1].kids.append(data)


def runs(node):
    """The text of a node as runs, white space brought down to single spaces."""
    out = []

    def walk(n, bold, sub):
        for k in n.kids:
            if isinstance(k, str):
                s = re.sub(r'\s+', ' ', k)
                if not s:
                    continue
                r = {'s': s}
                if bold:
                    r['b'] = True
                if sub:
                    r['sub'] = True
                if out and {x: v for x, v in out[-1].items() if x != 's'} == {x: v for x, v in r.items() if x != 's'}:
                    out[-1]['s'] += s
                else:
                    out.append(r)
            elif k.tag == 'br':
                out.append({'s': '\n'})
            else:
                walk(k, bold or k.tag in ('b', 'strong'), sub or k.tag == 'sub')

    walk(node, False, False)
    for r in out:
        r['s'] = re.sub(r' {2,}', ' ', r['s'])
    if out:
        out[0]['s'] = out[0]['s'].lstrip()
        out[-1]['s'] = out[-1]['s'].rstrip()
    return [r for r in out if r['s']]


def text(node):
    return ''.join(r['s'] for r in runs(node))


def box(node):
    b = {'title': '', 'rows': [], 'notes': []}
    for k in node.kids:
        if not isinstance(k, Node):
            continue
        if k.tag == 'h3':
            b['title'] = text(k)
        elif k.tag == 'dl':
            name = None
            for x in k.kids:
                if not isinstance(x, Node):
                    continue
                if x.tag == 'dt':
                    name = text(x)
                elif x.tag == 'dd':
                    b['rows'].append({'name': name or '', 'runs': runs(x)})
                    name = None
        elif k.tag == 'p':
            b['notes'].append(runs(k))
        elif k.tag == 'div' and ({'btns', 'msg'} & set(k.cls())):
            continue
        else:
            raise SystemExit('index.html: a hand-over box holds <%s>' % k.tag)
    return b


def build(page, bridge_checks, edits):
    """The blocks of the page. `edits(blocks)` puts right what is no longer so."""
    m = SECTION.search(page)
    if not m:
        raise SystemExit('index.html: the hand-over page (v-info) was not found')
    rd = Reader()
    rd.feed(m.group(1))
    if len(rd.open) != 1:
        raise SystemExit('index.html: the hand-over page leaves <%s> open' % rd.open[-1].tag)
    blocks, hatches = [], False
    for k in rd.root.kids:
        if isinstance(k, str):
            if k.strip():
                raise SystemExit('index.html: loose text on the hand-over page: ' + k.strip()[:40])
            continue
        if k.tag == 'h2':
            hatches = text(k).startswith('Hatch patterns')
            if hatches:
                blocks.append({'t': 'h', 'text': text(k)})
                blocks.append({'t': 'hatches'})
            else:
                blocks.append({'t': 'h', 'text': text(k)})
        elif hatches:
            continue                    # the window says in its own words how the patterns get into the model
        elif k.tag == 'p':
            blocks.append({'t': 'note' if 'note' in k.cls() else 'p', 'runs': runs(k)})
        elif k.tag == 'div' and 'grid2' in k.cls():
            blocks.append({'t': 'boxes', 'boxes': [box(x) for x in k.kids if isinstance(x, Node)]})
        elif k.tag == 'div' and 'box' in k.cls():
            blocks.append({'t': 'boxes', 'boxes': [box(k)]})
        elif k.tag == 'div' and 'scroll' in k.cls():
            table = k.first('table')
            head = [text(th) for th in table.all('th')]
            if table.attrs.get('id') == 'reg':
                blocks.append({'t': 'register', 'head': head})
            elif table.attrs.get('id') == 'bchk':
                blocks.append({'t': 'table', 'head': head,
                               'rows': [[c['panel'], c['what'], c['sketch'], c['model'], c['result']] for c in bridge_checks]})
            else:
                raise SystemExit('index.html: a table of the hand-over page is not known: %s' % table.attrs.get('id'))
        elif k.tag == 'ol' and 'checks' in k.cls():
            items = []
            for li in k.all('li'):
                b = li.first('b')
                title = text(b)
                li.kids.remove(b)
                items.append({'title': title, 'runs': runs(li)})
            blocks.append({'t': 'checks', 'items': items})
        else:
            raise SystemExit('index.html: the hand-over page holds <%s class="%s">' % (k.tag, ' '.join(k.cls())))
    edits(blocks)
    return {'blocks': blocks}
