// Usage: node build-uc-docx.js <uc.json> <out.docx>
// JSON: { primaryActors, secondaryActors, createdBy, dateCreated, description,
//         preconditions: [..], postconditions: [..], basicFlow: [..],
//         alternativeFlows: [{ title, steps: [..] }] }
// Text may contain <i>..</i> for italic segments.
const fs = require('fs');
const {
  Document, Packer, Paragraph, TextRun, Table, TableRow, TableCell,
  WidthType, AlignmentType, BorderStyle, LevelFormat, VerticalAlign,
} = require('docx');

const [, , inPath, outPath] = process.argv;
const uc = JSON.parse(fs.readFileSync(inPath, 'utf8'));

const FONT = 'Calibri';
const SIZE = 22; // half-points = 11pt
const COLS = [1900, 2700, 1900, 2860]; // sum 9360 = A4 text width with 1" margins (approx)
const TOTAL = COLS.reduce((a, b) => a + b, 0);
const border = { style: BorderStyle.SINGLE, size: 4, color: '000000' };
const borders = { top: border, bottom: border, left: border, right: border };

function runs(text, extra = {}) {
  return String(text).split(/(<i>.*?<\/i>)/).filter(Boolean).map((part) => {
    const italic = part.startsWith('<i>');
    return new TextRun({ text: italic ? part.slice(3, -4) : part, font: FONT, size: SIZE, ...extra, italics: italic || extra.italics });
  });
}
const p = (text, opts = {}, runOpts = {}) => new Paragraph({ spacing: { before: 0, after: 0 }, ...opts, children: runs(text, runOpts) });

let listId = 0;
const numberingConfigs = [{
  reference: 'bullet',
  levels: [{ level: 0, format: LevelFormat.BULLET, text: '●', alignment: AlignmentType.LEFT,
    style: { paragraph: { indent: { left: 360, hanging: 270 } } } }],
}];
function numbered(items) {
  const ref = `num${listId++}`;
  numberingConfigs.push({
    reference: ref,
    levels: [{ level: 0, format: LevelFormat.DECIMAL, text: '%1.', alignment: AlignmentType.LEFT,
      style: { paragraph: { indent: { left: 720, hanging: 360 } } } }],
  });
  return items.map((t) => p(t, { numbering: { reference: ref, level: 0 } }));
}
const bullets = (items) => items.map((t) => p(t, { numbering: { reference: 'bullet', level: 0 } }));
const heading = (t) => p(t, {}, { bold: true, italics: true });

function cell(children, width, opts = {}) {
  return new TableCell({
    borders, width: { size: width, type: WidthType.DXA },
    margins: { top: 20, bottom: 20, left: 80, right: 80 },
    verticalAlign: VerticalAlign.TOP, children, ...opts,
  });
}
const label = (t, w = COLS[0]) => cell([p(t, { alignment: AlignmentType.RIGHT })], w);
const wide = (lbl, children) => new TableRow({ children: [label(lbl), cell(children, TOTAL - COLS[0], { columnSpan: 3 })] });

const altChildren = [];
for (const alt of uc.alternativeFlows || []) {
  altChildren.push(heading(alt.title), ...numbered(alt.steps));
}

const table = new Table({
  width: { size: TOTAL, type: WidthType.DXA },
  columnWidths: COLS,
  rows: [
    new TableRow({ children: [label('Primary Actors'), cell([p(uc.primaryActors || '')], COLS[1]), label('Secondary Actors', COLS[2]), cell([p(uc.secondaryActors || '')], COLS[3])] }),
    new TableRow({ children: [label('Created By'), cell([p(uc.createdBy || '')], COLS[1]), label('Date Created', COLS[2]), cell([p(uc.dateCreated || '')], COLS[3])] }),
    wide('Description', [p(uc.description || '')]),
    wide('Preconditions', bullets(uc.preconditions || [])),
    wide('Postconditions', bullets(uc.postconditions || [])),
    wide('Normal Sequence/Flow', [heading('Basic Flow'), ...numbered(uc.basicFlow || [])]),
    wide('Alternative Sequences/Flows', altChildren.length ? altChildren : [p('')]),
  ],
});

const doc = new Document({
  styles: { default: { document: { run: { font: FONT, size: SIZE } } } },
  numbering: { config: numberingConfigs },
  sections: [{ properties: { page: { margin: { top: 1440, bottom: 1440, left: 1440, right: 1100 } } }, children: [table] }],
});
Packer.toBuffer(doc).then((buf) => fs.writeFileSync(outPath, buf));
