// Usage: node restore_test.js folder...   Each folder holds codes.txt and expected.png from "TestTool image".
// The codes are read from the PBM pictures by ZXing, joined in reverse order and compared pixel by pixel.
// Needs python3 with zxing-cpp and pillow.
const fs = require('fs'), path = require('path'), { execFileSync } = require('child_process');
const codec = require('../reader/codec.js');
const PY = `import sys,json,glob,zxingcpp
from PIL import Image
out=[]
for f in sorted(glob.glob(sys.argv[1]+'/*.pbm')):
    r=zxingcpp.read_barcodes(Image.open(f).convert('L')); out.append(next((x.text for x in r if x.text.startswith('QLI1:')), None))
json.dump(out,sys.stdout)`;
let failed = 0;
for (const folder of process.argv.slice(2)) {
  const expectedTexts = fs.readFileSync(path.join(folder, 'codes.txt'), 'utf8').trimEnd().split(/\r?\n/);
  const texts = JSON.parse(execFileSync('python3', ['-c', PY, folder], { maxBuffer: 1e9 }));
  let result;
  try {
    if (JSON.stringify(texts) !== JSON.stringify(expectedTexts)) throw new Error('a QR code was misread');
    const parts = [];
    for (const t of texts.reverse()) { const p = codec.parsePart(t); parts[p.index] = p; }
    const started = Date.now(), image = codec.restore(codec.join(parts.map(p => p.bytes), parts[0].id)), ms = Date.now() - started;
    const want = execFileSync('python3', ['-c', 'import sys;from PIL import Image;sys.stdout.buffer.write(Image.open(sys.argv[1]).convert("RGBA").tobytes())', path.join(folder, 'expected.png')], { maxBuffer: 1e9 });
    let worst = 0;
    for (let i = 0; i < want.length; i++) worst = Math.max(worst, Math.abs(want[i] - image.rgba[i]));
    if (want.length !== image.rgba.length || worst > (1)) throw new Error('pixels differ by ' + worst);
    result = `ok, ${texts.length} codes, largest pixel difference ${worst}, ${ms} ms`;
  } catch (e) { failed++; result = 'FAILED: ' + e.message; }
  console.log(path.basename(folder), result);
}
process.exit(failed ? 1 : 0);
