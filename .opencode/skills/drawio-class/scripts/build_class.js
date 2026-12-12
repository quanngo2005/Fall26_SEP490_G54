#!/usr/bin/env node
// Builds a draw.io class diagram from a JSON spec.
// Usage: node build_class.js <spec.json> <out.drawio>
// Style mirrors docs/diagrams/TargetAllocationClassDiagram.drawio: swimlane boxes with
// attribute / divider / method compartments, Arial 13, white fill.
const fs = require('fs');

const [, , specPath, outPath] = process.argv;
if (!specPath || !outPath) {
  console.error('Usage: node build_class.js <spec.json> <out.drawio>');
  process.exit(1);
}

const spec = JSON.parse(fs.readFileSync(specPath, 'utf8'));

const FONT = 'fontSize=13;fontFamily=Arial;';
const LINE_H = 18; // one text row
const PAD = 8; // vertical padding of a compartment
const HEADER = 26; // plain class header
const HEADER_STEREO = 40; // header with <<stereotype>> line
const CHAR_W = 7.4; // average Arial 13 glyph width
const MIN_W = 240;
const GAP_X = spec.gapX ?? 140;
const GAP_Y = spec.gapY ?? 70;
const MARGIN = 40;

const xmlEsc = (s) =>
  String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
const htmlEsc = (s) => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
// A cell value is HTML; the HTML itself is then escaped into the XML attribute.
const cellValue = (html) => xmlEsc(html);
const lines = (arr) => (arr ?? []).map(htmlEsc).join('<br>');
const compartmentH = (arr) => (arr && arr.length ? arr.length * LINE_H + PAD : 26);

const classes = spec.classes.map((c) => {
  const header = c.stereotype ? HEADER_STEREO : HEADER;
  const longest = Math.max(
    (c.name ?? '').length + (c.stereotype ? 0 : 0),
    ...(c.attributes ?? []).map((l) => l.length),
    ...(c.methods ?? []).map((l) => l.length),
  );
  const w = c.w ?? Math.max(MIN_W, Math.ceil((longest * CHAR_W + 24) / 10) * 10);
  const attrsH = compartmentH(c.attributes);
  const methodsH = compartmentH(c.methods);
  return { ...c, header, w, attrsH, methodsH, h: header + attrsH + 1 + methodsH };
});

// Auto layout: `col` picks the column, `row` the order inside it (defaults: input order, column 0).
const colIndexes = [...new Set(classes.map((c) => c.col ?? 0))].sort((a, b) => a - b);
let cursorX = MARGIN;
for (const col of colIndexes) {
  const inCol = classes.filter((c) => (c.col ?? 0) === col).sort((a, b) => (a.row ?? 0) - (b.row ?? 0));
  const colW = Math.max(...inCol.map((c) => c.w));
  let cursorY = MARGIN;
  for (const c of inCol) {
    c.x = c.x ?? cursorX + Math.round((colW - c.w) / 2);
    c.y = c.y ?? cursorY;
    cursorY = c.y + c.h + GAP_Y;
  }
  cursorX += colW + GAP_X;
}

const byId = Object.fromEntries(classes.map((c) => [c.id, c]));
const cells = [];
let n = 2;
const nextId = () => `c${n++}`;

for (const c of classes) {
  const id = nextId();
  c.cellId = id;
  const title = c.stereotype
    ? `${htmlEsc(`<<${c.stereotype}>>`)}<br><b>${htmlEsc(c.name)}</b>`
    : `<b>${htmlEsc(c.name)}</b>`;
  const style =
    `swimlane;fontStyle=0;html=1;align=center;startSize=${c.header};collapsible=0;whiteSpace=wrap;fillColor=#ffffff;${FONT}`;
  cells.push(
    `<mxCell id="${id}" parent="1" style="${style}" value="${cellValue(title)}" vertex="1">` +
      `<mxGeometry x="${c.x}" y="${c.y}" width="${c.w}" height="${c.h}" as="geometry" /></mxCell>`,
  );
  const text = 'text;html=1;align=left;verticalAlign=top;spacingLeft=6;whiteSpace=wrap;' + FONT;
  let y = c.header;
  cells.push(
    `<mxCell id="${nextId()}" parent="${id}" style="${text}" value="${cellValue(lines(c.attributes))}" vertex="1">` +
      `<mxGeometry y="${y}" width="${c.w}" height="${c.attrsH}" as="geometry" /></mxCell>`,
  );
  y += c.attrsH;
  cells.push(
    `<mxCell id="${nextId()}" parent="${id}" style="line;html=1;strokeWidth=1;${FONT}" value="" vertex="1">` +
      `<mxGeometry y="${y}" width="${c.w}" height="1" as="geometry" /></mxCell>`,
  );
  y += 1;
  cells.push(
    `<mxCell id="${nextId()}" parent="${id}" style="${text}" value="${cellValue(lines(c.methods))}" vertex="1">` +
      `<mxGeometry y="${y}" width="${c.w}" height="${c.methodsH}" as="geometry" /></mxCell>`,
  );
}

// Edge kinds -> arrow styles, as used in the reference diagram.
const EDGE_STYLES = {
  dependency: 'endArrow=open;endSize=10;dashed=1;',
  realization: 'endArrow=block;endFill=0;endSize=12;dashed=1;',
  inheritance: 'endArrow=block;endFill=0;endSize=12;',
  association: 'endArrow=open;',
  aggregation: 'startArrow=diamondThin;startFill=0;startSize=14;endArrow=open;',
  composition: 'startArrow=diamondThin;startFill=1;startSize=14;endArrow=open;',
};

for (const e of spec.edges ?? []) {
  const s = byId[e.from];
  const t = byId[e.to];
  if (!s || !t) throw new Error(`Edge references unknown class: ${e.from} -> ${e.to}`);
  const kind = e.type ?? 'association';
  if (!EDGE_STYLES[kind]) throw new Error(`Unknown edge type: ${kind}`);
  const routing = e.routed === false ? '' : 'edgeStyle=orthogonalEdgeStyle;rounded=0;';
  const style = `${EDGE_STYLES[kind]}${routing}html=1;${FONT}`;
  cells.push(
    `<mxCell id="${nextId()}" edge="1" parent="1" source="${s.cellId}" target="${t.cellId}" style="${style}" value="${cellValue(htmlEsc(e.label ?? ''))}">` +
      `<mxGeometry relative="1" as="geometry" /></mxCell>`,
  );
}

const xml =
  `<mxfile host="app.diagrams.net"><diagram id="class" name="${xmlEsc(spec.title ?? 'Class diagram')}">` +
  `<mxGraphModel grid="0" page="1" gridSize="10" guides="1" tooltips="1" connect="1" arrows="1" fold="1" pageScale="1" pageWidth="1654" pageHeight="1169" math="0" shadow="0"><root>` +
  `<mxCell id="0" /><mxCell id="1" parent="0" />${cells.join('')}</root></mxGraphModel></diagram></mxfile>\n`;

fs.mkdirSync(require('path').dirname(outPath), { recursive: true });
fs.writeFileSync(outPath, xml);
console.log(`Wrote ${outPath} (${classes.length} classes, ${(spec.edges ?? []).length} relationships)`);
