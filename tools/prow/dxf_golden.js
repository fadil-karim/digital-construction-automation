// Makes the files tests/DCAutomate.Tests/ProwDxfTests.cs checks the exports against:
// what the PRoW browser page, as v1.9 shipped it, saves for a list of cases.
//
// Up to v1.9 the DXF files and the list of texts were written by that page, in the browser.
// From v1.10 the PRoW Bridge window writes them (src/DCAutomate.Core/Lib/ProwDxf.cs), and they
// have to be the same files, byte for byte. This script opens the page in Chromium and runs
// the page's own functions - buildDXF, exportOpts, fname, the handlers of its export buttons
// and of its list of views - so nothing here is a second copy of the export: the page is
// asked, and what it answers is written down.
//
// 1. Write the page as v1.9 shipped it into a folder of its own (it is no longer part of
//    DCAutomate; the generator still makes it from the PRoW markups hand-over folder):
//
//        python3 -I tools/prow/add_views.py <PRoW-markups-for-Revit folder> content/prow --page <page folder>
//
// 2. Run this script from the repository's root (Node with Playwright and its Chromium;
//    about half a minute):
//
//        node tools/prow/dxf_golden.js <page folder> [--keep <folder>]
//
// It writes, under tests/DCAutomate.Tests/Golden:
//
//    prow-exports.json   per case what was set, the options the page worked out, the file
//                        name it gives, and the SHA-256, length and entity count of the DXF;
//                        the same for the list of texts; the page's labels; where its base
//                        point snaps; and how the browser writes, reads and calculates lists
//                        of numbers (some listed, many more as one SHA-256 per list)
//    prow/S-9001.json    the made-up sheet of ODD below, as the tests read it
//    prow/*.dxf, *.csv   the few small files named in WHOLE, whole, so that a difference can
//                        be read and not only counted
//
// With --keep every file the page made is also written into that folder, to compare by hand
// (the tests read it when PROW_GOLDEN_KEEP names it); keep that folder out of the repository.
//
// The cases are in CASES, ALL_SHEETS, TEXTLISTS and SNAPS below. A case says what somebody would have set on the
// page (a view picked, an area dragged, layers switched, markups ticked off or on); the page's
// state is set to that through its own functions and handlers, never by rewriting the page.
//
// Sheet S-9001 does not exist: it is made up here (ODD) of everything the real sheets do not
// hold - odd numbers, odd text, patterns without lines of their own, colours that are none -
// so that those corners of the export are held to the page as well. It is handed to the page
// as one more sheet of data; the page itself stays as it is.
//
// The numbers at the end pin the browser the page ran in: Chromium rounds an angle
// (Math.atan2) exactly and sums a length (Math.hypot) the way V8 does. Another engine may
// answer a last digit differently there; if that list ever differs after a new run while
// the files do not, it is the engine that changed, not the export.
'use strict';
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');
const zlib = require('zlib');
const { pathToFileURL } = require('url');
const { chromium } = require('playwright');

const args = process.argv.slice(2);
const keepAt = args.indexOf('--keep');
const KEEP = keepAt >= 0 ? path.resolve(args[keepAt + 1]) : null;
if (keepAt >= 0) args.splice(keepAt, 2);
if (args.length !== 1) {
  console.error('usage: node tools/prow/dxf_golden.js <page folder> [--keep <folder>]');
  process.exit(2);
}
const PAGE_DIR = path.resolve(args[0]);
const INDEX = path.join(PAGE_DIR, 'index.html');
if (!fs.existsSync(INDEX)) { console.error('no index.html in ' + PAGE_DIR); process.exit(2); }
const ROOT = path.resolve(__dirname, '..', '..');
const GOLDEN = path.join(ROOT, 'tests', 'DCAutomate.Tests', 'Golden');
const WHOLE_DIR = path.join(GOLDEN, 'prow');

const SHEETS = ['S-0010', 'S-0011', 'S-0015', 'S-0020', 'S-0021', 'S-0030', 'S-0031', 'S-0032', 'S-0033', 'S-0040'];
const LAYERS = ['MK-TEXT', 'MK-TEXTBOX', 'MK-DIM', 'MK-DIMTEXT', 'MK-LINES', 'MK-SHAPES', 'MK-HATCH', 'MK-BRIDGE', 'MK-SKETCH', 'MK-INK', 'MK-SNAPSHOT'];
const DEFAULT_OFF = ['MK-SKETCH', 'MK-SNAPSHOT'];

// ---------------------------------------------------------------- the made-up sheet

const ODD_ID = 'S-9001';
const ODD = (() => {
  const LN = 'MK-LINES', SH = 'MK-SHAPES', HA = 'MK-HATCH', TX = 'MK-TEXT';
  const recs = [{ type: 'sheet', id: ODD_ID, file: 'made-up.pdf', number: 'TEST-PR-BD-DR-S-9001', title: 'Made up for the tests', status: 'new',
    w: 1000.5, h: 700.25, pxpt: 1, clean: 'img/none.png', marked: 'img/none.png', thumb: 'img/none.png', n: 0, scale: null }];
  const line = (d, s, more) => Object.assign({ d, s, f: null, w: 0.5, l: LN }, more);
  const box = (x, y) => `M${x} ${y}L${x + 50} ${y}L${x + 50} ${y + 40}L${x} ${y + 40}Z`;
  // hatch patterns
  recs.push(
    // no lines of their own: the page takes one of the template's by the name
    { type: 'pattern', id: 'p-conc', name: 'Concrete, in situ', x: 0, y: 0, w: 37.5, h: 21.25, bg: '#e5e5e5', m: null, g: [{ d: 'M0 0L5 5', s: '#808080', f: null, w: 0.2 }] },
    { type: 'pattern', id: 'p-insul', name: 'insulation quilt', x: 0, y: 0, w: 12, h: 9.525, bg: '#ffffff', m: null,
      g: [{ d: 'M0 0L5 5', s: '#ffffff', f: null, w: 0.2 }, { d: 'M0 0L1 1', s: null, f: '#ff0000', w: 0 }] },
    { type: 'pattern', id: 'p-plain', name: null, x: 0, y: 0, w: 9, h: 9, bg: null, m: null, g: [] },
    { type: 'pattern', id: 'p-dotless', name: '\u0131n\u017ful wool', x: 0, y: 0, w: 7.5, h: 19.05, bg: null, m: null, g: [{ d: 'M0 0L5 5', s: '#226622', f: null, w: 0.2 }] },
    { type: 'pattern', id: 'p-sharp', name: 'con\u00df and \ufb01nsul', x: 0, y: 0, w: 4.4901, h: 3.3, bg: '#fafafa', m: null, g: [{ d: 'M0 0L5 5', s: '#662222', f: null, w: 0.2 }] },
    // lines of their own
    { type: 'pattern', id: 'p-lines', name: 'Lines of its own', x: 0, y: 0, w: 10, h: 10, bg: '#cccccc', m: [1, 0, 0, 1, 12.5, 33.25],
      g: [{ d: 'M0 0L10 10', s: '#ffffff', f: null, w: 0.2 }, { d: 'M0 10L10 0', s: '#3366cc', f: null, w: 0.2 }],
      dxf: { name: 'MK-TEST-LINES', lines: [[45, 0, 0, 0, 3.175, []], [135.5, 1.25, -2.5, 1.0607, 1.0607, [2.5, -1.25, 0, -1.25]]] } },
    { type: 'pattern', id: 'p-odd', name: 'Odd', x: 0, y: 0, w: 10, h: 10, bg: '#ff00ff', m: null, g: [{ d: 'M0 0L1 1', s: '#112233', f: null, w: 0.1 }],
      dxf: { name: 'MK-TEST-ODD', scale: 0, angle: 33.5, lines: [[0, 0, 0, 0, 1, [1e-7, -1e21]], [90.00005, 0.00005, -0.00005, 0.00001, 2, []]] } },
    // one id twice: the page goes by the second
    { type: 'pattern', id: 'p-twice', name: 'first of two', x: 0, y: 0, w: 10, h: 10, bg: null, m: null, g: [{ d: 'M0 0L1 1', s: '#aa0000', f: null, w: 0.1 }],
      dxf: { name: 'MK-TEST-FIRST', scale: 2, angle: 0, lines: [[0, 0, 0, 0, 1, []]] } },
    { type: 'pattern', id: 'p-twice', name: 'second of two', x: 0, y: 0, w: 10, h: 10, bg: null, m: [2, 0, 0, 2, 999.999, 0.001], g: [{ d: 'M0 0L1 1', s: '#00aa00', f: null, w: 0.1 }],
      dxf: { name: 'MK-TEST-SECOND', scale: 0.5, angle: 90, lines: [[0, 0, 0, 0, 2, [1, -1]]] } },
  );
  // views: every way a view can be short of a scale or a base point
  recs.push(
    { type: 'view', id: 'S-9001-V1', title: 'With everything', note: 'Made up.', frame: 'made up', kind: 'section', rect: [0, 0, 500, 700.25], base: [100.125, 650.5], scale: 25 },
    { type: 'view', id: 'S-9001-V2', title: 'A scale below one', note: '', rect: [400, 200, 1000.5, 700.25], base: null, scale: 0.5 },
    { type: 'view', id: 'S-9001-V3', title: 'A base point and no scale', note: '', rect: [0, 330, 420, 700.25], base: [10, 20], scale: null },
    { type: 'view', id: 'ODD-VIEW', title: 'A name of its own', note: '', rect: [410.004, 0, 1000.5, 205.5], base: [420, 200], scale: 12.345 },
    { type: 'view', id: 'S-9001-V5', title: 'One to one, from a base point', note: '', rect: [0, 0, 1000.5, 700.25], base: [500.25, 350.125], scale: 1 },
    { type: 'view', id: 'S-9001-V6', title: 'A big scale', note: '', rect: [0, 0, 420, 335], base: [0, 0], scale: 1234567.891 },
    { type: 'view', id: 'S-9001-V7', title: 'A scale below nothing', note: '', rect: [0, 0, 300, 300], base: [-50.5, 800], scale: -5 },
  );
  const items = [];
  const add = fields => { const i = items.length; items.push(Object.assign({ type: 'item', i, nm: 'ODD-' + String(i).padStart(3, '0'), k: 'Made up', cat: 'shape', lay: SH,
    ex: null, sup: null, bb: [0, 0, 10, 10], au: 'tester', dt: null, g: [], tx: [] }, fields)); };
  const text = (s, x, y, more) => Object.assign({ s, x, y, dx: 1, dy: 0, z: 10, f: 'sans', fn: 'Arial', c: '#000000', w: 0, wf: 1, l: TX }, more);

  // 0  line widths and opacity
  add({ k: 'Line weights', cat: 'line', lay: LN, bb: [10, 10, 210, 127], dt: '2026-12-20 22:56', g: [
    line('M10 10L210 10', '#ff0000', { w: 0.01 }), line('M10 20L210 20', '#ff0000', { w: 0.1 }), line('M10 30L210 30', '#00ff00', { w: 0.25 }),
    line('M10 40L210 40', '#0000ff'), line('M10 50L210 50', '#ffff00', { w: 1 }), line('M10 60L210 60', '#00ffff', { w: 2.5 }),
    line('M10 70L210 70', '#ff00ff', { w: 5.98 }), line('M10 80L210 80', '#808080', { w: 6 }), line('M10 90L210 90', '#c0c0c0', { w: 100 }),
    line('M10 100L210 100', '#123456', { w: 0 }), line('M10 110L210 110', '#000000', { w: null }),
    line('M10 120L210 120', '#7f7f7f', { w: 0.3, so: 0.5 }), line('M10 121L210 121', '#7f7f7f', { w: 0.3, so: 1.7 }),
    line('M10 122L210 122', '#7f7f7f', { w: 0.3, so: -3 }), line('M10 123L210 123', '#7f7f7f', { w: 0.3, so: 0 }),
    line('M10 124L210 124', '#7f7f7f', { w: 0.3, so: 0.498 }), line('M10 125L210 125', '#7f7f7f', { w: 0.3, so: 0.1 }),
    line('M10 126L210 126', '#7f7f7f', { w: 0.3, so: 1 }), line('M10 127L210 127', '#7f7f7f', { w: 0.3, so: null }),
  ] });
  // 1  dashes
  add({ k: 'Dashes', cat: 'line', lay: LN, bb: [10, 130, 210, 196], g: [
    line('M10 130L210 130', '#ff0000', { da: [3, 3] }), line('M10 140L210 140', '#ff0000', { da: [4, 3, 16, 3] }),
    line('M10 150L210 150', '#ff0000', { da: [2.5, 1] }), line('M10 160L210 160', '#ff0000', { da: [] }),
    line('M10 170L210 170', '#ff0000', { da: [1, 2] }), line('M10 180L210 180', '#ff0000', { da: [8, 4, 4, 4], so: 0.25 }),
    line('M10 190L110 190L210 195', '#ff0000', { da: [6, 3] }), line('M10 195L210 195', '#ff0000', { da: [1e21, 1e-7] }),
    line('M10 196L210 196', '#ff0000', { da: [null, 2] }), line('M10 197L210 197', '#ffffff', { da: [3, 3] }),
  ] });
  // 2  circles and ellipses
  add({ k: 'Ellipses', bb: [230, 10, 400, 120], g: [
    line('M240 30L260 30', '#ff0000', { l: SH, e: [250, 30, 10, 10] }),
    line('M270 30L290 30', '#ff0000', { l: SH, e: [280, 30, 10, 10.04] }),            // near enough a circle
    line('M300 30L320 30', '#ff0000', { l: SH, e: [310, 30, 10, 10.06] }),            // not near enough
    line('M330 30L350 30', '#ff0000', { l: SH, e: [340, 30, 20, 5] }),
    line('M360 30L380 30', '#ff0000', { l: SH, e: [370, 30, 5, 20] }),
    line('M240 80L260 80', '#ff0000', { l: SH, e: [250, 80, 0, 0] }),                 // nothing at all
    line('M270 80L290 80', '#ff0000', { l: SH, e: [280, 80, 10, 10], da: [3, 3], so: 0.4 }),
    { d: 'M300 70L320 70L320 90L300 90Z', s: '#0000ff', f: '#00ff00', w: 0.5, l: SH, e: [310, 80, 10, 10], fo: 0.3 },
    line('M330 80L350 80', '#ff0000', { l: SH, e: [340, 80, 10, 10.05] }),
    line('M360 80L380 80', '#ff0000', { l: SH, e: [370, 80, -10, -10] }),
    line('M390 80L400 80', '#ff0000', { l: SH, e: [395, 80, 3.3333, 3.3333] }),
    line('M390 30L400 30', '#ff0000', { l: SH, e: [] }),                              // an ellipse without numbers
  ] });
  // 3  runs of points
  add({ k: 'Subpaths', cat: 'line', lay: LN, bb: [-1, -1, 830, 200], g: [
    line('M420 10', '#ff0000'),                                                        // one point: nothing
    line('M420 20L500 20Z', '#ff0000'),                                                // two points, closed
    line('M420 30L500 30L500 60L420.01 30.01', '#ff0000'),                             // ends where it began: closed, the last point dropped
    line('M420 70L500 70L500 100L420.02 70', '#ff0000'),                               // 0.02 away: stays open
    line('M420 110L500 110M420 120L500 120L460 140Z M520 110L530 110', '#ff0000'),     // several runs
    line('M520 10C530 0 540 0 550 10', '#ff0000'),                                     // a short curve
    line('M520 40C620 -60 720 140 820 40', '#ff0000'),                                 // a long one
    line('M520 80C520 80 520 80 520 80', '#ff0000'),                                   // one of no length
    line('M560 20C560 22 562 22 562.5 20.25', '#ff0000'),
    line('M5.5e2 1.2E+2L5.6e2,1.3e2 L-.5-.25L+7 8', '#ff0000'),                        // exponents, commas, signs run together
    line('M600 150L610', '#ff0000'),                                                   // a number missing
    line('m600 160l610 170', '#ff0000'),                                               // lower case: no commands at all
    line('', '#ff0000'),
    line('M600 170 610 180 620 170L630 180 640 170', '#ff0000'),                       // more numbers than a command takes
    line('Z M640 150L650 160Z', '#ff0000'),                                            // closed before it began
    line('M1e21 1e21L-1e21 1e-7', '#ff0000'),
    line('M660 150L660.00004 150.00005L660.00005 150.00015', '#ff0000'),
    line('M700 1e L710 1e1.5 --720 1.2.3', '#ff0000'),                                 // what the page's number pattern makes of this
    line('M700 190L700.01 190.01', '#ff0000'),                                         // two points within 0.02 of each other: a line all the same
    line('M760 190L770 190L770 195L760.012 190.016', '#0000ff'),                       // 0.02 away, as near as numbers get
    line('M780 150C790 150 800', '#ff0000'),                                           // a curve short of numbers: no points
    line('M800 150L-0 -0L0 0', '#ff0000'),                                             // minus nothing
    line('M720 190L730 190L730 195L720.0141 190.0141', '#0000ff'),                     // just under 0.02 away: closed
    line('M740 190L750 190L750 195L740.0142 190.0142', '#0000ff'),                     // just over
  ] });
  // 4  fills and colours
  add({ k: 'Fills', bb: [10, 210, 400, 330], g: [
    { d: box(10, 210), s: null, f: '#ff8800', w: 0, l: HA },
    { d: box(70, 210), s: '#000000', f: '#ffffff', w: 0.5, l: HA },                    // a white fill: the line only
    { d: box(130, 210), s: '#ffffff', f: '#0088ff', w: 0.5, l: HA, fo: 0.6 },          // a white line: the fill only
    { d: box(190, 210), s: '#fafafa', f: '#fbfcfd', w: 0.5, l: HA },                   // both white enough: nothing
    { d: box(250, 210), s: '#f9fafa', f: '#fafaf9', w: 0.5, l: HA },                   // just not white
    { d: box(310, 210), s: '#FFF', f: '#ABCDEF', w: 0.5, l: HA },                      // short, and in capitals
    { d: box(10, 260), s: 'red', f: '#zzzzzz', w: 0.5, l: HA },                        // no colours at all
    { d: box(70, 260), s: '', f: '', w: 0.5, l: HA },                                  // empty ones: nothing
    { d: 'M130 260L180 260M190 260L200 270', s: null, f: '#00aa00', w: 0, l: HA },     // a fill without a loop: nothing
    { d: 'M190 260L240 260L240 300L190 300ZM200 270L230 270L230 290L200 290Z', s: '#333333', f: '#00aa00', w: 0.25, l: HA, fr: 'evenodd', fo: 1 },
    { d: 'M250 260L300 260L300 300Z', s: '#333333', f: '#00aa00', w: 0.25, l: HA, fo: 0 },
    { d: 'M310 260L360 260L360 300Z', s: '#1000000', f: '#12345', w: 0.25, l: HA },    // seven digits and five
    { d: 'M370 260L390 260L390 300Z', s: '#fffffffff', f: '#f00000000', w: 0.25, l: HA },   // more than thirty-two bits
    { d: 'M370 210L390 210L390 250Z', s: '#00FF00', f: '#-1', w: 0.25, l: HA, fo: 0.3333 },
  ] });
  // 5  hatch patterns
  add({ k: 'Hatches', cat: 'region', lay: HA, bb: [420, 210, 990, 330], g: [
    { d: box(420, 210), s: '#444444', f: null, w: 0.25, l: HA, pf: 'p-conc', fo: 0.8 },
    { d: box(480, 210), s: null, f: null, w: 0, l: HA, pf: 'p-insul' },                // no line with a colour, in the pattern or on the path
    { d: box(540, 210), s: '#aa5500', f: null, w: 0.25, l: HA, pf: 'p-plain' },
    { d: box(600, 210), s: '#444444', f: '#ffffff', w: 0.25, l: HA, pf: 'p-lines', rl: 'MK-REGION-TEST' },
    { d: box(660, 210), s: '#444444', f: null, w: 0.25, l: HA, pf: 'p-odd', rl: 'MK-REGION-OTHER', fo: 0.5 },
    { d: box(720, 210), s: '#444444', f: '#00ff00', w: 0.25, l: HA, pf: 'p-nowhere' }, // no such pattern: the line only
    { d: 'M780 210L830 210', s: '#444444', f: null, w: 0.25, l: HA, pf: 'p-conc' },    // no loop
    { d: box(840, 210), s: '#ffffff', f: null, w: 0.25, l: HA, pf: 'p-twice' },
    { d: box(900, 210), s: '#444444', f: null, w: 0.25, l: HA, pf: 'p-dotless' },
    { d: box(420, 270), s: '#444444', f: null, w: 0.25, l: HA, pf: 'p-sharp', fo: 0.25 },
    { d: box(480, 270) + box(540, 270) + 'M600 270L610 270', s: '#444444', f: null, w: 0.25, l: HA, pf: 'p-lines' },   // two loops and a stray line
  ] });
  // 6  what is never exported, and layers of regions
  add({ k: 'Roles', cat: 'text', lay: TX, bb: [10, 340, 400, 400], g: [
    { d: box(10, 340), s: null, f: '#ffffff', w: 0, l: 'MK-TEXTBOX', r: 'mask' },
    line('M70 340L120 380', '#ff0000', { l: TX, r: 'leader' }),
    { d: box(130, 340), s: '#ff0000', f: null, w: 0.5, l: 'MK-TEXTBOX', r: 'frame' },
    line('M190 340L240 380', '#ff0000', { l: null }),
    line('M250 340L300 380', '#ff0000', { l: '' }),
    line('M310 340L360 380', '#ff0000', { l: 'MK-NOWHERE' }),                           // a layer the page does not know
    { d: 'M10 390L60 390L60 400L10 400Z', s: '#ff0000', f: '#00ff00', w: 0.5, l: 'MK-SKETCH', rl: 'MK-REGION-TEST' },
    { d: 'M70 390L120 390L120 400L70 400Z', s: '#ff0000', f: '#00ff00', w: 0.5, l: HA, rl: 'MK-REGION-NAMED-HERE-ONLY' },
    { d: 'M130 390L180 390L180 400L130 400Z', s: '#ff0000', f: '#00ff00', w: 0.5, l: HA, rl: '' },
  ] });
  // 7  texts
  let ty = 345;
  const t = (s, more) => text(s, 430, (ty += 6), more);
  add({ k: 'Text Box', cat: 'text', lay: TX, bb: [420, 340, 790, 690], tx: [
    t('Plain'), t('Serif', { f: 'serif' }), t('Mono', { f: 'mono' }), t('Bold', { f: 'bold' }), t('Black', { f: 'black' }), t('No such font', { f: 'comic' }),
    t('A^B and C^^D'), t('100%% sure, 50% not, %%%% and %%%'),
    t('  padded  '), t('   '), t('\t\n'), t('\u00a0\u2003\u3000\ufeff'),               // white space only, for JavaScript: left out
    t('\u0085'), t('\u180e'), t('\u200b'),                                              // not white space for JavaScript: kept
    t('say "hi", twice'), t('line one\nline two'), t('carriage\rreturn'), t('tab\there'), t('"'), t(','),
    t('\ud83d\ude00 \u00fcn\u00efc\u00f6d\u00e9 \u2013 \u201cquotes\u201d \u00bd \u00b2'),
    t('up', { dx: 0, dy: -1 }), t('left', { dx: -1, dy: 0 }), t('down', { dx: 0, dy: 1 }),
    t('a hair', { dx: 1, dy: 0.0000001 }), t('just enough', { dx: 1, dy: -0.000002 }), t('just not', { dx: 1, dy: 0.0000017 }),
    t('3-4-5', { dx: 0.6, dy: -0.8 }), t('no direction', { dx: 0, dy: 0 }), t('like the data', { dx: 0.9916, dy: -0.1297 }), t('the other way', { dx: -0.0105, dy: -0.9999 }),
    t('long direction', { dx: 3000, dy: 4000 }), t('nearly back', { dx: -1, dy: 0.00000001 }), t('nearly level', { dx: 1, dy: 0.0005 }),
    t('wf 0.97', { wf: 0.97 }), t('wf 1.03', { wf: 1.03 }), t('wf 0.969', { wf: 0.969 }), t('wf 1.031', { wf: 1.031 }), t('wf 0.1', { wf: 0.1 }), t('wf 7', { wf: 7 }),
    t('wf 0', { wf: 0 }), t('wf -2', { wf: -2 }), t('wf null', { wf: null }), t('wf 0.2', { wf: 0.2 }), t('wf 4', { wf: 4 }), t('wf 1.23456', { wf: 1.23456 }),
    t('tiny', { z: 1e-7 }), t('huge', { z: 1e21 }), t('z 0', { z: 0 }), t('z 12.5', { z: 12.5 }), t('z 7.3', { z: 7.3 }), t('z 0.00007', { z: 0.00007 }),
    t('no colour', { c: null }), t('odd colour', { c: '#FFF' }), t('white', { c: '#ffffff' }), t('no colour at all', { c: '' }),
    t('layer off as the page opens', { l: 'MK-SKETCH' }), t('layer the page does not know', { l: 'MK-NOWHERE' }), t('no layer', { l: null }),
    t('on the layer of a region', { l: 'MK-REGION-TEST' }), t('dimension value', { l: 'MK-DIMTEXT' }), t('a layer without a name', { l: '' }),
    t('half a pair \ud83d alone'), t('^'), t('%%'), t('same again'), t('same again'),
  ] });
  delete items[items.length - 1].tx[0].wf;                                             // one without a width factor at all
  // 8 to 14  what is in and what is out
  const one = (y, s) => ({ g: [line(`M10 ${y}L200 ${y}`, '#0000aa')], tx: [text(s, 10, y + 8)] });
  add(Object.assign({ k: 'Left out', cat: 'line', lay: LN, ex: 'made up to be left out', bb: [10, 410, 200, 420] }, one(410, 'left out')));
  add(Object.assign({ k: 'Replaced', cat: 'sketch', lay: LN, sup: 'S-9001/8', bb: [10, 430, 200, 440] }, one(430, 'replaced')));
  add(Object.assign({ k: 'An empty reason', cat: 'line', lay: LN, ex: '', sup: '', bb: [10, 450, 200, 460] }, one(450, 'an empty reason is none')));
  add(Object.assign({ k: 'No reason', cat: 'line', lay: LN, ex: 0, sup: false, bb: [10, 470, 200, 480] }, one(470, 'nor are 0 and false')));
  add(Object.assign({ k: 'Picture', cat: 'image', lay: 'MK-SNAPSHOT', img: 0, bb: [10, 490, 200, 500], rect: [10, 490, 200, 500] }, one(490, 'on a picture')));
  add(Object.assign({ k: 'Corner', cat: 'line', lay: LN, bb: [800, 500, 900, 600], ct: '12.5 sq m' }, { g: [line('M800 500L900 600', '#aa00aa')] }));
  add(Object.assign({ k: 'Nameless', cat: 'line', lay: LN, nm: null, bb: [10, 510, 200.4, 520.6], ct: 'a comment, no measurement' }, { g: [line('M10 510L200 510', '#00aaaa')] }));
  add({ k: 'Sizes', cat: 'line', lay: LN, bb: [10, 530, 11.4173, 532.126], ct: null, g: [line('M10 530L11.4173 532.126', '#00aaaa')] });        // half a millimetre wide
  add({ k: 'Sizes', cat: 'line', lay: LN, bb: [10, 534, 190, 1074], ct: '', g: [line('M10 534L190 1074', '#00aaaa')] });                         // 63.5 mm wide, 190.5 high
  add({ k: 'Measured', cat: 'dim', lay: 'MK-DIM', bb: [10, 540, 60, 541], ct: '1 250 mm\n', g: [line('M10 540L60 541', '#00aaaa', { l: 'MK-DIM' })] });
  add({ k: 'Measured', cat: 'dim', lay: 'MK-DIM', bb: [10, 550, 60, 551], ct: '3\u00a0cm', g: [line('M10 550L60 551', '#00aaaa', { l: 'MK-DIM' })] });
  add({ k: 'Measured', cat: 'dim', lay: 'MK-DIM', bb: [10, 560, 60, 561], ct: '\u0663 m', g: [line('M10 560L60 561', '#00aaaa', { l: 'MK-DIM' })] });   // a digit, but not one of 0 to 9
  add({ k: 'Measured', cat: 'dim', lay: 'MK-DIM', bb: [10, 570, 60, 571], ct: '7 sq\tm', g: [line('M10 570L60 571', '#00aaaa', { l: 'MK-DIM' })] });
  // a line on the layer of a region, and nothing else: shown, and a base point snaps to it
  add({ k: 'On a region\'s layer', cat: 'line', lay: LN, bb: [820, 640, 850, 670], g: [line('M820 650L840 660', '#aa5500', { l: 'MK-REGION-TEST' })] });
  // white boxes only, for the page's "only a mask" - and what an empty colour does to it
  add({ k: 'Masks', cat: 'text', lay: TX, bb: [860, 640, 890, 670], g: [{ d: box(860, 640), s: null, f: '#fdfdfd', w: 0, l: 'MK-TEXTBOX' }, { d: box(860, 640), s: '', f: '', w: 0, l: 'MK-TEXTBOX', pf: '' }] });
  recs[0].n = items.length;
  return recs.concat(items);
})();

// A case:
//   sheet    the sheet it is about
//   via      'sheet'   - nothing set: the page's export of the sheet as it opens
//            'view'    - `view` is picked in the page's list of views (its own handler sets area,
//                        scale and base point), then exported; with then: 'whole' the list is
//                        afterwards put back to "Whole sheet or your own area"
//            'options' - the fields below are set, then exported
//            with then: 'sheet' the page's scope is afterwards set to "whole sheet"
//   th       'em': text heights are the font size (the page's other choice, 'cap', is the default)
//   off      the layers switched off, all of them (the page's default: DEFAULT_OFF)
//   out, in  markups ticked off and ticked on by hand, by their number on the sheet
//   area     a box dragged on the sheet, pt (the page keeps it to two decimals)
//   model    "model scale" is chosen, and nothing typed
//   scale    what is typed into "model scale"
//   base     a base point picked on the sheet, pt (the page keeps it to three decimals); with tol it
//            snaps to what lies within that many points, as it does on the page
//   same     the file is the same as the plain one of its sheet or view (the name may not be)
// They are set in this order.
const CASES = [];
for (const id of SHEETS.concat(ODD_ID)) CASES.push({ name: id + ' sheet', sheet: id, via: 'sheet' });
// every view of every sheet, picked the way the page's list picks it (filled in from the data below)
const VIEW_CASES_AFTER = CASES.length;
CASES.push(
  // a view with other text heights; a view and layers; a view and then the whole sheet again
  { name: 'S-0011-V4 view, font size heights', sheet: 'S-0011', via: 'view', view: 'S-0011-V4', th: 'em' },
  { name: 'S-0031-V2 view, every layer', sheet: 'S-0031', via: 'view', view: 'S-0031-V2', off: [] },
  { name: 'S-0015-P6 view, sketch on, three markups in', sheet: 'S-0015', via: 'view', view: 'S-0015-P6', off: ['MK-SNAPSHOT'], in: [535, 536, 540] },
  { name: 'S-0031-V1 view, then the whole sheet again', sheet: 'S-0031', via: 'view', view: 'S-0031-V1', then: 'whole', same: true },
  { name: 'S-0015-P2 view, then the whole sheet again', sheet: 'S-0015', via: 'view', view: 'S-0015-P2', then: 'whole', same: true },
  { name: 'S-0031-V2 view, then the scope "whole sheet"', sheet: 'S-0031', via: 'view', view: 'S-0031-V2', then: 'sheet' },
  { name: 'S-9001-V1 view, then the whole sheet again', sheet: ODD_ID, via: 'view', view: 'S-9001-V1', then: 'whole', same: true },
  // an area dragged, a scale typed, a base point picked
  { name: 'S-0031 area, dragged from its far corner', sheet: 'S-0031', via: 'options', area: [1870.868765, 833.609876, 566.931234, 96.604321] },
  { name: 'S-0031 area at 1 to 20 from a base point', sheet: 'S-0031', via: 'options', area: [60.5, 70.25, 498.9, 1151.09], scale: '20', base: [112.7812345, 476.1398765] },
  { name: 'S-0031 area at 1 to 20 from a base point that snaps', sheet: 'S-0031', via: 'options', area: [60.5, 70.25, 498.9, 1151.09], scale: '20', base: [397.1, 551.6], tol: 6 },
  { name: 'S-0031 sheet at its own model scale', sheet: 'S-0031', via: 'options', model: true },
  { name: 'S-0015 sheet at its own model scale', sheet: 'S-0015', via: 'options', model: true, same: true },
  { name: 'S-0031 sheet at 1 to 20', sheet: 'S-0031', via: 'options', scale: '20' },
  { name: 'S-0015 sheet at 1 to 113.32', sheet: 'S-0015', via: 'options', scale: '113.32' },
  { name: 'S-0021 sheet at 1 to 2.5', sheet: 'S-0021', via: 'options', scale: '2.5' },
  { name: 'S-0011 sheet at 1 to 33.337', sheet: 'S-0011', via: 'options', scale: '33.337' },
  { name: 'S-0030 sheet, a scale below 1 typed', sheet: 'S-0030', via: 'options', scale: '0.25', same: true },
  { name: 'S-0030 sheet, no number typed', sheet: 'S-0030', via: 'options', scale: 'twenty', same: true },
  { name: 'S-0030 sheet, a scale typed the long way', sheet: 'S-0030', via: 'options', scale: '1.5e1' },
  { name: 'S-0033 sheet from a base point', sheet: 'S-0033', via: 'options', base: [1133.86, 1542.27] },
  { name: 'S-0040 area at 1 to 1000, font size heights, every layer', sheet: 'S-0040', via: 'options', area: [170.08, 54.08, 1955.91, 1168.1], scale: '1000', th: 'em', off: [] },
  { name: 'S-0020 empty area', sheet: 'S-0020', via: 'options', area: [0, 0, 20, 20] },
  { name: 'S-0020 area around one text', sheet: 'S-0020', via: 'options', area: [2300, 1600, 2380, 1680] },
  // text heights
  { name: 'S-0031 sheet, font size heights', sheet: 'S-0031', via: 'options', th: 'em' },
  // layers
  { name: 'S-0031 sheet, no text', sheet: 'S-0031', via: 'options', off: ['MK-SKETCH', 'MK-SNAPSHOT', 'MK-TEXT', 'MK-DIMTEXT'] },
  { name: 'S-0031 sheet, every layer', sheet: 'S-0031', via: 'options', off: [] },
  { name: 'S-0031 sheet, every layer but the concrete regions', sheet: 'S-0031', via: 'options', off: ['MK-REGION-CONCRETE'] },
  { name: 'S-0031 sheet, filled regions off', sheet: 'S-0031', via: 'options', off: ['MK-SKETCH', 'MK-SNAPSHOT', 'MK-HATCH'] },
  { name: 'S-0015 sheet, two kinds of region off', sheet: 'S-0015', via: 'options', off: ['MK-SKETCH', 'MK-SNAPSHOT', 'MK-REGION-CONCRETE', 'MK-REGION-WATER'] },
  { name: 'S-0033 sheet, two kinds of region off', sheet: 'S-0033', via: 'options', off: ['MK-SKETCH', 'MK-SNAPSHOT', 'MK-REGION-STEEL', 'MK-REGION-GROUT'] },
  { name: 'S-0033 sheet, sketch on, the insulation regions off', sheet: 'S-0033', via: 'options', off: ['MK-SNAPSHOT', 'MK-REGION-INSUL'] },
  { name: 'S-0033 sheet, only lines and shapes', sheet: 'S-0033', via: 'options', off: LAYERS.filter(l => l !== 'MK-LINES' && l !== 'MK-SHAPES') },
  { name: 'S-0040 sheet, every layer', sheet: 'S-0040', via: 'options', off: [] },
  { name: 'S-0011 sheet, every layer', sheet: 'S-0011', via: 'options', off: [] },
  { name: 'S-0021 sheet, nothing on', sheet: 'S-0021', via: 'options', off: LAYERS.slice() },
  // markups ticked off and on by hand
  { name: 'S-0031 sheet, three out and an arrow in', sheet: 'S-0031', via: 'options', out: [0, 12, 101], in: [88] },
  { name: 'S-0033 sheet, one out, replaced ones and a picture in', sheet: 'S-0033', via: 'options', out: [22], in: [10, 11, 12, 13, 151] },
  { name: 'S-0015 sheet, sketched bridge back in, sketch on', sheet: 'S-0015', via: 'options', off: ['MK-SNAPSHOT'], in: [28, 29, 31, 32, 396] },
  { name: 'S-0040 sheet, replaced snapshots in, every layer', sheet: 'S-0040', via: 'options', off: [], in: [61, 62, 63, 65] },
  // the made-up sheet
  { name: 'S-9001 sheet, every layer', sheet: ODD_ID, via: 'options', off: [] },
  { name: 'S-9001 sheet, every layer, font size heights, at 1 to 50', sheet: ODD_ID, via: 'options', off: [], th: 'em', scale: '50' },
  { name: 'S-9001 sheet at 1 to 3.3333 from a base point', sheet: ODD_ID, via: 'options', scale: '3.3333', base: [420.00005, 350.12345] },
  { name: 'S-9001 area that touches a corner', sheet: ODD_ID, via: 'options', area: [900, 600, 950, 650] },
  { name: 'S-9001 area that just misses it', sheet: ODD_ID, via: 'options', area: [900.006, 600.006, 950, 650] },
  { name: 'S-9001 area that is kept as touching it', sheet: ODD_ID, via: 'options', area: [900.004, 600.004, 950, 650] },
  { name: 'S-9001 sheet at its own model scale', sheet: ODD_ID, via: 'options', model: true, same: true },
  { name: 'S-9001 sheet from a base point that snaps to a centre', sheet: ODD_ID, via: 'options', base: [395.4, 80.3], tol: 1 },
  { name: 'S-9001 sheet, ticked in and out', sheet: ODD_ID, via: 'options', out: [0, 10, 14], in: [8, 9, 12] },
  { name: 'S-9001 sheet, a kind of region and the text off', sheet: ODD_ID, via: 'options', off: ['MK-SKETCH', 'MK-SNAPSHOT', 'MK-REGION-OTHER', 'MK-TEXT'] },
  { name: 'S-9001 sheet, only the regions\' own layers off', sheet: ODD_ID, via: 'options', off: ['MK-REGION-TEST', 'MK-REGION-OTHER', 'MK-REGION-NAMED-HERE-ONLY'] },
);

// The list of texts is one file for all sheets; what is set decides its "in_dxf" column.
// With made_up the page has the made-up sheet and no other.
const TEXTLISTS = [
  { name: 'text list' },
  { name: 'text list, dimension values off, snapshots on, some ticked', off: ['MK-SKETCH', 'MK-DIMTEXT'],
    out: { 'S-0031': [0, 1], 'S-0011': [36] }, in: { 'S-0040': [61, 63, 62], 'S-0033': [12] } },
  { name: 'text list of the made-up sheet', made_up: true },
  { name: 'text list of the made-up sheet, ticked, every layer', made_up: true, off: [], out: { [ODD_ID]: [7, 10] }, in: { [ODD_ID]: [8, 12] } },
];

// "All sheets": every sheet whole and 1:1, with the text heights, layers and ticks that are set.
const ALL_SHEETS = [
  { name: 'all sheets' },
  { name: 'all sheets, font size heights, sketch on, concrete regions off, some ticked', th: 'em', off: ['MK-SNAPSHOT', 'MK-REGION-CONCRETE'],
    out: { 'S-0031': [0, 12], 'S-0021': [5] }, in: { 'S-0015': [28, 29], 'S-0033': [10] } },
  { name: 'all sheets of the made-up set', made_up: true },
];

// The files kept whole (small ones): name of the case -> file in Golden/prow.
const WHOLE = {
  'S-0011-V7 view': 'S-0011-V7.dxf',
  'S-0033-V6 view': 'S-0033-V6.dxf',
  'S-9001 sheet, every layer': 'S-9001.dxf',
  'text list of the made-up sheet': 'S-9001.csv',
};

// Clicks for a base point: sheet, x, y, how near counts (pt), the layers not shown (none named: as the page opens).
const SNAPS = [
  ['S-0031', 397.1, 551.6, 6], ['S-0031', 80, 552.5, 3], ['S-0031', 5, 5, 4], ['S-0031', 395.9, 552.73, 0], ['S-0031', 397.1, 551.6, 1.5], ['S-0031', 437.2, 553.9, 2.5],
  ['S-0011', 1212.5, 1172.3, 4], ['S-0011', 1212.5, 1172.3, 4, []], ['S-0011', 1212.5, 1172.3, 4, ['MK-LINES', 'MK-SHAPES']], ['S-0011', 981, 271.5, 2], ['S-0011', 994.5, 273, 3],
  ['S-0040', 824, 1299, 3, []], ['S-0040', 824, 1299, 3], ['S-0040', 207.3, 841.1, 2], ['S-0033', 482.2, 505.7, 1], ['S-0033', 207, 505, 1.5], ['S-0015', 182.3, 275, 2],
  ['S-0015', 93.6, 83, 0.5], ['S-0021', 345.8, 1179.4, 1],
  [ODD_ID, 5.4, 2.1, 1], [ODD_ID, 395.4, 80.3, 1], [ODD_ID, 821, 651, 3], [ODD_ID, 821, 651, 3, ['MK-REGION-TEST']], [ODD_ID, 391, 30.5, 2], [ODD_ID, 559.2, 130.9, 2],
  [ODD_ID, 700.004, 190.004, 0.01], [ODD_ID, 10.5, 490.5, 1], [ODD_ID, 10.5, 490.5, 1, []],
];

// File names for options nobody can set on the page, by the page's fname(): scale, view, area or not.
const NAMES = [
  [1, '', false], [1, '', true], [20, '', false], [20, '', true], [20, 'S-0031-V2', true], [1, 'S-0031-V2', true], [2.5, 'S-0031-V2', false],
  [113.32, 'S-0015-P11', true], [33.337, '', false], [0.999, '', false], [0.994, '', false], [1.005, '', false], [1.004999, '', false], [1.0000001, '', false],
  [1000000, '', false], [1e21, '', false], [1.5e21, '', true], [12345.678, '', false], [0.5, '', false], [1e-7, '', false], [8.345, '', false], [2.675, '', false],
  [20, 'S-12-X', true], [20, 'S--V1', true], [20, 'S-0031-', true], [20, 'XS-0031-V1', true], [20, 'S-\u0663-V1', true], [20, 's-0031-v1', true],
  [20, 'S-0031-S-0032-V1', true], [20, 'ODD-VIEW', false], [20, 'S-1-', false], [20, 'S-007-a b/c', true],
];

const sha = buf => crypto.createHash('sha256').update(buf).digest('hex');
const safe = s => s.replace(/[^A-Za-z0-9.-]+/g, '_');

// ---------------------------------------------------------------- the page

// Runs in the page: set what a case sets. Where the page has a handler that can be called -
// its list of views, its scale box, its choices of scale, scope, origin and text height -
// that handler is what sets it; a layer switch, a tick, a dragged area and a picked point are
// set the way the page's own handlers set them (the statements are quoted).
async function applyCase(c) {
  const need = ['openSheet', 'loadSheet', 'ensureTpl', 'exportOpts', 'buildDXF', 'fname', 'included', 'snapPoint'];
  for (const f of need) if (typeof window[f] !== 'function') throw new Error('the page has no ' + f + '()');
  const S = window.__page.S;
  const pick = (name, value) => {      // one of the page's radio buttons, as a click leaves it
    const r = document.querySelector('input[name=' + name + '][value=' + value + ']');
    if (!r) throw new Error('the page has no choice ' + name + ' = ' + value);
    r.checked = true; r.dispatchEvent(new Event('change', { bubbles: true }));
  };
  await ensureTpl();
  if (c.sheet) {
    await openSheet(c.sheet, true);
    if (S.cur !== c.sheet) throw new Error('the page does not know the sheet ' + c.sheet);
  } else if (c.off) for (const s of S.sheets) if (s.n) await loadSheet(s.id);      // every sheet's kinds of region are switches too
  if (c.th) pick('th', c.th);
  if (c.off) for (const k of Object.keys(S.exp)) S.exp[k] = !c.off.includes(k);
  const tick = async (ids, say) => {   // ovr(id)[it.nm || it.i] = 'x' or 'i'
    for (const [sheet, list] of Object.entries(ids || {})) {
      const D = await loadSheet(sheet);
      S.ovr[sheet] = S.ovr[sheet] || {};
      for (const i of list) { const it = D.items[i]; if (it.i !== i) throw new Error('item ' + i); S.ovr[sheet][it.nm || it.i] = say; }
    }
  };
  await tick(c.out, 'x'); await tick(c.in, 'i');
  if (c.view) {
    const sel = document.querySelector('#viewSel');
    sel.value = c.view;
    if (sel.value !== c.view) throw new Error('the page does not list the view ' + c.view);
    sel.dispatchEvent(new Event('change'));
    if (c.then === 'whole') { sel.value = ''; sel.dispatchEvent(new Event('change')); }
    if (c.then === 'sheet') pick('scope', 'sheet');
  }
  if (c.area) {
    const a = c.area;                  // pointermove: drag.rect = [Math.min(...), Math.min(...), Math.max(...), Math.max(...)]
    const rect = [Math.min(a[0], a[2]), Math.min(a[1], a[3]), Math.max(a[0], a[2]), Math.max(a[1], a[3])];
    S.area[S.cur] = rect.map(v => +v.toFixed(2)); S.scope = 'area'; S.vsel[S.cur] = '';        // endPtr()
  }
  if (c.model) pick('scl', 'model');
  if (c.scale != null) {
    const box = document.querySelector('#scaleN');
    box.value = String(c.scale);
    box.dispatchEvent(new Event('input'));
  }
  if (c.base) {                        // tap()
    S.base[S.cur] = snapPoint(c.base[0], c.base[1], c.tol || 0).map(v => +v.toFixed(3)); S.org = 'base'; S.vsel[S.cur] = '';
  }
}

// The page keeps most of what it is made of to itself: its script is one block, so its state
// (S), its constants and its async functions cannot be named from outside. The browser's own
// debugger can: the page is stopped once inside persist(), one of its functions that can be
// called from outside, and from there they are handed out as window.__page. Nothing of the
// page is rewritten for it.
const INSIDE = ['S', 'n4', 'loadSheet', 'openSheet', 'ensureTpl'];
async function reach(context, page) {
  const cdp = await context.newCDPSession(page);
  await cdp.send('Debugger.enable');
  const { result } = await cdp.send('Runtime.evaluate', { expression: 'persist' });
  if (result.type !== 'function') throw new Error('the page has no persist()');
  await cdp.send('Debugger.setBreakpointOnFunctionCall', { objectId: result.objectId });
  const paused = new Promise(resolve => cdp.once('Debugger.paused', resolve));
  const call = cdp.send('Runtime.evaluate', { expression: 'persist()' });
  const { callFrames } = await paused;
  const got = await cdp.send('Debugger.evaluateOnCallFrame', { callFrameId: callFrames[0].callFrameId,
    expression: 'window.__page = {' + INSIDE.join(', ') + '}; Object.keys(window.__page).length' });
  await cdp.send('Debugger.resume');
  await call;
  await cdp.send('Debugger.disable');
  await cdp.detach();
  if (got.exceptionDetails || got.result.value !== INSIDE.length) throw new Error('could not reach into the page: ' + JSON.stringify(got.exceptionDetails || got.result));
  // the async ones under their own names, like the page's other functions
  await page.evaluate(() => { for (const f of ['loadSheet', 'openSheet', 'ensureTpl']) window[f] = window.__page[f]; });
}

// The made-up sheet as the file the tests read (Golden/prow/S-9001.json). The page is given
// what that file holds, not the records it was written from, so that both sides read the same.
const ODD_FILE = '[\n' + ODD.map(r => JSON.stringify(r)).join(',\n') + '\n]\n';

// A page of its own for every case: nothing is kept from another one.
// madeUp: true - the page is also given the made-up sheet; 'only' - it is the only sheet it has.
async function open(browser, madeUp) {
  const context = await browser.newContext({ acceptDownloads: true });
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', e => errors.push(String(e)));
  await page.goto(pathToFileURL(INDEX).href);
  await page.waitForFunction(() => { const t = document.querySelector('#s-title'); return t && /S-\d{4}/.test(t.textContent); }, null, { timeout: 60000 });
  await reach(context, page);
  if (madeUp) await page.evaluate(({ id, recs, only }) => {
    const S = window.__page.S, m = recs[0];
    window.PROW_DATA['data/' + id + '.json'] = recs;
    if (only) S.sheets.length = 0;
    S.sheets.push({ id, number: m.number, title: m.title, status: m.status, n: m.n, w: m.w, h: m.h, thumb: m.thumb });
  }, { id: ODD_ID, recs: JSON.parse(ODD_FILE), only: madeUp === 'only' });
  return { context, page, errors };
}

// What a button of the page saves: one file as it is, several as the page's own zip.
async function download(page, selector) {
  const [dl] = await Promise.all([page.waitForEvent('download', { timeout: 120000 }),
    page.evaluate(sel => { document.querySelector(sel).click(); }, selector)]);
  const data = fs.readFileSync(await dl.path()), name = dl.suggestedFilename();
  return { name, data, files: /\.zip$/.test(name) ? unzip(data) : [{ name, data }] };
}

function unzip(buf) {                 // the page's own zip: local headers one after the other
  const files = []; let at = 0;
  while (buf.readUInt32LE(at) === 0x04034b50) {
    const method = buf.readUInt16LE(at + 8), packed = buf.readUInt32LE(at + 18), size = buf.readUInt32LE(at + 22);
    const nameLen = buf.readUInt16LE(at + 26), extraLen = buf.readUInt16LE(at + 28);
    const name = buf.slice(at + 30, at + 30 + nameLen).toString('utf8');
    const body = buf.slice(at + 30 + nameLen + extraLen, at + 30 + nameLen + extraLen + packed);
    const data = method === 8 ? zlib.inflateRawSync(body) : body;
    if (data.length !== size) throw new Error('zip entry ' + name + ' is ' + data.length + ' bytes, its header says ' + size);
    files.push({ name, data });
    at += 30 + nameLen + extraLen + packed;
  }
  return files;
}

// ---------------------------------------------------------------- numbers

// Doubles the exports' arithmetic is tried on, as their sixteen hex digits. Fixed, so a run
// gives the same list every time.
function numberBits() {
  const f64 = new Float64Array(1), u64 = new BigUint64Array(f64.buffer);
  const bits = x => { f64[0] = x; return u64[0].toString(16).padStart(16, '0'); };
  const list = [];
  const add = x => list.push(bits(x));
  for (const x of [0, -0, 0.5, 1.5, 2.5, -0.5, -1.5, 0.00005, 0.00015, 0.00025, 1.00005, 1.00015, 8.345, 1.005, 1.45, 1.55, 2.675, 0.125, 0.375,
    -0.00001, -0.00004999, -0.00005, -0.00006, 0.00004999, 0.0000499999999999, 0.000050000000001, 1e21, 1e20, 999999999999999900000, 1.5e21,
    1e-7, 1e-6, 1.5e-7, 123e-20, 123456789.12345678, 0.1 + 0.2, 5e-324, 1.7976931348623157e308, 2 ** 53, 2 ** 53 + 2, 2 ** 52 + 0.5, 4.35, 0.3, 2 / 3,
    1 / 3, 100, 1e5, 123456789012345680000, 0.1, 0.2, 0.7, 1.1, 2.2250738585072014e-308, 2.225073858507201e-308, 4.9e-324, 9.5, 0.95, 0.095,
    25.4 / 72, 25.4 / 72 * 20, 2 * Math.PI, Math.SQRT2, 113.32, 83.72, 92.27, 33.337, 17.01, 3.4, 8.5, 5.1, 5.67, 2.83, 9.94, 7.21, 12.93, 0.716, 0.662,
    0.571, 360, 359.99995, 359.99994999, 180, 90, 45, 1e15, 1e16, 1e17, 123456.7, 0.000001234, 1234567890123456789, 0.1 * 3, 1 - 0.9, 594.078, 841.022,
    5e-5, 15e-5, 25e-5, 35e-5, 45e-5, 0.045, 0.055, 1.0000000000000002, 0.9999999999999999, 9007199254740993, 72057594037927940, 1e22, 1e23, 8.41e21,
    4.5, 5.5, 6.5, 0.05, 0.15, 0.25, 0.35, 0.45, 0.55, 0.65, 0.75, 0.85, -2.5, -0.05, -0.15, 2.4999999999999996, 0.49999999999999994, 1e-10,
    NaN, Infinity, -Infinity, -1e21, -1e-7, -123.456, 1e300, -1e300, 1e-300, 999999999.99995, 1000000000.00005, 4294967296.5, 0.999995, 0.99995, 9.99995])
    add(x);
  let seed = 0x2545f491;               // xorshift32
  const rnd = () => { seed ^= seed << 13; seed >>>= 0; seed ^= seed >>> 17; seed ^= seed << 5; seed >>>= 0; return seed / 4294967296; };
  for (let i = 0; i < 160; i++) {      // decimals that sit on, or next to, a rounding edge
    const whole = Math.floor(rnd() * 3000), frac = Math.floor(rnd() * 100000), d = 2 + Math.floor(rnd() * 4);
    add((whole * 10 ** d + (frac % 10 ** d)) / 10 ** d + 5 / 10 ** (d + 1));
    add(-(whole + frac / 100000));
  }
  for (let i = 0; i < 120; i++) add((rnd() - 0.5) * 10 ** (Math.floor(rnd() * 40) - 20));     // any size
  for (let i = 0; i < 60; i++) add(Math.floor(rnd() * 2400 * 100) / 100 * (25.4 / 72));         // page points in millimetres
  return list;
}
// Pairs for Math.hypot and Math.atan2; `more` are the directions the texts of the data run in.
function pairBits(more) {
  const f64 = new Float64Array(1), u64 = new BigUint64Array(f64.buffer);
  const bits = x => { f64[0] = x; return u64[0].toString(16).padStart(16, '0'); };
  let seed = 0x9e3779b9;
  const rnd = () => { seed ^= seed << 13; seed >>>= 0; seed ^= seed >>> 17; seed ^= seed << 5; seed >>>= 0; return seed / 4294967296; };
  const pairs = [];
  const add = (a, b) => pairs.push([bits(a), bits(b)]);
  for (const [a, b] of [[0, 0], [-0, 0], [0, -0], [-0, -0], [0, 1], [-0, 1], [0, -1], [-0, -1], [1, 0], [-1, 0], [1, 1], [-1, 1], [1, -1], [-1, -1],
    [3, 4], [1e-300, 1e-300], [1e300, 1e300], [1, 1e-20], [1e-20, 1], [0.7071067811865476, 0.7071067811865476], [-0.7071, 0.7071], [0.5, 0.8660254037844386],
    [1e-10, 1], [1, 1e-10], [-1e-10, -1], [2.5, -1e-9], [1e30, 1e-30], [1e-30, -1e30], [0.4375, 1], [0.6875, 1], [1.1875, 1], [2.4375, 1], [1e20, 1],
    [1, 1e20], [0.01, 0.02], [0.02, 0.01], [-0.342, 0.9397], [0.9397, -0.342], [0.0001, 1], [-0.0001, -1], [5e-324, 5e-324], [5e-324, 1], [1, 5e-324],
    [NaN, 1], [1, NaN], [NaN, NaN], [Infinity, 1], [1, Infinity], [-Infinity, 1], [1, -Infinity], [Infinity, Infinity], [-Infinity, Infinity],
    [Infinity, -Infinity], [-Infinity, -Infinity], [Infinity, NaN], [NaN, -Infinity], [0, Infinity], [-0, -Infinity], [Infinity, 0], [-Infinity, -0],
    [1e-300, 1e300], [1e300, 1e-300], [1e-300, -1e300], [-1e300, -1e-300], [1.7976931348623157e308, 1.7976931348623157e308], [0.012, 0.016], [0.0141, 0.0141],
    [0.0142, 0.0142], [-0.0000017, 1], [0.000002, 1], [-0.0005, 1], [-0.00000001, -1]])
    add(a, b);
  // Where one number is more than 2^53 times the other, the browser's atan2 is one division and an addition or two.
  // That shows among the smallest numbers - a tie between two of them goes to the even one, and an angle too small
  // to be a number is +0 even below the x axis - ...
  const u = 5e-324, MIN = 2.2250738585072014e-308;
  for (const [a, b] of [[-1e-200, 1e200], [1e-200, 1e200], [-u, 4], [u, 4], [-u, 2], [u, 2], [-u, 1], [u, 1], [-u, 1e300], [-1e-320, 1e10], [-1e-310, 1e14], [-1e-310, 1e13],
    [-u, 2.0000000000000004], [-u, 1.9999999999999998], [-3 * u, 8], [-1e-200, -1e200], [1e-200, -1e200], [-u, -4], [u, -4], [3 * u, 2], [-3 * u, 2], [5 * u, 2], [7 * u, 2],
    [-7 * u, 2], [9 * u, 6], [3 * u, 4], [5 * u, 4], [6 * u, 4], [-6 * u, 4], [10 * u, 4], [15 * u, 10], [21 * u, 14], [(2 ** 52 + 1) * u, 2], [(2 ** 52 + 3) * u, 2],
    [MIN + u, 2], [MIN + 3 * u, 2], [2 * MIN - u, 2], [-(2 * MIN - u), 2], [2 * MIN - u, 4], [MIN, 1], [-MIN, 1], [MIN - u, 1], [MIN, 2 ** 53], [3 * MIN, 2 ** 54],
    [1e-20, 1e20], [-1e-20, 1e20], [1e-17, 1], [-1e-17, 1], [1e-16, 1], [1.2e-16, 1], [1e20, 1e-20], [-1e20, 1e-20], [1e20, -1e-20], [-1e20, -1e-20], [1e-20, -1e20],
    [-1e-20, -1e20], [1, -1e-17], [1, -4e-17], [1, -5e-17], [1, -6e-17], [1, -1e-16], [1, -1.2e-16], [-1, -5e-17], [1, 5e-17], [1, 1e-16], [1e-17, -1], [-1e-16, -1], [1.2e-16, -1]])
    add(a, b);
  // ... and just left of straight up or down, where pi/2 and the ratio together pass half-way to the next double.
  const of = b => { u64[0] = b; return f64[0]; };
  const turn = of(0x3c8cb3b399d747f2n);  // the ratio there: 2^-53 less what pi/2 is above its double
  for (const y of [1, -1, 1.9, -1.75, 3, 1.25e-200, -7e250]) {
    f64[0] = -turn * Math.abs(y);
    const at = u64[0];
    for (let k = -3n; k <= 4n; k++) add(y, of(at + k));
  }
  for (const [a, b] of more) add(a, b);
  for (let i = 0; i < 260; i++) {
    const a = rnd() * 2 * Math.PI, r = i % 4 === 0 ? 1 : 10 ** (Math.floor(rnd() * 12) - 6);
    add(Math.sin(a) * r, Math.cos(a) * r);
  }
  for (let i = 0; i < 120; i++) add((rnd() - 0.5) * 4000, (rnd() - 0.5) * 4000);
  for (let i = 0; i < 60; i++) add(Math.round(rnd() * 1000) / 1000 * (i % 2 ? 1 : -1), Math.round(rnd() * 1000) / 1000 * (i % 3 ? 1 : -1));
  return pairs;
}

// Pairs made for the purpose, where the browser's atan2 is NOT the double nearest to the angle. Its routine works to
// about 105 binary places; these angles (pi/2 or pi, less or plus a tiny ratio) lie closer than that to half-way
// between two doubles, and it gives the other one. They were found by exact arithmetic among the doubles next to
// such a place - about one in a hundred there, none among ordinary pairs. The port answers with the nearest double
// and is one step away here; the test says so (An_angle_made_to_lie_half_way), so that a browser which has changed
// its mind shows up.
const SLIPS = [['4978c4463c6392b6', '46333691a4b6db5e'], ['e35dea59c97865ca', '60173516722851a3'], ['6a288fb90dcede66', 'e6ee11a4fc1f5210'],
  ['973e734c1bea1727', '9402a3a25c24e62f'], ['6e289972385f6b11', 'eafb5b7f437a87f6'], ['274f40d1785b38a6', 'aa8424b8c549d109'],
  ['96774e65540ff810', '99ae0af9619d4501'], ['3c84fe6662fbaa87', 'bfa7a50cc755e727']];

// Many more numbers than can be listed: made here and, by the same few steps, in the tests
// (ProwDxfTests.BulkNumber and BulkPair - change the two together), and held by one SHA-256
// for every BULK_BLOCK of them. Only whole-number steps and single +, -, x and / go into a
// number, so that both sides arrive at the same doubles.
const BULK_NUMBERS = 24000, BULK_PAIRS = 24000, BULK_BLOCK = 2000;
// Runs in the page.
function bulkInPage({ numbers, pairs, block }) {
  const f64 = new Float64Array(1), u32 = new Uint32Array(f64.buffer), u64 = new BigUint64Array(f64.buffer);
  const bits = x => { f64[0] = x; return u64[0].toString(16).padStart(16, '0'); };
  const any = (hi, lo) => {             // any double that is a number: the bits as they come, less the ones that say "not a number"
    if (((hi >>> 20) & 0x7ff) === 0x7ff) hi = (hi & ~0x40000000) >>> 0;
    u32[1] = hi; u32[0] = lo; return f64[0];
  };
  const P10 = [1, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11, 1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19, 1e20, 1e21, 1e22];
  const PT = 25.4 / 72, SCALES = [1, 20, 50, 113.32];
  const n4 = window.__page.n4;         // the page's own
  let s;
  const next = () => { s ^= s << 13; s >>>= 0; s ^= s >>> 17; s ^= s << 5; s >>>= 0; return s; };
  const number = i => {
    const a = next(), b = next(), c = next();
    switch (i % 4) {
      case 0: return any(a, b);
      case 1: {                        // a short decimal on a rounding edge
        const d = 1 + b % 5, k = (a % 3000) * P10[d] + c % P10[d], x = (k + 0.5) / P10[d];
        return c >= 2147483648 ? -x : x;
      }
      case 2: {                        // any size the exports could meet
        const m = a + b / 4294967296, e = c % 25 - 12;
        return e >= 0 ? m * P10[e] : m / P10[-e];
      }
      default:                         // a place on a sheet, in millimetres at a scale: (x - bx) * k
        return ((a % 240000) / 100 - (c % 240000) / 100) * (PT * SCALES[b % 4]);
    }
  };
  const pair = i => {
    const a = next(), b = next(), c = next(), d = next();
    switch (i % 8) {
      case 0: return [any(a, b), any(c, d)];
      case 1: case 5: return [(a % 20001 - 10000) / 10000, (b % 20001 - 10000) / 10000];       // directions as the data writes them
      case 2: case 6: return [(a % 480001 - 240000) / 100, (b % 480001 - 240000) / 100];       // from one place on a sheet to another
      case 3: return [(a - 2147483648) / P10[c % 16], (b - 2147483648) / P10[d % 16]];
      case 4: return [(a % 2001 - 1000) / P10[c % 8], (b % 2001 - 1000) / 1000];
      default: return [(a % 2001 - 1000) / 1000, (b % 2001 - 1000) / P10[c % 8]];
    }
  };
  const fixed = (x, d) => x.toFixed(d);
  const out = { numbers: [], pairs: [] };
  s = 0x1234abcd;
  for (let i = 0, lines = []; i < numbers; i++) {
    const x = number(i);
    lines.push([bits(x), String(x), fixed(x, 0), fixed(x, 1), fixed(x, 2), fixed(x, 3), fixed(x, 4), n4(x), bits(Math.round(x))].join(' '));
    if (lines.length === block || i + 1 === numbers) { out.numbers.push(lines.join('\n')); lines = []; }
  }
  s = 0x0badf00d;
  for (let i = 0, lines = []; i < pairs; i++) {
    const [y, x] = pair(i);
    lines.push([bits(y), bits(x), bits(Math.atan2(y, x)), bits(Math.hypot(y, x))].join(' '));
    if (lines.length === block || i + 1 === pairs) { out.pairs.push(lines.join('\n')); lines = []; }
  }
  return out;
}

// Texts as Number() and parseInt(text, 16) read them.
const STRINGS = ['', ' ', '12', ' 12 ', '\t\n12\r', '\u00a012\ufeff', '\u200b12', '0x1F', '0X1f', '0x', '0xg', '0b101', '0B11', '0o17', '0O7', '0b102', '1e', '1e+', '.5', '5.', '+.5e-3', '-.5',
  '- 5', '+-5', 'Infinity', '-Infinity', '+Infinity', 'infinity', 'Infinit', 'Infinityx', '12px', '1e400', '-1e400', '1e-400', '-1e-400', '1e22', '1e23', '9007199254740993',
  '9007199254740992', '0.1', '0.30000000000000004', '4.35', '1.7976931348623157e308', '1.7976931348623158e308', '1.7976931348623159e308', '4.9e-324', '2.4703282292062327e-324',
  '2.4703282292062328e-324', '5e-324', '2.2250738585072011e-308', '2.2250738585072012e-308', '123456789012345678901234567890', '0.000000000000000000000000000001', '1_0', '1,5',
  '\u0661\u0662', '..5', '5..', '5.e3', '.e3', '0x-1', '-0x10', '+0x10', '00012', '-0', '+0', '0.0', '-0.0e5', '1E3', '1e+3', '1e-3', 'ff', 'FF', '#ff0000', 'ff0000', 'fafafa', 'FFF',
  'zz', 'ed', '5B', ' 5b', '-5B', '0x5B', '12345', 'fffffffff', 'f00000000', '1000000', '-1', '1fffffffffffff', '20000000000001', '20000000000003', 'ffffffffffffffffffff',
  'x', '8.5', '1e3', '0.5', '- 1', 'undefined', 'null', 'NaN', '1e1000', '1e-1000', '0.' + '0'.repeat(400) + '1', '1' + '0'.repeat(400), '8.41e21', '1.5e21', '1e21', '0.1e-6', '123.456e-2',
  '179769313486231570814527423731704356798070567525844996598917476803157260780028538760589558632766878171540458953514382464234321326889464182768467546703537516986049910576551282076245490090389328944075868508455133942304583236903222948165808559332123348274797826204144723168738177180919299881250404026184124858368',
  '179769313486231580793728971405303415079934132710037826936173778980444968292764750946649017977587207096330286416692887910946555547851940402630657488671505820681908902000708383676273854845817711531764475730270069855571366959622842914819860834936475292719074168444365510704342711559699508093042880177904174497791',
  '179769313486231580793728971405303415079934132710037826936173778980444968292764750946649017977587207096330286416692887910946555547851940402630657488671505820681908902000708383676273854845817711531764475730270069855571366959622842914819860834936475292719074168444365510704342711559699508093042880177904174497792'];

// Texts typed into the page's "model scale" box.
const TYPED = ['', '20', ' 20', '20 ', '+20', '-20', '20.', '.5', '2.5', '2e1', '2E1', '2e+1', '2e-1', '2e', 'e2', '0x10', '0X1F', '0o17', '0b11', '1,5', 'Infinity', '+Infinity', 'NaN', '1e400',
  '-1e400', '1e-400', '007', '0.999', '1.0000000000000002', '33.337', '113.32', '1e21', '\u0663', '\uff12\uff10', '1_000', '1 000', '20\n', '\t20', '-0', '0', '00', '0e0', '.', '-', '-.5', '+.5',
  '5e', '5e+', '1.2.3', '1e1.5', '1e1e1', '0.1e3', '123456789012345678901234567890', '0.0000001', '1e309', '1.7976931348623157e308', '1.7976931348623159e308', '4e3', '1e2x', '20.e1', '.e3',
  '5.e3', '2.50', '1e+2', '1E-0', '12e0', '3.', '3.0', '+3.5', '1e1000', '1e-1000', '20\u00a0', '\ufeff20', '2e0003', '0002.5', '-2.5e1', '2.5e', '2.5e+', '--5', '5-', '1.5e1 ', 'twenty', '1.5e1',
  '-.5e1', '.5e1', '2.e', '2.e+1', '0.5.', '1e-', 'e', '-e1', '1E', '1e+-1', '9'.repeat(400)];

// Runs in the page: how the browser writes, reads and calculates.
function numbersInPage({ list, pairs, slips, strings, typed, names }) {
  const f64 = new Float64Array(1), u64 = new BigUint64Array(f64.buffer);
  const from = h => { u64[0] = BigInt('0x' + h); return f64[0]; };
  const bits = x => { f64[0] = x; return u64[0].toString(16).padStart(16, '0'); };
  const fixed = (x, d) => { try { return x.toFixed(d); } catch (e) { return 'error'; } };
  const { n4, S } = window.__page;     // the page's own
  // every character whose upper case holds one of the letters A to Z, lower-case a to z aside
  const upper = [];
  for (let cp = 0; cp <= 0x10ffff; cp++) {
    if (cp >= 0xd800 && cp <= 0xdfff) continue;
    const u = String.fromCodePoint(cp).toUpperCase();
    if (/[A-Z]/.test(u) && !(cp >= 65 && cp <= 90) && !(cp >= 97 && cp <= 122)) upper.push([cp.toString(16), [...u].map(c => c.codePointAt(0).toString(16)).join(' ')]);
  }
  for (let cp = 97; cp <= 122; cp++) if (String.fromCodePoint(cp).toUpperCase() !== String.fromCodePoint(cp - 32)) throw new Error('toUpperCase of ' + cp);
  // what trim() takes off, which has to be what \s is
  const space = [];
  for (let c = 0; c < 65536; c++) { const s = String.fromCharCode(c); if (!s.trim()) space.push(c.toString(16)); if (/\s/.test(s) !== !s.trim()) throw new Error('\\s and trim() disagree on ' + c); }
  const box = document.querySelector('#scaleN');
  return {
    pt: bits(25.4 / 72), twoPi: bits(2 * Math.PI), sqrt2: bits(Math.SQRT2), pi: bits(Math.PI),
    // bits, String(x), toFixed(0), (1), (2), (3), (4), the page's n4(x), Math.round(x)
    numbers: list.map(h => { const x = from(h); return [h, String(x), fixed(x, 0), fixed(x, 1), fixed(x, 2), fixed(x, 3), fixed(x, 4), n4(x), bits(Math.round(x))]; }),
    // a, b, Math.hypot(a, b), Math.atan2(a, b)
    pairs: pairs.map(([a, b]) => [a, b, bits(Math.hypot(from(a), from(b))), bits(Math.atan2(from(a), from(b)))]),
    // y, x, Math.atan2(y, x) - which is not the nearest double here
    slips: slips.map(([y, x]) => [y, x, bits(Math.atan2(from(y), from(x)))]),
    // text, Number(text), parseInt(text, 16)
    strings: strings.map(s => [s, bits(Number(s)), bits(parseInt(s, 16))]),
    // what was typed, what the page's handler then holds as the sheet's scale (#scaleN.oninput)
    scales: typed.map(s => { box.value = s; box.dispatchEvent(new Event('input')); return [s, bits(S.scaleN[S.cur])]; }),
    // scale, view, area or not, the page's fname()
    names: names.map(([scale, view, area]) => [scale, view, area, fname(S.cur, { scale, view, area: area ? [0, 0, 1, 1] : null })]),
    upper, space: space.join(' '),
  };
}

// ---------------------------------------------------------------- the run

(async () => {
  const browser = await chromium.launch();
  const out = { about: '', page: {}, all_sheets: [], dxf: [], textlists: [], sheets: [], snaps: [], numbers: null, bulk: null };
  const indexBytes = fs.readFileSync(INDEX);
  out.about = 'What the PRoW browser page of v1.9 saves, case by case. Made by tools/prow/dxf_golden.js from that page; ' +
    'tests/DCAutomate.Tests/ProwDxfTests.cs holds ProwDxf and ProwExport to it. Never edit by hand: run the script again.';
  out.page = { index_sha256: sha(indexBytes), browser: browser.version() };
  if (KEEP) fs.mkdirSync(KEEP, { recursive: true });
  fs.mkdirSync(WHOLE_DIR, { recursive: true });
  fs.writeFileSync(path.join(WHOLE_DIR, ODD_ID + '.json'), ODD_FILE);

  // every sheet as the page holds it once loaded: its views, its labels, its kinds of region
  let directions = [];
  {
    const { context, page, errors } = await open(browser, true);
    const got = await page.evaluate(async sheets => {
      const b64 = u8 => { let s = ''; for (let i = 0; i < u8.length; i += 0x8000) s += String.fromCharCode.apply(null, u8.subarray(i, i + 0x8000)); return btoa(s); };
      const all = [], dirs = new Map();
      for (const id of sheets) {
        const D = await loadSheet(id);
        for (const it of D.items) for (const t of it.tx) dirs.set(t.dx + ' ' + t.dy, [-t.dy, t.dx]);
        all.push({ id, items: D.items.length, views: (D.views || []).map(v => v.id), regions: D.regions,
          only_mask: D.items.map(it => it.onlyMask ? '1' : '0').join(''),
          labels: b64(new TextEncoder().encode(D.items.map(it => it.label).join('\n'))),
          listed: id === sheets[sheets.length - 1] ? D.items.map(it => it.label) : null });
      }
      return { all, dirs: [...dirs.values()] };
    }, SHEETS.concat(ODD_ID));
    if (errors.length) throw new Error('the page reported ' + errors.join(' | '));
    await context.close();
    for (const s of got.all) {
      const bytes = Buffer.from(s.labels, 'base64');
      const rec = { id: s.id, items: s.items, views: s.views, regions: s.regions, only_mask_sha256: sha(Buffer.from(s.only_mask, 'ascii')), labels_sha256: sha(bytes), labels_bytes: bytes.length };
      if (s.listed) { rec.only_mask = s.only_mask; rec.labels = s.listed; }
      out.sheets.push(rec);
    }
    directions = got.dirs.filter(d => d.every(v => typeof v === 'number'));
    const views = [];
    for (const s of got.all) for (const v of s.views) views.push({ name: v + ' view', sheet: s.id, via: 'view', view: v });
    CASES.splice(VIEW_CASES_AFTER, 0, ...views);
  }
  const names = new Set();
  for (const c of CASES) { if (names.has(c.name)) throw new Error('two cases are called ' + c.name); names.add(c.name); }
  for (const n of Object.keys(WHOLE)) if (!names.has(n) && !TEXTLISTS.some(t => t.name === n)) throw new Error('no case is called ' + n);

  const started = Date.now();
  const sheetDefaults = {};
  const POOL = 4;
  const results = new Array(CASES.length);
  let next = 0;
  const worker = async () => {
    for (;;) {
      const i = next++; if (i >= CASES.length) return;
      const c = CASES[i];
      const { context, page, errors } = await open(browser, c.sheet === ODD_ID);
      const pageCase = { sheet: c.sheet, view: c.view, then: c.then, th: c.th, off: c.off, area: c.area, model: c.model, scale: c.scale, base: c.base, tol: c.tol,
        out: c.out ? { [c.sheet]: c.out } : null, in: c.in ? { [c.sheet]: c.in } : null };
      const r = await page.evaluate(async cs => {
        await (0, eval)('(' + cs.apply + ')')(cs.c);
        const o = exportOpts(cs.c.sheet), b = buildDXF(cs.c.sheet, o);
        const u8 = new TextEncoder().encode(b.dxf);                  // the bytes the page's saveFiles() writes
        let s = ''; for (let i = 0; i < u8.length; i += 0x8000) s += String.fromCharCode.apply(null, u8.subarray(i, i + 0x8000));
        return { o, file: fname(cs.c.sheet, o), b64: btoa(s), chars: b.dxf.length, count: b.count };
      }, { c: pageCase, apply: applyCase.toString() });
      if (errors.length) throw new Error(c.name + ': the page reported ' + errors.join(' | '));
      await context.close();
      const bytes = Buffer.from(r.b64, 'base64');
      const rec = {
        name: c.name, sheet: c.sheet, via: c.via, view: c.view || null, then: c.then || null, th: c.th || 'cap', off: c.off || null, out: c.out || [], in: c.in || [],
        area: c.area || null, model: !!c.model, scale: c.scale != null ? c.scale : null, base: c.base || null, tol: c.tol || 0,
        options: { scale: r.o.scale, bx: r.o.bx, by: r.o.by, area: r.o.area, th: r.o.th, view: r.o.view || '' },
        file: r.file, sha256: sha(bytes), chars: r.chars, bytes: bytes.length, entities: r.count,
      };
      if (WHOLE[c.name]) { rec.whole = 'prow/' + WHOLE[c.name]; fs.writeFileSync(path.join(WHOLE_DIR, WHOLE[c.name]), bytes); }
      if (KEEP) fs.writeFileSync(path.join(KEEP, safe(c.name) + '.dxf'), bytes);
      if (c.via === 'sheet') sheetDefaults[c.sheet] = { file: r.file, bytes };
      results[i] = rec;
    }
  };
  await Promise.all(Array.from({ length: POOL }, worker));
  out.dxf = results;
  console.log(CASES.length + ' DXF cases in ' + ((Date.now() - started) / 1000).toFixed(1) + ' s');
  {                                    // a case shows something: its file is not the plain one, unless it says so
    const by = Object.fromEntries(results.map(r => [r.name, r]));
    for (const c of CASES) {
      const plain = c.view ? c.view + ' view' : c.sheet + ' sheet';
      if (c.name === plain || !by[plain]) continue;
      const equal = by[c.name].sha256 === by[plain].sha256;
      if (c.same && !equal) throw new Error('"' + c.name + '" should be the file of "' + plain + '" and is not');
      if (!c.same && equal) throw new Error('"' + c.name + '" is the same file as "' + plain + '": the case shows nothing');
    }
    const differ = (a, b) => { if (by[a].sha256 === by[b].sha256) throw new Error('"' + a + '" and "' + b + '" are the same file: one of them shows nothing'); };
    differ('S-0031 sheet, every layer', 'S-0031 sheet, every layer but the concrete regions');
    differ('S-0031 sheet, font size heights', 'S-0031 sheet, every layer');
    differ('S-9001 area that touches a corner', 'S-9001 area that just misses it');
    differ('S-9001 sheet, every layer', 'S-9001 sheet, only the regions\' own layers off');
  }

  // what the page's buttons save: one sheet, all sheets, the list of texts
  {
    const { context, page } = await open(browser);
    await page.evaluate(async id => { await openSheet(id, true); }, 'S-0030');
    const one = await download(page, '#exp-dxf');
    const want = sheetDefaults['S-0030'];
    if (one.name !== want.file || !one.data.equals(want.bytes)) throw new Error('"Export DXF" saved something else than buildDXF gave for S-0030');
    await context.close();
  }
  for (const t of ALL_SHEETS) {
    const { context, page, errors } = await open(browser, t.made_up ? 'only' : false);
    await page.evaluate(async cs => { await (0, eval)('(' + cs.apply + ')')(cs.c); }, { c: { th: t.th, off: t.off, out: t.out, in: t.in }, apply: applyCase.toString() });
    const all = await download(page, '#exp-all');
    if (errors.length) throw new Error(t.name + ': the page reported ' + errors.join(' | '));
    await context.close();
    if (!t.made_up && all.name !== 'PRoW-markups_all-sheets_1-1.zip') throw new Error('"All sheets" saved ' + all.name);
    if (t.name === 'all sheets') {
      for (const f of all.files) {
        const id = SHEETS.find(s => sheetDefaults[s].file === f.name);
        if (!id || !f.data.equals(sheetDefaults[id].bytes)) throw new Error('"All sheets" holds ' + f.name + ', which is not the sheet\'s own export');
      }
    }
    out.all_sheets.push({ name: t.name, made_up: !!t.made_up, th: t.th || 'cap', off: t.off || null, out: t.out || {}, in: t.in || {}, saved_as: all.name,
      files: all.files.map(f => ({ file: f.name, sha256: sha(f.data), bytes: f.data.length })) });
    if (KEEP) for (const f of all.files) fs.writeFileSync(path.join(KEEP, safe(t.name) + '__' + safe(f.name)), f.data);
  }
  console.log('"Export DXF" and "All sheets" (' + out.all_sheets.map(a => a.files.length).join(', ') + ' files) save what buildDXF gives');
  for (const t of TEXTLISTS) {
    const { context, page, errors } = await open(browser, t.made_up ? 'only' : false);
    await page.evaluate(async cs => { await (0, eval)('(' + cs.apply + ')')(cs.c); }, { c: { off: t.off, out: t.out, in: t.in }, apply: applyCase.toString() });
    const csv = await download(page, '#exp-csv');
    if (errors.length) throw new Error(t.name + ': the page reported ' + errors.join(' | '));
    await context.close();
    const rec = { name: t.name, made_up: !!t.made_up, off: t.off || null, out: t.out || {}, in: t.in || {}, file: csv.name, sha256: sha(csv.data), bytes: csv.data.length,
      rows: csv.data.toString('utf8').split('\r\n').length };
    if (WHOLE[t.name]) { rec.whole = 'prow/' + WHOLE[t.name]; fs.writeFileSync(path.join(WHOLE_DIR, WHOLE[t.name]), csv.data); }
    if (KEEP) fs.writeFileSync(path.join(KEEP, safe(t.name) + '.csv'), csv.data);
    out.textlists.push(rec);
  }

  // base points: where the page's snap lands for a click - sheet, x, y, how near counts, the layers not shown
  {
    const { context, page, errors } = await open(browser, true);
    out.snaps = await page.evaluate(async list => {
      const S = window.__page.S, res = [];
      for (const [sheet, x, y, tol, hidden] of list) {
        await openSheet(sheet, true);
        if (S.cur !== sheet) throw new Error('the page does not know the sheet ' + sheet);
        const shown = Object.assign({}, S.show);
        if (hidden) for (const k of Object.keys(S.show)) S.show[k] = !hidden.includes(k);
        const p = snapPoint(x, y, tol);
        for (const k of Object.keys(S.show)) S.show[k] = shown[k];
        res.push({ sheet, x, y, tol, hidden: hidden || null, to: p.map(v => +v.toFixed(3)) });
      }
      return res;
    }, SNAPS);
    if (errors.length) throw new Error('the page reported ' + errors.join(' | '));
    if (out.snaps.filter(s => s.to[0] !== +s.x.toFixed(3) || s.to[1] !== +s.y.toFixed(3)).length < 8) throw new Error('fewer than eight of the clicks snapped');
    await context.close();
  }

  // how the browser writes, reads and calculates numbers
  {
    const { context, page, errors } = await open(browser);
    out.numbers = await page.evaluate(numbersInPage, { list: numberBits(), pairs: pairBits(directions), slips: SLIPS, strings: STRINGS, typed: TYPED, names: NAMES });
    const bulk = await page.evaluate(bulkInPage, { numbers: BULK_NUMBERS, pairs: BULK_PAIRS, block: BULK_BLOCK });
    if (errors.length) throw new Error('the page reported ' + errors.join(' | '));
    out.bulk = { block: BULK_BLOCK, numbers: BULK_NUMBERS, pairs: BULK_PAIRS, numbers_sha256: bulk.numbers.map(b => sha(Buffer.from(b, 'ascii'))), pairs_sha256: bulk.pairs.map(b => sha(Buffer.from(b, 'ascii'))) };
    if (KEEP) { fs.writeFileSync(path.join(KEEP, 'bulk-numbers.txt'), bulk.numbers.join('\n') + '\n'); fs.writeFileSync(path.join(KEEP, 'bulk-pairs.txt'), bulk.pairs.join('\n') + '\n'); }
    await context.close();
  }

  await browser.close();
  const file = path.join(GOLDEN, 'prow-exports.json');
  const N = out.numbers;
  const lines = ['{', '"about": ' + JSON.stringify(out.about) + ',', '"page": ' + JSON.stringify(out.page) + ','];
  const list = (key, rows, last) => { lines.push('"' + key + '": ['); rows.forEach((r, i) => lines.push(JSON.stringify(r) + (i + 1 < rows.length ? ',' : ''))); lines.push(last ? ']' : '],'); };
  list('dxf', out.dxf);
  list('all_sheets', out.all_sheets);
  list('textlists', out.textlists);
  list('sheets', out.sheets);
  list('snaps', out.snaps);
  list('scales', N.scales);
  list('names', N.names);
  list('strings', N.strings);
  list('upper', N.upper);
  lines.push('"space": ' + JSON.stringify(N.space) + ',');
  lines.push('"bulk": {"block": ' + out.bulk.block + ', "numbers": ' + out.bulk.numbers + ', "pairs": ' + out.bulk.pairs + ',');
  lines.push('"numbers_sha256": ' + JSON.stringify(out.bulk.numbers_sha256) + ',', '"pairs_sha256": ' + JSON.stringify(out.bulk.pairs_sha256) + '},');
  lines.push('"numbers": {', '"pt": ' + JSON.stringify(N.pt) + ', "pi": ' + JSON.stringify(N.pi) + ', "two_pi": ' + JSON.stringify(N.twoPi) + ', "sqrt2": ' + JSON.stringify(N.sqrt2) + ',');
  list('numbers', N.numbers);
  list('pairs', N.pairs);
  list('slips', N.slips, true);
  lines.push('}', '}', '');
  fs.writeFileSync(file, lines.join('\n'));
  console.log('wrote ' + path.relative(ROOT, file) + ' (' + fs.statSync(file).size + ' bytes): ' + out.dxf.length + ' DXF cases, ' + out.all_sheets.length + ' times all sheets, ' +
    out.textlists.length + ' text lists, ' + out.snaps.length + ' clicks, ' + N.numbers.length + ' numbers, ' + N.pairs.length + ' pairs, ' + N.strings.length + ' texts, ' +
    N.scales.length + ' typed scales, ' + N.names.length + ' names, ' + BULK_NUMBERS + ' and ' + BULK_PAIRS + ' more by hash');
})().catch(e => { console.error(e); process.exit(1); });
