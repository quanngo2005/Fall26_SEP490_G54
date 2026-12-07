// Cross-platform Kroki PlantUML renderer + syntax & A4 ratio checker.
// Usage: node .claude/skills/diagram-g54/scripts/render.js <diagram.puml>
const fs = require('fs');

const pumlPath = process.argv[2];
if (!pumlPath) {
  console.error('Usage: node render.js <diagram.puml>');
  process.exit(2);
}
if (!pumlPath.endsWith('.puml')) {
  console.error(`Expected a .puml file, got: ${pumlPath}`);
  process.exit(2);
}

const base = pumlPath.slice(0, -'.puml'.length);
let source = fs.readFileSync(pumlPath, 'utf8');
const original = source;

// Normalize ~[guard] so PlantUML renders plain bracketed guards instead of [[links]].
source = source.replace(/^(\s*)(alt|opt|loop|else|group)\s+~\[(.*)\]$/gm, '$1$2 $3');
if (!source.includes('maxMessageSize')) {
  source = source.replace(
    /^skinparam sequenceMessageAlign left$/m,
    'skinparam sequenceMessageAlign left\nskinparam maxMessageSize 170',
  );
}
if (source !== original) {
  fs.writeFileSync(pumlPath, source, 'utf8');
}

async function fetchKroki(format, body) {
  const res = await fetch(`https://kroki.io/plantuml/${format}`, {
    method: 'POST',
    headers: { 'Content-Type': 'text/plain; charset=utf-8' },
    body,
  });
  const buf = Buffer.from(await res.arrayBuffer());
  if (!res.ok) {
    throw new Error(`Kroki ${format} failed (${res.status}): ${buf.toString('utf8').slice(0, 300)}`);
  }
  return buf;
}

function readPngSize(buf) {
  const sig = '89504e470d0a1a0a';
  if (buf.length < 24 || buf.subarray(0, 8).toString('hex') !== sig) {
    throw new Error('Rendered PNG output is not a valid PNG file.');
  }
  return {
    width: buf.readUInt32BE(16),
    height: buf.readUInt32BE(20),
  };
}

async function main() {
  const [pngBuf, svgBuf] = await Promise.all([fetchKroki('png', source), fetchKroki('svg', source)]);
  fs.writeFileSync(`${base}.png`, pngBuf);
  fs.writeFileSync(`${base}.svg`, svgBuf);

  const { width, height } = readPngSize(pngBuf);
  const ratio = height / width;
  const a4HeightCm = (17 * height) / width;
  const svgText = svgBuf.toString('utf8');
  const errorMatches = svgText.match(/Syntax Error|is ignored/g);
  const errors = errorMatches ? errorMatches.length : 0;

  console.log(
    `${base} ${width}x${height} ratio=${ratio.toFixed(2)} a4_height_cm=${a4HeightCm.toFixed(1)} errors=${errors}`,
  );
  if (ratio > 1.4) {
    console.log('TOO TALL: split this diagram');
  }
  if (errors > 0) {
    console.error('SVG contains PlantUML syntax or skinparam errors.');
    process.exit(1);
  }
}

main().catch((err) => {
  console.error(err.message || err);
  process.exit(1);
});
