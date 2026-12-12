// usage: node split.js <dsl> <outBase> <splitRegex> <label1> <label2>
const fs = require('fs');
const [dsl, outBase, re, l1, l2] = process.argv.slice(2);
if (!dsl || !outBase || !re || !l1 || !l2) {
  console.error('Usage: node split.js <dsl> <outBase> <splitRegex> <label1> <label2>');
  process.exit(2);
}
const lines = fs.readFileSync(dsl, 'utf8').split(/\r?\n/);
const header = lines.filter((l) => l.startsWith('@'));
const rest = lines.filter((l) => !l.startsWith('@'));
const idx = rest.findIndex((l) => new RegExp(re).test(l));
if (idx < 0) throw new Error('split point not found: ' + re);
const title = (l, n, label) => (l.startsWith('@title') ? `${l} - part ${n}/2 (${label})` : l);
const p1 = [...header.map((l) => title(l, 1, l1)), ...rest.slice(0, idx), 'note over Svc : continued in part 2/2'];
const p2 = [...header.map((l) => title(l, 2, l2)), 'note over Svc : continued from part 1/2 (request validated)', 'activate Ctrl', 'activate Svc', ...rest.slice(idx)];
fs.writeFileSync(`${outBase}-a.dsl`, p1.join('\n'), 'utf8');
fs.writeFileSync(`${outBase}-b.dsl`, p2.join('\n'), 'utf8');
