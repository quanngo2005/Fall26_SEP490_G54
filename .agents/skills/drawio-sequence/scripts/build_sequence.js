#!/usr/bin/env node
// Build a draw.io UML sequence diagram from a JSON spec.
// Usage: node build_sequence.js <spec.json> <out.drawio>
// Spec format: see ../SKILL.md ("Spec format").
const fs = require('fs');

const [, , specPath, outPath] = process.argv;
if (!specPath || !outPath) {
  console.error('Usage: node build_sequence.js <spec.json> <out.drawio>');
  process.exit(1);
}
const spec = JSON.parse(fs.readFileSync(specPath, 'utf8'));

const ICON = { actor: 'umlActor', boundary: 'umlBoundary', control: 'umlControl', entity: 'umlEntity' };
const GAP = spec.spacing || 210;
const TOP = 60; // lifeline head y
const HEAD = 40;
const FILL = 'fillColor=#dae8fc;strokeColor=#6c8ebf;';

const esc = (s = '') =>
  String(s)
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/\n/g, '&lt;br&gt;');

const parts = spec.participants.map((p, i) => {
  const icon = ICON[p.type];
  const label = p.type === 'database' ? `«database»\n${p.name}` : p.name;
  return { ...p, i, icon, label, w: icon ? 40 : 160, cx: 120 + GAP * i };
});
const idx = Object.fromEntries(parts.map((p) => [p.id || p.name, p.i]));
const pi = (ref) => {
  if (!(ref in idx)) throw new Error(`Unknown participant "${ref}"`);
  return idx[ref];
};

const cells = [];
let n = 0;
const nid = () => `c${++n}`;
let y = TOP + HEAD + 40;
let stepNo = 0;
const span = parts.map(() => ({ min: Infinity, max: -Infinity }));
const touch = (i, yy) => {
  span[i].min = Math.min(span[i].min, yy);
  span[i].max = Math.max(span[i].max, yy);
};

const label = (s) => {
  if (s.return || spec.numbering === false || s.number === false) return s.text || '';
  return `${++stepNo}. ${s.text}`;
};

function message(s) {
  const a = pi(s.from);
  const b = pi(s.to);
  const lines = String(s.text || '').split('\n').length;
  y += 12 * (lines - 1);
  const style = s.return
    ? 'dashed=1;endArrow=open;endFill=0;'
    : s.async
      ? 'endArrow=open;endFill=0;'
      : 'endArrow=block;endFill=1;';
  cells.push(
    `<mxCell id="${nid()}" value="${esc(label(s))}" style="html=1;verticalAlign=bottom;labelBackgroundColor=#ffffff;fontSize=11;${style}" edge="1" parent="1"><mxGeometry relative="1" as="geometry"><mxPoint x="${parts[a].cx}" y="${y}" as="sourcePoint"/><mxPoint x="${parts[b].cx}" y="${y}" as="targetPoint"/></mxGeometry></mxCell>`,
  );
  touch(a, y);
  touch(b, y);
  y += 32;
}

function selfCall(s) {
  const a = pi(s.self);
  const x = parts[a].cx;
  const lines = String(s.text || '').split('\n').length;
  cells.push(
    `<mxCell id="${nid()}" value="${esc(label(s))}" style="html=1;align=left;spacingLeft=4;endArrow=block;endFill=1;rounded=0;fontSize=11;" edge="1" parent="1"><mxGeometry relative="1" as="geometry"><mxPoint x="${x + 5}" y="${y}" as="sourcePoint"/><mxPoint x="${x + 5}" y="${y + 25}" as="targetPoint"/><Array as="points"><mxPoint x="${x + 40}" y="${y}"/><mxPoint x="${x + 40}" y="${y + 25}"/></Array></mxGeometry></mxCell>`,
  );
  touch(a, y);
  touch(a, y + 25);
  y += 40 + 12 * (lines - 1);
}

function involved(steps, acc = new Set()) {
  for (const s of steps || []) {
    if (s.frame) {
      involved(s.steps, acc);
      (s.else || []).forEach((e) => involved(e.steps, acc));
    } else if (s.self !== undefined) acc.add(pi(s.self));
    else {
      acc.add(pi(s.from));
      acc.add(pi(s.to));
    }
  }
  return acc;
}

function text(x, yy, w, t) {
  cells.push(
    `<mxCell id="${nid()}" value="${esc(t)}" style="text;html=1;fontSize=10;whiteSpace=wrap;" vertex="1" parent="1"><mxGeometry x="${x}" y="${yy}" width="${w}" height="20" as="geometry"/></mxCell>`,
  );
}

function frame(s, depth) {
  const ids = [...involved([s, ...(s.else || [])].flatMap((f) => f.steps || []))];
  const lo = Math.min(...ids);
  const hi = Math.max(...ids);
  const pad = 40 - depth * 12;
  const x1 = parts[lo].cx - pad - 20;
  const x2 = parts[hi].cx + pad + 120;
  const y0 = y;
  const frameId = nid();
  cells.push(''); // placeholder, height known after children
  const slot = cells.length - 1;
  text(x1 + 55, y0 + 1, x2 - x1 - 60, s.guard ? `[${s.guard}]` : '');
  y += 38;
  run(s.steps, depth + 1);
  for (const e of s.else || []) {
    y += 2;
    cells.push(
      `<mxCell id="${nid()}" value="" style="endArrow=none;dashed=1;html=1;" edge="1" parent="1"><mxGeometry relative="1" as="geometry"><mxPoint x="${x1}" y="${y}" as="sourcePoint"/><mxPoint x="${x2}" y="${y}" as="targetPoint"/></mxGeometry></mxCell>`,
    );
    text(x1 + 5, y + 1, x2 - x1 - 10, `[${e.guard || 'else'}]`);
    y += 36;
    run(e.steps, depth + 1);
  }
  y += 8;
  cells[slot] =
    `<mxCell id="${frameId}" value="${esc(s.frame)}" style="shape=umlFrame;whiteSpace=wrap;html=1;width=50;height=22;fillColor=none;fontStyle=1;" vertex="1" parent="1"><mxGeometry x="${x1}" y="${y0}" width="${x2 - x1}" height="${y - y0}" as="geometry"/></mxCell>`;
  y += 22;
}

function run(steps, depth = 0) {
  for (const s of steps || []) {
    if (s.frame) frame(s, depth);
    else if (s.self !== undefined) selfCall(s);
    else message(s);
  }
}

run(spec.steps);

const bottom = y + 20;
const H = bottom - TOP;
const head = [];
parts.forEach((p) => {
  const style =
    'shape=umlLifeline;perimeter=lifelinePerimeter;html=1;container=1;collapsible=0;recursiveResize=0;outlineConnect=0;size=40;' +
    (p.icon ? `participant=${p.icon};verticalAlign=top;spacingTop=40;whiteSpace=nowrap;` : 'whiteSpace=wrap;') +
    FILL;
  head.push(
    `<mxCell id="L${p.i}" value="${esc(p.label)}" style="${style}" vertex="1" parent="1"><mxGeometry x="${p.cx - p.w / 2}" y="${TOP}" width="${p.w}" height="${H}" as="geometry"/></mxCell>`,
  );
  // Activation bar from first to last interaction (actors stay without one).
  const sp = span[p.i];
  if (p.type !== 'actor' && sp.min < Infinity && sp.max > sp.min) {
    head.push(
      `<mxCell id="A${p.i}" value="" style="html=1;points=[];fillColor=#ffffff;" vertex="1" parent="L${p.i}"><mxGeometry x="${p.w / 2 - 5}" y="${sp.min - TOP}" width="10" height="${sp.max - sp.min}" as="geometry"/></mxCell>`,
    );
  }
  // Footer: repeat the participant symbol so every lifeline has a visible end.
  const foot = p.icon
    ? `shape=${p.icon};verticalLabelPosition=bottom;verticalAlign=top;align=center;whiteSpace=nowrap;`
    : 'rounded=0;whiteSpace=wrap;';
  head.push(
    `<mxCell id="F${p.i}" value="${esc(p.label)}" style="${foot}html=1;${FILL}" vertex="1" parent="1"><mxGeometry x="${p.cx - p.w / 2}" y="${bottom}" width="${p.w}" height="40" as="geometry"/></mxCell>`,
  );
});

const width = parts[parts.length - 1].cx + 200;
const height = bottom + 110;
const sd = `<mxCell id="sd" value="${esc(`sd ${spec.title}`)}" style="shape=umlFrame;whiteSpace=wrap;html=1;width=${Math.min(
  60 + 7 * spec.title.length,
  width - 40,
)};height=26;fillColor=none;fontStyle=1;align=left;spacingLeft=6;" vertex="1" parent="1"><mxGeometry x="20" y="10" width="${width - 40}" height="${height - 20}" as="geometry"/></mxCell>`;

const xml =
  `<mxfile host="app.diagrams.net"><diagram id="seq" name="${esc(spec.title)}"><mxGraphModel grid="1" gridSize="10" page="1" pageWidth="${width}" pageHeight="${height}"><root><mxCell id="0"/><mxCell id="1" parent="0"/>` +
  sd +
  head.join('') +
  cells.join('') +
  '</root></mxGraphModel></diagram></mxfile>';
fs.writeFileSync(outPath, xml, 'utf8');
console.log(`Wrote ${outPath} (${parts.length} lifelines, ${stepNo} numbered steps)`);
