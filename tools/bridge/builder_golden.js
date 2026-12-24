// Makes the file tests/DCAutomate.Tests/BridgeBuilderTests.cs holds the Bridge Builder
// window's logic to: what pyMEP's builder page answers, step by step, in a browser.
//
// Up to v1.17 Bridges > Bridge Builder opened content/bridge/bridge_builder.html in the
// browser. From v1.18 it opens a window in Revit, and everything the page's script did is
// src/DCAutomate.Core/Lib/BridgeBuilder*.cs. This script opens the page itself in Chromium
// on a few made-up bridges (CASES) and does to it what somebody would - clicks on the
// drawings, choices in the rings, values typed, the panels, undo, the 3D view, a design
// file loaded - through the page's own handlers, never by rewriting the page. After every
// step it writes down what the page shows; the tests do the same steps on the class and
// compare.
//
// Run it from the repository's root (Node with Playwright and its Chromium; a few seconds):
//
//     node tools/bridge/builder_golden.js
//
// It writes tests/DCAutomate.Tests/Golden/bridge-builder.json: per case the data the page
// was opened on, and per step what was done (a shape by its place in its drawing, a ring
// choice by its place in the ring) and what changed on the page since the step before -
// the status line, the tiles, the design (the values that changed, under "design~"), the
// ring, the box, the panel (a settings panel's changed fields under "panel~"), the camera -
// with one SHA-1 per drawing over everything in it but its numbers: every shape's kind, its
// attributes and their order, its words and its tip. Where a step is marked "full" (and at
// each case's start) the numbers of every shape are written out as well, shape by shape in
// the order of its attributes, to a thousandth of a pixel.
//
// With BRIDGE_GOLDEN_KEEP=<folder> what the SHA-1s were taken over is written into that
// folder as text, one file per case; the tests then write what the class has beside it, so
// that a difference can be read and not only counted. Keep that folder out of the repository.
//
// A step is followed by the half second after which the page makes a change a step of undo;
// a step that starts with "!" is not (it is done at once, as when typing on).
//
// One thing of the page is changed for this, and it is not its script: the header and the row
// of tiles are kept to one line each (PIN). On the page a long status line or a second row of
// tiles makes the 3D view lower, and what Fit gives depends on the moment the page measures
// it. The class is told the room the 3D view has (V3Size); here that room stays the same, and
// the script stops if it does not.
//
// What a real pointer does and a made-up event does not is put back by hand here, the way
// Chromium does it: a press anywhere but on a ring choice takes the keyboard from the box a
// value is typed in (which takes the value), and a click on a shape that the page drew
// again in between is lost.
'use strict';
const fs = require('fs');
const os = require('os');
const path = require('path');
const crypto = require('crypto');
const { pathToFileURL } = require('url');
const { chromium } = require('playwright');

const ROOT = path.resolve(__dirname, '..', '..');
const PAGE = path.join(ROOT, 'content', 'bridge', 'bridge_builder.html');
const OUT = path.join(ROOT, 'tests', 'DCAutomate.Tests', 'Golden', 'bridge-builder.json');
const PLACEHOLDER = '/*__BRIDGE_DATA__*/null';
const NOW = '2026-01-02T03:04:05.678Z';
const PIN = 'header{flex-wrap:nowrap!important;height:42px}#status{white-space:nowrap;overflow:hidden;text-overflow:ellipsis;min-width:0}'
  + '.tiles{flex-wrap:nowrap!important;height:30px;overflow:hidden;white-space:nowrap}';
const KEEP = process.env.BRIDGE_GOLDEN_KEEP ? path.resolve(process.env.BRIDGE_GOLDEN_KEEP) : null;
const COVER = !!process.env.BRIDGE_GOLDEN_COVERAGE;     // list what of the page's script no step reached

// ---------------------------------------------------------------------------------------
// the made-up bridges
// ---------------------------------------------------------------------------------------
const MODEL = {
  framing_types: [
    { id: '101', name: 'UB : 203x133x25', depth_m: 0.2032 },
    { id: '102', name: 'SHS : 100x100x8', depth_m: 0.1 },
    { id: '103', name: 'CHS : 60.3x5', depth_m: 0.0603 },
    { id: '104', name: 'PFC : 150x75x18', depth_m: 0.15 },
    { id: '105', name: 'Angle : 70x70x7 <L> & "quoted"', depth_m: 0 },
  ],
  floor_types: [
    { id: '201', name: 'Deck plate 6mm', thickness_m: 0.006 },
    { id: '202', name: 'Timber 45mm', thickness_m: 0.045 },
    { id: '203', name: 'Thickness unknown', thickness_m: 0 },
  ],
  stiffener_types: [{ id: '301', name: 'Stiffener : Flat 80x8' }, { id: '302', name: 'Stiffener : Flat 100x10' }],
  railing_types: [{ id: '401', name: 'Handrail 1100mm' }, { id: '402', name: 'Parapet 1400mm' }],
  levels: [
    { id: '501', name: 'Level 0', elevation_m: 0 },
    { id: '502', name: 'Deck', elevation_m: 10.2 },
    { id: '503', name: 'Level 2', elevation_m: 14 },
  ],
};
const PLAIN = Object.assign({
  name: 'Bridge 1', model: 'Footbridge',
  frame: { z0: 10.2, z1: 10.2, span: 12, angle: 0, tL: 1.2, tR: -1.2, post_size: 0.2, post_size_t: 0.2, post_height: 1.5, origin: [100, 200], gradient: 0 },
  posts: { start: [{ id: 9001, label: 'P1' }, { id: 9002, label: 'P2' }], end: [{ id: 9003, label: 'P3' }, { id: 9004, label: 'P4' }] },
  shared_elev_m: 0,
  source: { start_ids: [9001, 9002], end_ids: [9003, 9004], labels: ['P1', 'P2', 'P3', 'P4'] },
  design: null,
}, MODEL);
const SLOPED = Object.assign({
  name: 'North footbridge', model: 'Station works',
  frame: { z0: 10.2, z1: 10.65, span: 17.35, angle: 0.3, tL: 1.75, tR: -1.25, post_size: 0.25, post_size_t: 0.15, post_height: 2.1, origin: [-40.5, 12.25], gradient: 0.45 / 17.35 },
  posts: { start: [], end: [] },
  shared_elev_m: 31.4,
  source: { start_ids: [11, 12], end_ids: [13, 14], labels: ['A', 'B', 'C', 'D'] },
  design: {
    truss: 'pratt', panel_mode: 'count', panels: 7, height_m: 1.8, level_start_m: 41.75, bracing: 'x', split_x: false,
    stringers_across: 2, stiffener_mode: 'count', stiffeners_across: 3, top_chord_pieces: [6, null, 4.5], bottom_chord_split_m: 5,
    chord_extension_m: 0.3, railing_width_m: 2.2, deck_end_m: 0.05, plan_bays: 9, brace_mirror_span: true, end_posts: true, level: '503',
    types: { floor: '202', top_chord: 101, bottom_chord: '104', vertical: '999', railing: '402', stiffener: '888', end_crossbeam: '104' },
    left_by_an_older_version: 'kept',
  },
}, MODEL);
const BARE = {
  name: '', model: 'Empty model',
  frame: { z0: 0, z1: 0.2, span: 6.4, angle: 1.2, tL: 0.9, tR: -0.9, post_size: 0.15, post_size_t: 0.15, post_height: 1.2, origin: [0, 0], gradient: 0.2 / 6.4 },
  posts: { start: [], end: [] }, shared_elev_m: 0, source: { start_ids: [1, 2], end_ids: [3, 4], labels: [] },
  framing_types: [], floor_types: [], stiffener_types: [], railing_types: [], levels: [], design: null,
};
// what an older Bridge Builder gave the page: no stiffener or railing types, no survey level, no source;
// a narrow bridge on posts that are not square, every level above them, and a design naming types the model lost
const OLD = {
  name: 'Old data',
  frame: { z0: 3, z1: 3, span: 8, angle: 0.5, tL: 0.4, tR: -0.4, post_size: 0.1, post_size_t: 0.3, post_height: 1.0, origin: [5, 5], gradient: 0 },
  framing_types: MODEL.framing_types, floor_types: MODEL.floor_types,
  levels: [{ id: 7, name: 'Roof', elevation_m: 50 }, { id: 8, name: 'Plant', elevation_m: 61.5 }],
  design: { types: { floor: '999', railing: '777', top_chord: '55', crossbeam: 102 }, stiffener_mode: 'count', stiffeners_across: 2 },
};
// a saved design that cannot be laid out: its top chord pieces are longer than the chord
const BROKEN = Object.assign({}, PLAIN, { name: 'Broken', design: { top_chord_pieces: [20, null], truss: 'howe', types: { floor: '202' } } });

// ---------------------------------------------------------------------------------------
// the steps
// ---------------------------------------------------------------------------------------
const elev = (o) => Object.assign({ in: 'elev' }, o), plan = (o) => Object.assign({ in: 'plan' }, o), sect = (o) => Object.assign({ in: 'sect' }, o);
const click = (sel) => ['click', sel], menu = (sel) => ['menu', sel], ring = (label) => ['ring', label];
const type = (text, how) => ['type', text, how || 'enter'], button = (id) => ['button', id], set = (id, value) => ['set', id, value];
const fast = (step) => ['!'].concat(step), full = (step) => ['full'].concat(step), only = (which, step) => ['full:' + which].concat(step);
const FILE_GOOD = JSON.stringify({
  kind: 'pymep-bridge', name: 'Loaded bridge',
  design: { truss: 'howe', panel_mode: 'angle', brace_angle_deg: 40, height_m: 1.6, bracing: 'none', stiffener_mode: 'spacing', stiffener_spacing_m: 0.35,
            types: { floor: '202', top_chord: '102', railing: '401' }, extra_key: [1, 2, { a: null }] },
});
const FILE_LONG = JSON.stringify({ kind: 'pymep-bridge', design: { top_chord_pieces: [20, null], types: { floor: '201', top_chord: '101', bottom_chord: '101' } } });
const FILE_OTHER = JSON.stringify({ kind: 'pymep-fence', name: 'No bridge', design: {} });
const FILE_PIECES = JSON.stringify({ kind: 'pymep-bridge', design: { top_chord_pieces: [3, null, 4], bottom_chord_pieces: [3, null], types: { floor: '201', top_chord: '101', bottom_chord: '101' } } });
const FILE_EMPTY = JSON.stringify({ kind: 'pymep-bridge' });
const FILE_SHORT = JSON.stringify({ kind: 'pymep-bridge', name: 'Short chords', design: { chord_extension_m: -0.3, truss: 'pratt' } });

const PLAIN_STEPS = [
  // the elevation's values
  click(elev({ title: '^panel length' })), type('3000'),
  click(elev({ title: '^truss height, bottom' })), type('1350'),
  click(elev({ title: '^deck top above' })), full(type('50')),
  click(elev({ title: "^the bottom chords' top of steel" })), type('-100'),
  click(elev({ title: "^the bottom chords' top of steel" })), type(''),
  click(elev({ title: '^end clearance' })), type('200'),
  click(elev({ title: '^where the top chords stop' })), ring('^To the post centre$'),
  click(elev({ title: '^where the top chords stop' })), ring('^Cutback at the face'), type('25'),
  click(elev({ title: '^where the bottom chords stop' })), ring('far face'),
  click(elev({ title: '^where the bottom chords stop' })), ['hub'],
  click(elev({ title: '^where the deck ends' })), type('150'),
  click(elev({ title: '^where the deck ends' })), type('', 'blur'),
  click(elev({ title: '^floor top at the start' })), type('10,35'),
  click(elev({ tag: 'rect', title: '^end posts' })), ring('^Type level'), type('10.6'),
  click(elev({ tag: 'rect', title: '^start posts' })), ring('^Use post base$'),
  click(elev({ tag: 'rect', title: '^end posts' })), ring('^Truss height'), type('1500'),
  click(elev({ title: '^floor top at the end' })), type('abc'),
  click(elev({ title: '^floor top at the end' })), type('', 'escape'),
  click(elev({ title: '^floor top at the end' })), only('elev', type('')),
  // a click with a box open: the box takes its value, and the click is lost when that drew the page again
  click(elev({ title: '^panel length' })), click(elev({ title: '^deck top above' })), click(elev({ title: '^deck top above' })), type('0'),
  click(elev({ title: '^end clearance' })), menu(elev({ title: '^panel length' })), type('2400'),
  // chord pieces
  click(elev({ tag: 'text', text: '^\\+$', nth: 0 })), type('3000'),
  click(elev({ tag: 'text', text: '^3000$' })), type('3500'),
  click(elev({ tag: 'text', text: ' var$' })), type('6000'),
  click(elev({ tag: 'text', text: ' var$' })), type('100'),
  click(elev({ tag: 'rect', title: '^typed piece' })), ring('^Make this variable$'),
  click(elev({ tag: 'rect', title: '^typed piece' })), ring('^Add split after'), type('2000'),
  menu(elev({ tag: 'text', text: '^2000$' })), ring('^Length'), type('1800'),
  click(elev({ tag: 'rect', title: '^typed piece', nth: 1 })), only('elev', ring('^Remove piece$')),
  click(elev({ tag: 'rect', title: '^variable piece' })), ring('^Length'), type('5000'),
  click(elev({ tag: 'rect', title: '^variable piece' })), ring('^Add split after'), type('900'),
  click(elev({ tag: 'text', text: '^900$' })), type('30000'),
  click(elev({ tag: 'rect', title: '^variable piece' })), ring('^Equal pieces'), type('4'),
  click(elev({ tag: 'rect', title: '^typed piece' })), ring('^One piece$'),
  click(elev({ tag: 'rect', title: '^variable piece', nth: 1 })), ring('^Add split'), type('2500'),
  menu(elev({ tag: 'rect', title: '^variable piece', nth: 1 })), ring('^Equal pieces'), type('5'),
  click(elev({ tag: 'rect', title: '^variable piece', nth: 0 })), ring('^Equal pieces'), type('6'),
  click(elev({ tag: 'rect', title: '^variable piece', nth: 0 })), ring('^Family'), ['find', 'shs 100'], ['enter'], ['closepop'],
  click(elev({ tag: 'text', text: '^\\+$', nth: 1 })), type('1,5', 'blur'),
  // the members' rings
  click(elev({ tag: 'line', title: '^Top chord' })), ring('^Add split'), type('2.5'),
  menu(elev({ tag: 'line', title: '^Top chord' })), ring('^Ends'), ring('^To the post face$'),
  click(elev({ tag: 'line', title: '^Bottom chord' })), ring('^Cutback at posts'), type('15'),
  click(elev({ tag: 'line', title: '^Diagonal' })), ring('^Truss type'),
  click(elev({ tag: 'line', title: '^Diagonal' })), ring('^End clearance'), type('0'),
  click(elev({ tag: 'polygon' })), ring('^Railing'), ['pick', 'Handrail'],
  ['key', 'Escape'],
  menu(elev({ tag: 'polygon' })), ring('^Revit level'), ['level', 2], full(['pick', 'Timber']), ['pick', 'unknown'],
  click(elev({ tag: 'polygon' })), ring('^Deck ends'), type('-50'),
  click(elev({ tag: 'polygon' })), ring('^Family'), ['find', 'plate'], ['find', 'zzz'], ['find', ''], ['pick', 'Deck plate'],
  // the plan
  click(plan({ tag: 'line', title: '^Cross beam' })), ring('^Cross beams between'), type('6'),
  click(plan({ tag: 'line', title: '^Cross beam' })), ring('^X bracing$'),
  click(plan({ tag: 'line', title: '^Plan bracing' })), ring('^Whole X pieces$'),
  click(plan({ tag: 'line', title: '^Plan bracing' })), ring('^Split X at centre$'),
  click(plan({ tag: 'line', title: '^Cross beam' })), ring('^Beams between'), full(type('2')),
  click(plan({ tag: 'line', title: '^Beam between' })), ring('^One more$'),
  click(plan({ tag: 'line', title: '^Beam between' })), ring('^One fewer$'),
  click(plan({ tag: 'line', title: '^Beam between' })), ring('^Family'), ['pick', 'CHS'],
  click(plan({ tag: 'line', title: '^Plan bracing' })), ring('^Single diagonals$'),
  click(plan({ tag: 'line', title: '^Plan bracing' })), ring('^Bays per diagonal'), type('3'),
  click(plan({ tag: 'line', title: '^Plan bracing' })), ring('^Mirror along the span$'),
  click(plan({ tag: 'line', title: '^Plan bracing' })), ring('^Mirror across$'),
  click(plan({ tag: 'line', title: '^Plan bracing' })), ring('^Unmirror along the span$'),
  click(plan({ tag: 'line', title: '^Plan bracing' })), ring('^No bracing$'),
  click(plan({ tag: 'line', title: '^End cross beam' })), ring('^Family'), ['pick', 'PFC'],
  click(plan({ tag: 'line', title: '^End cross beam' })), ring('^Cross beams\\.\\.\\.'), ['pick', 'UB'],
  click(plan({ tag: 'line', title: '^End cross beam' })), ring('^Same as the cross beams$'),
  click(plan({ tag: 'line', title: '^Cross beam' })), ring('^End cross beams'), ['pick', 'same as'],
  click(plan({ tag: 'line', title: '^Deck stiffener' })), ring('^Spacing'), type('400'),
  click(plan({ tag: 'line', title: '^Deck stiffener' })), ring('^One more$'),
  click(plan({ tag: 'line', title: '^Deck stiffener' })), ring('^One fewer$'),
  click(plan({ tag: 'line', title: '^Deck stiffener' })), ring('^End gap'), type('50'),
  click(plan({ title: '^stiffener spacing, line to line' })), type('600'),
  click(plan({ tag: 'line', title: '^Deck stiffener' })), ring('^No stiffeners$'),
  ['key', 'undo'],
  click(plan({ title: '^cross beams between the end ones' })), type('0'),
  click(plan({ title: '^cross beams between the end ones' })), type('4.4'),
  click(plan({ tag: 'text', text: '^clearance ' })), type('20'),
  click(plan({ tag: 'rect', title: '^Deck' })), ['hub'],
  menu(plan({ tag: 'text', text: 'cross beams - ' })),
  button('mirSpan'), button('mirAcross'), button('mirSpan'), only('plan', button('mirAcross')),
  // the section
  click(sect({ tag: 'rect', title: '^Top chord' })), ring('^Family'), ['find', 'ub'], ['enter'],
  click(sect({ tag: 'rect', title: '^Bottom chord', nth: 1 })), ['hub'],
  click(sect({ tag: 'rect', title: '^Cross beam' })), ring('^Single diagonals$'),
  click(sect({ tag: 'line', title: '^Plan bracing' })), ring('^Bays per diagonal'), type('1'),
  click(sect({ tag: 'rect', title: '^Beam between' })), ring('^Beams between'), type('1'),
  click(sect({ tag: 'rect', title: '^Deck stiffener' })), ring('^Family'), ['pick', 'Flat 100x10'], ['pick', '^\\(none\\)$'], ['pick', 'Flat 80x8'],
  click(sect({ tag: 'line', title: '^Railing' })), ring('^Width'), type('2000'),
  click(sect({ title: '^railing width' })), type('1900'),
  click(sect({ tag: 'line', title: '^Railing' })), ring('^Width'), type(''),
  click(sect({ tag: 'text', text: '^railing inset' })), type('150'),
  click(sect({ tag: 'line', title: '^Railing' })), ring('^No railing$'),
  click(sect({ tag: 'line', title: '^no railing' })), ['pick', 'Parapet'], ['closepop'],
  click(sect({ tag: 'rect', title: '^Deck' })), ring('^Railing'), ['pick', '^\\(none\\)$'],
  click(sect({ tag: 'text', text: '^no railing' })), ['pick', 'Handrail'],
  click(sect({ title: '^truss height - click' })), type('1400'),
  click(sect({ title: '^stiffener spacing, line to line - click to type it$' })), only('plan+sect', type('350')),
  click(sect({ tag: 'line', cls: 'hit', nth: 1 })), ['hub'],
  // the settings panel
  button('settings'),
  set('sp_mode', 'count'), set('sp_mode', 'length'), set('sp_bays', '4'), set('sp_bays', ''), set('sp_bays', '2.5'), set('sp_level', '501'),
  fast(set('sp_tcut', '2')), fast(set('sp_tcut', '20')), fast(set('sp_cut', '15')), fast(set('sp_boff', '120')), set('sp_ins', '120'),
  set('sp_tcut', '-5'), set('sp_tcut', 'abc'), set('sp_tcut', '5.'), set('sp_tcut', '.5'), set('sp_tcut', '1e1'), set('sp_tcut', '+3'),
  set('sp_tcut', '1.e1'), set('sp_tcut', '00012'), set('sp_tcut', '1e400'), set('sp_str', '2.9'), set('sp_str', '1e1'), set('sp_str', '0'),
  set('sp_tend', 'outer'), set('sp_bend', 'centre'), set('sp_posts', true), set('sp_bb', '3'), set('sp_bb', '0'), set('sp_bb', '2.7'),
  set('sp_mspan', true), set('sp_macross', true), set('sp_splitx', false), set('sp_str', '2'), set('sp_str', '-1'),
  set('sp_smode', 'count'), set('sp_ssp', '450'), set('sp_stiff', '4'), set('sp_gap', '80'), set('sp_gap', '-20'),
  set('sp_rail', '402'), set('sp_rw', '1800'), set('sp_rw', '50'), set('sp_rw', ''), only('plan+sect', set('sp_rail', 'none')),
  ['closepop'], button('settings'), ['key', 'Escape'], button('settings'), click(elev({ title: '^panel length' })), type('2400', 'escape'),
  // undo and redo
  button('undo'), button('undo'), ['key', 'undo'], button('redo'), ['key', 'redo'], ['key', 'redo2'], button('redo'), button('redo'), button('redo'),
  button('undo'), click(plan({ tag: 'text', text: '^clearance ' })), type('10'), button('redo'),
  // every truss type
  only('elev+v3', ['truss', 'warren_verticals']), only('elev+v3', ['truss', 'pratt']), only('elev', ['truss', 'howe']), only('elev+v3', ['truss', 'x']), only('elev+sect+v3', ['truss', 'vierendeel']), ['truss', 'warren'],
  click(sect({ tag: 'line', title: '^Diagonal' })), ring('^Truss type'),
  // the 3D view
  button('fit3d'), only('v3', button('under3d')), full(button('iso3d')),
  ['v3hover', { role: 'top_chord' }], ['v3hover', { empty: true }],
  ['v3click', { role: 'diagonal' }, {}], only('v3', ['v3click', { role: 'crossbeam' }, {}]), ['v3click', { empty: true }, {}],
  ['v3click', { role: 'bottom_chord' }, { button: 2 }], ring('^Ends'), ['hub'],
  ['v3click', { role: 'railing' }, { ctrl: true }], ['hub'],
  ['wheel', { middle: true }, -1500],           // closer on the deck's middle, so that it shows clear of the members under it
  ['v3hover', { deck: true }], ['v3click', { deck: true }, {}], ['v3click', { deck: true }, { button: 2 }], ring('^Deck ends'), type('', 'escape'),
  button('fit3d'),
  ['v3click', { empty: true }, { button: 2 }], only('v3', ring('^Side$')),
  ['v3click', { empty: true }, { button: 2 }], ring('^From below$'),
  ['v3click', { empty: true }, { ctrl: true }], ring('^Iso$'),
  ['v3click', { empty: true }, { button: 2 }], ring('^Fit$'),
  ['v3drag', { x: 200, y: 200 }, { x: 260, y: 170 }, {}], ['v3drag', { x: 200, y: 200 }, { x: 202, y: 201 }, {}],
  ['v3drag', { x: 100, y: 300 }, { x: 140, y: 280 }, { shift: true }], only('v3', ['v3drag', { x: 300, y: 100 }, { x: 250, y: 160 }, { button: 2 }]),
  ['v3drag', { x: 150, y: 150 }, { x: 600, y: 150 }, {}], ['v3drag', { x: 150, y: 150 }, { x: 150, y: 420 }, { button: 1 }],
  ['wheel', { x: 220, y: 240 }, -300], ['wheel', { x: 20, y: 30 }, 500], ['wheel', { x: 220, y: 240 }, -9000], only('v3', ['wheel', { x: 220, y: 240 }, 90000]),
  button('fit3d'),
  // a box open while the 3D view is turned: the box stays open, and what is typed in it is still taken
  click(elev({ title: '^panel length' })), ['v3drag', { x: 200, y: 200 }, { x: 240, y: 180 }, {}], ['wheel', { x: 220, y: 240 }, -200],
  ['v3click', { empty: true }, { button: 2 }], ring('^Side$'), type('2600'),
  click(elev({ title: '^panel length' })), ['v3click', { role: 'top_chord' }, {}], ['v3click', { empty: true }, { button: 2 }], ['hub'],
  click(elev({ title: '^panel length' })), ['v3click', { empty: true }, { button: 2 }], ['key', 'Escape'],
  click(elev({ title: '^panel length' })), type('2500'), button('fit3d'),
  // the name, the design file, Load and Defaults
  ['save'], ['name', '  Footbridge North / 2 (rev B)  '], ['save'], ['name', '   '], ['save'],
  ['name', 'Q "x" \\ \u00e9 \u2713 \u0007 </x> \ud83c\udf09'], ['save'], ['name', 'Bridge_7-a'], ['save'],
  ['load', 'bridge_Loaded_bridge.json', FILE_GOOD], ['save'], button('undo'), button('redo'),
  ['load', 'fence.json', FILE_OTHER], ['load', 'long.json', FILE_LONG], click(elev({ title: '^panel length' })), type('2000'), button('undo'), button('undo'),
  button('reset'), button('undo'),
  // what is too small to build, one panel, a deck below the post base
  button('reset'),
  click(elev({ title: '^panel length' })), type('300'),
  click(elev({ title: '^panel length' })), only('elev+plan', type('20000')),
  click(elev({ title: '^truss height, bottom' })), type('900'),
  click(elev({ title: '^deck top above' })), type('-30'),
  click(elev({ title: '^where the top chords stop' })), ring('^Cutback at the face'), type('0'),
  click(elev({ tag: 'rect', title: '^start posts' })), ring('^Type level'), type('10.4'),
  button('reset'),
  // stiffeners that do not fit, and a single line of them
  click(plan({ tag: 'line', title: '^Deck stiffener' })), ring('^Spacing'), type('5000'),
  button('settings'), set('sp_ssp', '500'), set('sp_ssp', '0'), set('sp_ssp', '250'), set('sp_bays', '0'), ['closepop'],
  click(plan({ tag: 'line', title: '^Deck stiffener' })), ring('^End gap'), type('3000'),
  button('undo'),
  button('settings'), set('sp_smode', 'count'), only('plan+sect', set('sp_stiff', '1')), set('sp_stiff', '0'), set('sp_stiff', '3'), ['closepop'],
  // chord pieces: the variable one typed, and what its neighbours give
  ['load', 'pieces.json', FILE_PIECES],
  click(elev({ tag: 'text', text: ' var$', nth: 0 })), type('6000'),
  click(elev({ tag: 'text', text: '^3390$' })), type('700'),
  click(elev({ tag: 'text', text: ' var$', nth: 0 })), only('elev', type('9500')),
  click(elev({ tag: 'text', text: ' var$', nth: 0 })), type('11000'),
  click(elev({ tag: 'text', text: ' var$', nth: 1 })), type('9500'),
  click(elev({ tag: 'text', text: ' var$', nth: 1 })), type('8000'),
  click(elev({ tag: 'text', text: '^\\+$', nth: 0 })), type('1000'),
  click(elev({ tag: 'rect', title: '^variable piece', nth: 1 })), ring('^Equal pieces'), type('99'),
  click(elev({ tag: 'rect', title: '^variable piece', nth: 1 })), ring('^Family'), ['closepop'],
  click(elev({ tag: 'rect', title: '^variable piece', nth: 1 })), ring('^Add split'), type('3000'),
  click(elev({ tag: 'rect', title: '^typed piece', nth: -1 })), only('elev', ring('^Remove piece$')),
  // designs from files: nothing in it, chords typed short, the panels by the diagonals' angle
  ['load', 'empty.json', FILE_EMPTY], ['save'],
  ['load', 'short.json', FILE_SHORT], click(elev({ title: '^an older design typed a chord extension' })), type('250'),
  ['load', 'bridge_Loaded_bridge.json', FILE_GOOD], only('elev', ['truss', 'warren']), ['truss', 'vierendeel'], ['truss', 'x'],
  click(elev({ title: '^panel length' })), type('2000'),
  click(plan({ tag: 'line', title: '^End cross beam' })), ring('^Family'), ['pick', 'PFC'],
  click(plan({ tag: 'line', title: '^End cross beam' })), ring('^Family'), ['closepop'],
];
const SLOPED_STEPS = [
  click(elev({ tag: 'line', title: '^Vertical' })), ['hub'],
  click(plan({ tag: 'line', title: '^Deck stiffener' })), ['hub'],
  click(elev({ title: '^floor top at the end' })), type('42.3'),
  click(elev({ title: '^an older design typed a chord extension' })), full(type('')),
  click(elev({ title: '^floor top at the start' })), type(''),
  click(elev({ tag: 'rect', title: '^variable piece' })), ring('^Family'), ['closepop'],
  click(elev({ tag: 'rect', title: '^typed piece', nth: -1 })), ring('^Equal pieces'), type('5'),
  click(plan({ title: '^stiffener spacing, line to line' })), type('300'),
  click(plan({ tag: 'line', title: '^End cross beam' })), ring('^Same as the cross beams$'),
  button('settings'), set('sp_stiff', '2'), set('sp_bays', ''), set('sp_mode', 'length'), only('plan+v3', set('sp_splitx', true)), ['closepop'],
  click(sect({ title: '^railing width' })), type(''),
  ['truss', 'x'], full(button('under3d')), ['v3click', { role: 'stiffener' }, { button: 2 }], ring('^One more$'),
  ['save'], button('reset'), ['save'], button('undo'), button('undo'), button('undo'),
];
const BARE_STEPS = [
  click(elev({ tag: 'line', title: '^Top chord' })), ring('^Family'), ['find', 'x'], ['enter'], ['closepop'],
  click(elev({ tag: 'polygon' })), ring('^Revit level'), ['closepop'],
  click(sect({ tag: 'line', title: '^no railing' })), ['pick', 'no types'], ['closepop'],
  button('settings'), only('elev+plan', set('sp_bays', '3')), ['closepop'],
  ['save'], button('reset'), button('undo'),
];
const NODATA_STEPS = [
  click(elev({ title: '^panel length' })), only('elev+v3', type('3200')), ['save'], ['truss', 'pratt'], button('undo'), button('reset'),
];
const OLD_STEPS = [
  click(elev({ tag: 'polygon' })), ring('^Railing'), ['closepop'],
  click(elev({ tag: 'polygon' })), ring('^Revit level'), ['level', 1], ['closepop'],
  click(elev({ tag: 'line', title: '^Top chord' })), ['hub'],
  click(plan({ tag: 'line', title: '^Cross beam' })), ring('^Family'), ['closepop'],
  button('settings'), set('sp_level', '7'), set('sp_stiff', '2'), ['closepop'],
  ['save'], ['name', ''], ['save'],
  only('elev+plan+sect', click(sect({ title: '^truss height - click' }))), type('1200'),
  ['v3click', { role: 'top_chord' }, { button: 2 }], ['hub'],
  button('reset'), ['save'],
];
const BROKEN_STEPS = [
  ['v3hover', { x: 100, y: 100 }], ['v3click', { x: 100, y: 100 }, {}], ['v3drag', { x: 100, y: 100 }, { x: 180, y: 140 }, {}],
  ['wheel', { x: 100, y: 100 }, -200], button('fit3d'), button('under3d'),
  ['v3click', { x: 100, y: 100 }, { button: 2 }], ring('^Side$'),
  button('settings'), set('sp_tcut', '20'), set('sp_mode', 'count'), ['closepop'],
  ['save'], button('mirSpan'), ['truss', 'pratt'],
  button('undo'), button('undo'), button('redo'),
  // Defaults goes back to the design the page was opened on, which is this one; a design from a file can be laid out
  button('reset'), button('undo'), button('redo'), ['key', 'undo'], ['key', 'undo'], ['key', 'undo'],
  full(['load', 'bridge_Loaded_bridge.json', FILE_GOOD]), ['v3hover', { role: 'top_chord' }],
  button('undo'), only('elev+v3', button('redo')), ['save'],
];
// what a number box of the page holds for what is put into it (the settings panel's boxes are such)
// What an arrow key does in a number box: asked of the browser with real keys, in boxes made like the
// settings panel's (min or none, step, and the value the box is made with - where the steps are counted
// from when it has no min). [min, step, made with, typed, up, held after].
const STEP_BOXES = [[0, 1, ''], [0, 1, '3'], [0, 5, '0'], [0, 5, '25'], [0, 10, '0'], [1, 1, '1'], [1, 1, '2'], [0, 50, '500'], [0, 50, ''],
  [null, 10, '100'], [null, 10, '103'], [null, 10, '0'], [null, 10, '-25']];
const STEP_TYPED = ['', '10', '12', '7.5', '5', '0', '-3', '0.1', '1e2', '103', '-0.7', '999999', '2.5', '1', '-10', '50'];
async function numberStep(page) {
  const rows = [];
  await page.evaluate(() => { const d = document.createElement('div'); d.id = '__steps'; d.style.cssText = 'position:fixed;left:0;top:0;z-index:99'; document.body.appendChild(d); });
  for (const box of STEP_BOXES) {
    for (const typed of STEP_TYPED) {
      for (const up of [true, false]) {
        await page.evaluate(([min, step, made]) => {
          const d = document.getElementById('__steps');
          d.innerHTML = '<input type="number"' + (min === null ? '' : ' min="' + min + '"') + ' step="' + step + '" value="' + made + '">';
          const i = d.firstChild; i.focus(); i.select();
        }, box);
        await page.keyboard.press('Delete');
        if (typed) await page.keyboard.type(typed);
        const before = await page.evaluate(() => document.getElementById('__steps').firstChild.value);
        if (before !== typed) throw new Error('the box would not take ' + JSON.stringify(typed) + ' (it holds ' + JSON.stringify(before) + ')');
        await page.keyboard.press(up ? 'ArrowUp' : 'ArrowDown');
        rows.push([box[0], box[1], box[2], typed, up, await page.evaluate(() => document.getElementById('__steps').firstChild.value)]);
      }
    }
  }
  await page.evaluate(() => { document.getElementById('__steps').remove(); document.activeElement && document.activeElement.blur && document.activeElement.blur(); });
  return rows;
}
const NUMBER_BOX = ['', '5', '5.', '.5', '-.5', '-3', '+3', ' 7', '7 ', '1e2', '1E3', '1e-2', '1e+2', '1e', 'e5', '-', '.', '--1', '1.2.3', '1,5', '0x10',
  'abc', 'Infinity', 'NaN', '00012', '1_000', '12px', '-0', '1e400', '0.1e1', '5.0', '\u0663', '1.e2'];
const CASES = [
  { name: 'plain', data: PLAIN, steps: PLAIN_STEPS },
  { name: 'sloped', data: SLOPED, steps: SLOPED_STEPS },
  { name: 'bare', data: BARE, steps: BARE_STEPS },
  { name: 'nodata', data: null, steps: NODATA_STEPS },
  { name: 'old', data: OLD, steps: OLD_STEPS },
  { name: 'broken', data: BROKEN, steps: BROKEN_STEPS },
];

// ---------------------------------------------------------------------------------------
// what runs in the page
// ---------------------------------------------------------------------------------------
/* global $, design, selected, cam, prims, editDone, EDIT, POP, RADIAL, V3, designText, pick3d */
function lib() {
  const NUM = new Set(['x', 'y', 'x1', 'y1', 'x2', 'y2', 'width', 'height', 'rx', 'stroke-width', 'font-size', 'opacity']);
  const r3 = (v) => Math.round(v * 1e3) / 1e3;
  const svgs = { elev: $('elev'), plan: $('plan'), sect: $('sect'), v3: $('v3') };
  const ownText = (e) => { let s = null; for (const c of e.childNodes) if (c.nodeType === 3) s = (s || '') + c.nodeValue; return s; };
  const title = (e) => { const t = e.querySelector(':scope > title'); return t ? t.textContent : null; };
  const numbers = (e) => {
    const out = [];
    for (const at of e.attributes) {
      if (at.name === 'points') at.value.split(/[ ,]+/).forEach((v) => out.push(r3(Number(v))));
      else if (NUM.has(at.name)) out.push(r3(parseFloat(at.value)));
    }
    return out;
  };
  const canon = (e) => {
    const parts = [];
    for (const at of e.attributes) parts.push(at.name + '=' + (at.name === 'points' || NUM.has(at.name) ? '#' : at.value));
    return e.tagName + '\u0001' + parts.join('\u0002') + '\u0001' + (ownText(e) || '') + '\u0001' + (title(e) || '');
  };
  const find = (sel) => {
    if (sel.i !== undefined) return sel.i;
    const rt = sel.text !== undefined ? new RegExp(sel.text) : null, ri = sel.title !== undefined ? new RegExp(sel.title) : null, hits = [];
    Array.from(svgs[sel.in].children).forEach((e, i) => {
      if (sel.tag && e.tagName !== sel.tag) return;
      if (sel.cls && !e.classList.contains(sel.cls)) return;
      if (rt && !rt.test(ownText(e) || '')) return;
      if (ri && !ri.test(title(e) || '')) return;
      hits.push(i);
    });
    const n = sel.nth || 0, at = n < 0 ? hits.length + n : n;
    if (at < 0 || at >= hits.length) throw new Error('no shape for ' + JSON.stringify(sel) + ' (' + hits.length + ' found)');
    return hits[at];
  };
  const r1 = (v) => Math.round(v * 10) / 10;
  // a click is at whole pixels: Chromium gives a mouse event no fractions
  const centre = (e) => { const r = e.getBoundingClientRect(); return [Math.round(r.left + r.width / 2), Math.round(r.top + r.height / 2)]; };
  const down = (target, x, y, button, shift) => target.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, cancelable: true, clientX: x, clientY: y, button: button || 0, shiftKey: !!shift, pointerId: 1 }));
  // A press takes the keyboard from the box - but not one on a ring choice or in the 3D view, where the
  // page cancels the press, and the box stays open under it (asked of Chromium with a real pointer:
  // box open, press in the 3D view, type on, Enter - the value typed is taken).
  const press = (target, x, y, button, shift) => { down(target, x, y, button, shift); if (document.activeElement === EDIT) EDIT.blur(); };
  const option = (sel, what) => {
    if (typeof what === 'number') return what;
    const re = new RegExp(what), i = Array.from(sel.options).findIndex((o) => re.test(o.textContent));
    if (i < 0) throw new Error('no line ' + what + ' in ' + Array.from(sel.options).map((o) => o.textContent).join(' | '));
    return i;
  };
  const v3point = (t) => {
    if (t.x !== undefined) return [t.x, t.y];
    if (t.empty) return [5, 5];
    if (t.middle) { const d = prims.filter((p) => p.kind === 'poly')[0]; return [r1(d.pts.reduce((a, q) => a + q[0], 0) / 4), r1(d.pts.reduce((a, q) => a + q[1], 0) / 4)]; }
    if (t.deck) {
      // a point of the deck with no member within reach (the page picks a member first)
      const d = prims.filter((p) => p.kind === 'poly')[0], xs = d.pts.map((q) => q[0]), ys = d.pts.map((q) => q[1]);
      const box = V3.getBoundingClientRect();
      const x0 = Math.max(10, Math.min.apply(null, xs)), x1 = Math.min(box.width - 10, Math.max.apply(null, xs));
      const y0 = Math.max(10, Math.min.apply(null, ys)), y1 = Math.min(box.height - 10, Math.max.apply(null, ys));
      for (let i = 1; i < 60; i++) for (let j = 1; j < 60; j++) { const p = [r1(x0 + (x1 - x0) * i / 60), r1(y0 + (y1 - y0) * j / 60)]; if (pick3d(p) === d) return p; }
      throw new Error('no point of the deck is clear of the members in the 3D view');
    }
    const of = prims.filter((p) => p.m && p.m.role === t.role).sort((a, b) => (a.m.key < b.m.key ? -1 : a.m.key > b.m.key ? 1 : 0));
    const p = of[t.nth || 0];
    if (!p) throw new Error('no member of role ' + t.role + ' in the 3D view');
    return [r1((p.a[0] + p.b[0]) / 2), r1((p.a[1] + p.b[1]) / 2)];
  };
  const pointer = (kind, x, y, o) => { const r = V3.getBoundingClientRect(); V3.dispatchEvent(new PointerEvent(kind, { bubbles: true, cancelable: true, clientX: r.left + x, clientY: r.top + y, button: (o && o.button) || 0, shiftKey: !!(o && o.shift), ctrlKey: !!(o && o.ctrl), pointerId: 1 })); };
  V3.setPointerCapture = function () { };          // a made-up pointer cannot be captured

  function act(step) {
    const kind = step[0];
    switch (kind) {
      case 'click': case 'menu': {
        const sel = step[1], i = find(sel), e = svgs[sel.in].children[i], c = centre(e), right = kind === 'menu';
        press(e, c[0], c[1], right ? 2 : 0);
        if (right) { const now = svgs[sel.in].children[i]; if (now) now.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: c[0], clientY: c[1], button: 2 })); return ['menu', sel.in, i, c[0], c[1]]; }
        if (!e.isConnected) return ['click', sel.in, i, c[0], c[1], 'lost'];        // drawn again under the pointer: no click
        e.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, clientX: c[0], clientY: c[1] }));
        return ['click', sel.in, i, c[0], c[1]];
      }
      case 'ring': {
        const items = Array.from(RADIAL.querySelectorAll('[data-ri]')), re = new RegExp(step[1]), i = items.findIndex((b) => re.test(b.textContent));
        if (i < 0) throw new Error('no ring choice ' + step[1] + ' in ' + items.map((b) => b.textContent).join(' | '));
        down(items[i], 0, 0); items[i].click(); return ['ring', i];
      }
      case 'hub': { const h = RADIAL.querySelector('.rhub'); if (!h) throw new Error('no ring is open'); press(h, 0, 0); h.click(); return ['hub']; }
      case 'type': {
        if (!editDone) throw new Error('no box is open to type ' + step[1] + ' into');
        EDIT.value = step[1];
        if (step[2] === 'blur') EDIT.blur(); else EDIT.dispatchEvent(new KeyboardEvent('keydown', { key: step[2] === 'escape' ? 'Escape' : 'Enter', bubbles: true, cancelable: true }));
        return ['type', step[1], step[2]];
      }
      case 'truss': { const t = $('truss'); press(t, 0, 0); t.value = step[1]; t.dispatchEvent(new Event('change', { bubbles: true })); return step; }
      case 'button': { const b = $(step[1]), r = b.getBoundingClientRect(); press(b, 0, 0); b.click(); return ['button', step[1], r.left, r.bottom]; }
      case 'set': {
        const f = POP.querySelector('#' + step[1]);
        if (!f) throw new Error('no field ' + step[1] + ' - is the settings panel open?');
        press(f, 0, 0);
        if (f.type === 'checkbox') { f.checked = !!step[2]; f.dispatchEvent(new Event('change', { bubbles: true })); }
        else if (f.tagName === 'SELECT') { f.value = step[2]; f.dispatchEvent(new Event('change', { bubbles: true })); }
        else { f.value = step[2]; f.dispatchEvent(new Event('input', { bubbles: true })); }
        return step;
      }
      case 'find': { const f = POP.querySelector('#pp_find'); press(f, 0, 0); f.value = step[1]; f.dispatchEvent(new Event('input', { bubbles: true })); return step; }
      case 'pick': { const s = POP.querySelector('#pp_type'), i = option(s, step[1]); press(s, 0, 0); s.selectedIndex = i; s.dispatchEvent(new Event('change', { bubbles: true })); return ['pick', i]; }
      case 'enter': { POP.querySelector('#pp_find').dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true })); return step; }
      case 'level': { const s = POP.querySelector('#pp_level'); press(s, 0, 0); s.selectedIndex = step[1]; s.dispatchEvent(new Event('change', { bubbles: true })); return step; }
      case 'closepop': { const x = POP.querySelector('.x'); press(x, 0, 0); x.click(); return step; }
      case 'key': {
        const k = step[1];
        if (k === 'Escape') (document.activeElement === EDIT ? EDIT : document.body).dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true }));
        else document.body.dispatchEvent(new KeyboardEvent('keydown', { key: k === 'undo' ? 'z' : k === 'redo' ? 'y' : 'Z', ctrlKey: true, shiftKey: k === 'redo2', bubbles: true, cancelable: true }));
        return step;
      }
      case 'load': {
        const input = $('file'), Real = window.FileReader;
        press($('load'), 0, 0);
        Object.defineProperty(input, 'files', { value: [{ name: step[1] }], configurable: true });
        window.FileReader = function () { const me = this; this.readAsText = function () { me.result = step[2]; me.onload(); }; };
        try { input.dispatchEvent(new Event('change')); } finally { window.FileReader = Real; delete input.files; }
        return step;
      }
      case 'name': { $('name').value = step[1]; return step; }
      case 'save': return step;
      case 'v3hover': { const p = v3point(step[1]); pointer('pointermove', p[0], p[1]); return ['v3hover', p[0], p[1]]; }
      case 'v3click': {
        const p = v3point(step[1]), o = step[2] || {};
        pointer('pointerdown', p[0], p[1], o);
        pointer('pointerup', p[0], p[1], o);
        return ['v3click', p[0], p[1], o.button || 0, !!o.ctrl, !!o.shift];
      }
      case 'v3drag': {
        const a = v3point(step[1]), b = v3point(step[2]), o = step[3] || {};
        pointer('pointerdown', a[0], a[1], o);
        pointer('pointermove', (a[0] + b[0]) / 2, (a[1] + b[1]) / 2, o); pointer('pointermove', b[0], b[1], o); pointer('pointerup', b[0], b[1], o);
        return ['v3drag', a[0], a[1], b[0], b[1], o.button || 0, !!o.shift];
      }
      case 'wheel': {
        // a wheel event is a mouse event: at whole pixels of the page
        const p = v3point(step[1]), r = V3.getBoundingClientRect(), cx = Math.round(r.left + p[0]), cy = Math.round(r.top + p[1]);
        V3.dispatchEvent(new WheelEvent('wheel', { bubbles: true, cancelable: true, clientX: cx, clientY: cy, deltaY: step[2] }));
        return ['wheel', cx - r.left, cy - r.top, step[2]];
      }
    }
    throw new Error('no such step: ' + JSON.stringify(step));
  }

  function panel() {
    if (POP.style.display !== 'block') return null;
    const lines = (s) => Array.from(s.options).map((o) => (o.disabled ? [o.value, o.textContent, true] : [o.value, o.textContent]));
    const fam = POP.querySelector('.fam');
    if (fam) {
      const s = POP.querySelector('#pp_type'), lv = POP.querySelector('#pp_level');
      return {
        kind: 'family', heading: POP.querySelector('h3').textContent, cur: POP.querySelector('.cur').textContent, find: POP.querySelector('#pp_find').placeholder,
        size: s.size, at: s.selectedIndex, lines: lines(s), hints: Array.from(POP.querySelectorAll('.hint')).map((h) => h.textContent),
        levels: lv ? lines(lv) : null, level: lv ? lv.selectedIndex : null,
      };
    }
    return {
      kind: 'settings',
      fields: Array.from(POP.querySelectorAll('label')).map((l) => {
        const f = l.querySelector('input, select'), check = f.type === 'checkbox', hint = check ? null : l.querySelector('span');
        return {
          id: f.id, label: check ? l.querySelector('span').textContent : l.childNodes[0].nodeValue.trim(), hint: hint ? hint.textContent : null,
          kind: check ? 'check' : f.tagName === 'SELECT' ? 'select' : 'number', value: check ? f.checked : f.value, ph: f.placeholder || null,
          lines: f.tagName === 'SELECT' ? lines(f) : null,
        };
      }),
    };
  }

  function snap(what) {
    const st = $('status'), r6 = (v) => Math.round(v * 1e6) / 1e6, out = {};
    out.status = [st.textContent, !!st.querySelector('.warn')];
    out.tiles = Array.from($('tiles').children).map((d) => { const b = d.querySelector('b'); return b ? [b.textContent, d.textContent.slice(b.textContent.length)] : ['!', d.textContent]; });
    out.undo = [!$('undo').disabled, $('undo').title];
    out.redo = [!$('redo').disabled, $('redo').title];
    out.name = $('name').value;
    out.truss = $('truss').value;
    out.design = JSON.stringify(design);
    out.selected = selected;
    out.mirror = [$('mirSpan').classList.contains('on'), $('mirAcross').classList.contains('on')];
    out.info = $('info3d').textContent;
    out.cursor = V3.style.cursor;
    out.cam = [cam.az, cam.el, cam.s, cam.px, cam.py, cam.cx, cam.cy, cam.cz].map(r6);
    out.ring = null;
    if (RADIAL.style.display === 'block') {
      const hub = RADIAL.querySelector('.rhub');
      out.ring = {
        at: [parseFloat(RADIAL.style.left), parseFloat(RADIAL.style.top)], r: parseFloat(RADIAL.querySelector('.ring').style.width) / 2, hub: hub.textContent, top: parseFloat(hub.style.top),
        items: Array.from(RADIAL.querySelectorAll('[data-ri]')).map((b) => [b.textContent, parseFloat(b.style.left), parseFloat(b.style.top)]),
      };
    }
    out.edit = editDone ? [EDIT.value, EDIT.placeholder, EDIT.title] : null;
    out.panel = panel();
    out.canon = {};
    for (const k in svgs) out.canon[k] = Array.from(svgs[k].children).map(canon).join('\n');
    if (what.save) {
      const real = Date.prototype.toISOString;
      Date.prototype.toISOString = function () { return window.__now; };
      try { const d = designText(); out.saved = [d.name, d.text]; } finally { Date.prototype.toISOString = real; }
    }
    if (what.full) { out.numbers = {}; for (const k of what.full) out.numbers[k] = Array.from(svgs[k].children).map(numbers); }
    const now = V3.getBoundingClientRect();
    if (now.left !== r.left || now.top !== r.top || now.width !== r.width || now.height !== r.height) throw new Error('the 3D view moved or changed its size: ' + [r.left, r.top, r.width, r.height] + ' before, ' + [now.left, now.top, now.width, now.height] + ' now');
    return out;
  }
  const r = V3.getBoundingClientRect();
  window.__g = { act: act, snap: snap, v3: [r.left, r.top, r.width, r.height] };
}

// ---------------------------------------------------------------------------------------
async function main() {
  const template = fs.readFileSync(PAGE, 'utf8');
  if (template.indexOf(PLACEHOLDER) < 0) throw new Error('the page has no data placeholder');
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'bridge-builder-'));
  const browser = await chromium.launch();
  const out = { about: 'What content/bridge/bridge_builder.html answers, step by step - written by tools/bridge/builder_golden.js; do not edit by hand.', now: NOW, cases: [] };
  let steps = 0, fulls = 0, covered = null;
  try {
    for (const c of CASES) {
      const file = path.join(tmp, c.name + '.html');
      fs.writeFileSync(file, template.replace(PLACEHOLDER, () => JSON.stringify(c.data).replace(/<\//g, '<\\/')).replace('</head>', '<style>' + PIN + '</style></head>'));
      const context = await browser.newContext({ viewport: { width: 1500, height: 950 }, deviceScaleFactor: 1 });
      const page = await context.newPage();
      const errors = [];
      page.on('pageerror', (e) => errors.push(String(e)));
      if (COVER) await page.coverage.startJSCoverage({ resetOnNavigation: false });
      await page.clock.install({ time: new Date('2026-01-02T03:00:00Z') });
      await page.goto(pathToFileURL(file).href);
      await page.clock.pauseAt(new Date('2026-01-02T03:01:00Z'));
      await page.evaluate('window.__now = ' + JSON.stringify(NOW) + '; (' + lib.toString() + ')()');
      const prev = {};
      let kept = '';
      const delta = (s, label) => {
        const d = {};
        if (KEEP) kept += '== ' + label + '\n';
        for (const k of Object.keys(s)) {
          if (k === 'canon') {
            const sig = {};
            for (const g of Object.keys(s.canon)) {
              const h = crypto.createHash('sha1').update(s.canon[g], 'utf8').digest('hex').slice(0, 16) + ':' + (s.canon[g] === '' ? 0 : s.canon[g].split('\n').length);
              if (prev['sig.' + g] !== h) { sig[g] = h; prev['sig.' + g] = h; }
              if (KEEP) kept += '-- ' + g + '\n' + s.canon[g].replace(/\u0001/g, ' | ').replace(/\u0002/g, ' ; ') + '\n';
            }
            if (Object.keys(sig).length) d.sig = sig;
            continue;
          }
          if (k === 'numbers' || k === 'saved') { d[k] = s[k]; continue; }
          const j = JSON.stringify(s[k]);
          if (prev[k] === j) continue;
          let whole = true;
          if (k === 'design' && prev.design !== undefined) {
            // the same values in the same order: only the ones that changed
            const was = JSON.parse(JSON.parse(prev.design)), now = JSON.parse(s.design);
            if (JSON.stringify(Object.keys(was)) === JSON.stringify(Object.keys(now))) {
              const ch = {};
              for (const key of Object.keys(now)) if (JSON.stringify(was[key]) !== JSON.stringify(now[key])) ch[key] = now[key];
              d['design~'] = ch;
              whole = false;
            }
          }
          if (k === 'panel' && prev.panel !== undefined) {
            const was = JSON.parse(prev.panel), now = s.panel;
            if (was && now && was.kind === 'settings' && now.kind === 'settings' && was.fields.length === now.fields.length) {
              const ch = [];
              let same = true;
              now.fields.forEach((f, i) => {
                const w = was.fields[i];
                if (JSON.stringify(Object.assign({}, w, { value: 0 })) !== JSON.stringify(Object.assign({}, f, { value: 0 }))) same = false;
                else if (w.value !== f.value) ch.push([f.id, f.value]);
              });
              if (same) { d['panel~'] = ch; whole = false; }
            }
          }
          if (whole) d[k] = s[k];
          prev[k] = j;
        }
        return d;
      };
      const ALL = ['elev', 'plan', 'sect', 'v3'];
      if (!out.numberBox) out.numberBox = await page.evaluate((texts) => texts.map((t) => { const i = document.createElement('input'); i.type = 'number'; i.value = t; return [t, i.value]; }), NUMBER_BOX);
      if (!out.numberStep) out.numberStep = await numberStep(page);
      const one = { name: c.name, data: c.data, v3: await page.evaluate('window.__g.v3'), start: delta(await page.evaluate((w) => window.__g.snap(w), { full: ALL }), 'start'), steps: [] };
      fulls++;
      for (let step of c.steps) {
        let quick = false, whole = null;
        while (step[0] === '!' || /^full/.test(step[0])) { if (step[0] === '!') quick = true; else whole = step[0] === 'full' ? ALL : step[0].slice(5).split('+'); step = step.slice(1); }
        let did;
        try { did = await page.evaluate((s) => window.__g.act(s), step); }
        catch (e) {
          if (process.env.BRIDGE_GOLDEN_DEBUG) console.error(await page.evaluate('JSON.stringify({cam: cam, v3: window.__g.v3, deck: prims.filter(function(p){ return p.kind === "poly"; }).map(function(p){ return p.pts; }), design: design})'));
          throw new Error(c.name + ', step ' + (one.steps.length + 1) + ' ' + JSON.stringify(step).slice(0, 120) + ': ' + e.message.split('\n')[0]);
        }
        await page.clock.runFor(1);                       // what the page put off to "at once" (a ring's choice)
        if (!quick) await page.clock.runFor(600);         // the half second after which a change is a step of undo
        const s = await page.evaluate((w) => window.__g.snap(w), { save: step[0] === 'save', full: whole });
        const rec = { do: did, then: delta(s, 'step ' + (one.steps.length + 1) + ': ' + JSON.stringify(did)) };
        if (quick) rec.quick = true;
        one.steps.push(rec);
        steps++;
        if (whole) fulls++;
        if (errors.length) throw new Error(c.name + ', step ' + one.steps.length + ' ' + JSON.stringify(step).slice(0, 120) + ': the page threw ' + errors[0]);
      }
      out.cases.push(one);
      if (COVER) {
        for (const entry of await page.coverage.stopJSCoverage()) {
          if (!/\.html$/.test(entry.url) || !entry.source || entry.source.indexOf('function render()') < 0) continue;
          // the script as this case ran it holds the case's data where the page has its placeholder:
          // what ran is kept by its place in the page as it is in the repository
          const src = entry.source, filled = JSON.stringify(c.data).replace(/<\//g, '<\\/');
          const ref = src.replace(filled, PLACEHOLDER), head = ref.indexOf(PLACEHOLDER), shift = filled.length - PLACEHOLDER.length;
          if (head < 0 || ref.length !== src.length - shift) throw new Error('the data was not found in the script that ran');
          if (!covered) covered = { src: ref, hit: new Uint8Array(ref.length) };
          const mine = new Uint8Array(src.length).fill(1);
          // the innermost range decides: ranges come outermost first within a function
          for (const f of entry.functions) for (const r of f.ranges) mine.fill(r.count > 0 ? 1 : 0, r.startOffset, r.endOffset);
          for (let i = 0; i < src.length; i++) {
            if (!mine[i]) continue;
            if (i < head) covered.hit[i] = 1; else if (i >= head + filled.length) covered.hit[i - shift] = 1; else covered.hit.fill(1, head, head + PLACEHOLDER.length);
          }
        }
      }
      if (KEEP) { fs.mkdirSync(KEEP, { recursive: true }); fs.writeFileSync(path.join(KEEP, c.name + '.page.txt'), kept); }
      await context.close();
    }
  } finally {
    await browser.close();
    fs.rmSync(tmp, { recursive: true, force: true });
  }
  if (covered) {
    // the stretches of the page's script that never ran, with the line of the page each starts on
    const head = template.indexOf(covered.src.slice(0, 200));
    const line0 = head < 0 ? 0 : template.slice(0, head).split('\n').length - 1;
    let i = 0, n = 0;
    while (i < covered.src.length) {
      if (covered.hit[i]) { i++; continue; }
      let j = i;
      while (j < covered.src.length && !covered.hit[j]) j++;
      const text = covered.src.slice(i, j).replace(/\s+/g, ' ').trim();
      if (text.length > 3) { console.log('never ran, line ' + (line0 + covered.src.slice(0, i).split('\n').length) + ': ' + text.slice(0, 230)); n++; }
      i = j;
    }
    console.log(n + ' stretches of the page never ran');
  }
  fs.mkdirSync(path.dirname(OUT), { recursive: true });
  fs.writeFileSync(OUT, JSON.stringify(out) + '\n');
  console.log('wrote ' + path.relative(ROOT, OUT) + ': ' + out.cases.length + ' cases, ' + steps + ' steps, ' + fulls + ' with every shape, ' + Math.round(fs.statSync(OUT).size / 1024) + ' KB');
}
main().catch((e) => { console.error(String(e && e.stack || e)); process.exit(1); });
