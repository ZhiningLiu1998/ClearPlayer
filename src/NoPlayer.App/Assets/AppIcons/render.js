// Regenerate the ICO files from the SVGs in this directory: node <this directory>/render.js, with Node
// and Playwright installed. PLAYWRIGHT_MODULE and CHROMIUM_PATH can select an existing installation.
//
// For every <name>.svg except <name>-small.svg, writes <name>.ico: 16, 20, 22, 24, 28, 32, 33, 40, 44,
// 48 and 64 as 32-bit BMPs with an AND mask, 256 as PNG; 22, 28, 33 and 44 are the 22-point brand row
// at 100, 125, 150 and 200 %. Each size is drawn from the vector at that size: up to 48 px from
// <name>-small.svg where there is one, fitted to that size's pixel grid first (fitToGrid); larger
// sizes as drawn.
const fs = require('fs');
const path = require('path');

const FOLDERS = [__dirname];
const ICO_SIZES = [16, 20, 22, 24, 28, 32, 33, 40, 44, 48, 64, 256];
// The largest size drawn from the small SVG and fitted to the grid.
const SMALL = 48;

// Runs in the page. Fits a 24-unit icon to the pixel grid of one size before it is drawn, so its edges
// fall on whole pixels instead of blurring across two. Path coordinates move to pixel edges, x
// symmetrically about the centre so mirrored shapes stay mirrored, and an arc's radii follow its
// chord. data-inset-px="k" draws a path k pixels inside its fitted outline, such as a tile's fill
// within a one-pixel edge; data-grid="none" leaves a path as it is, as does any command other than
// absolute M, L, H, V, A, C and Z. Dots take a whole-pixel diameter on the grid; where their pitch is
// under two pixels a dot and a gap no longer fit, so neighbouring dots of one colour join into a
// one-dot-wide line.
function fitToGrid(svg, size) {
  const view = (svg.getAttribute('viewBox') || '0 0 24 24').split(/[\s,]+/).map(Number);
  const scale = size / view[2];
  const centre = size / 2, offset = centre - Math.floor(centre);
  const fitX = x => {
    const d = x * scale - centre, sign = d < 0 ? -1 : 1;
    return (centre + sign * (Math.round(Math.abs(d) - offset) + offset)) / scale;
  };
  const fitY = y => Math.round(y * scale) / scale;
  for (const shape of svg.querySelectorAll('path')) {
    if (shape.getAttribute('data-grid') === 'none') continue;
    const d = shape.getAttribute('d');
    if (!d || /[mlhvacsqtz]/.test(d.replace(/e-?\d/g, ''))) continue;
    const tokens = d.match(/[MLHVACZ]|-?\d*\.?\d+(?:e-?\d+)?/gi);
    const out = [];
    let i = 0, command = null, start = null;
    // The current point as drawn and as fitted, so an arc keeps its shape.
    let ox = 0, oy = 0, fx = 0, fy = 0;
    const num = () => parseFloat(tokens[i++]);
    const to = (x, y) => { ox = x; oy = y; fx = fitX(x); fy = fitY(y); out.push(fx, fy); };
    while (i < tokens.length) {
      if (/[A-Z]/i.test(tokens[i])) {
        command = tokens[i++]; out.push(command);
        if (command === 'Z') { if (start) [ox, oy, fx, fy] = start; continue; }
      }
      switch (command) {
        case 'M': to(num(), num()); start = [ox, oy, fx, fy]; command = 'L'; break;
        case 'L': to(num(), num()); break;
        case 'H': ox = num(); fx = fitX(ox); out.push(fx); break;
        case 'V': oy = num(); fy = fitY(oy); out.push(fy); break;
        case 'C': out.push(fitX(num()), fitY(num()), fitX(num()), fitY(num())); to(num(), num()); break;
        case 'A': {
          const rx = num(), ry = num(), rotation = num(), large = num(), sweep = num(), x = num(), y = num();
          const chord = Math.hypot(x - ox, y - oy), fitted = Math.hypot(fitX(x) - fx, fitY(y) - fy);
          const k = chord > 0 ? fitted / chord : 1;
          out.push(rx * k, ry * k, rotation, large, sweep); to(x, y); break;
        }
        default: i++;
      }
    }
    const inset = parseFloat(shape.getAttribute('data-inset-px') || '0') / scale;
    if (inset) {
      const cx = view[0] + view[2] / 2, cy = view[1] + view[3] / 2;
      const inX = x => x - Math.sign(x - cx) * inset, inY = y => y - Math.sign(y - cy) * inset;
      for (let k = 0, c = null, n = 0; k < out.length; k++) {
        const v = out[k];
        if (typeof v !== 'number') { c = v; n = 0; continue; }
        const slot = n++;
        if (c === 'H') out[k] = inX(v);
        else if (c === 'V') out[k] = inY(v);
        else if (c === 'A') out[k] = slot < 2 ? Math.max(0, v - inset) : slot === 5 ? inX(v) : slot === 6 ? inY(v) : v;
        else out[k] = slot % 2 ? inY(v) : inX(v);
        if ((c === 'A' && slot === 6) || ((c === 'M' || c === 'L') && slot === 1) || (c === 'C' && slot === 5)) n = 0;
      }
    }
    shape.setAttribute('d', out.map(v => typeof v === 'number' ? +v.toFixed(4) : v).join(' '));
  }
  const dots = [...svg.querySelectorAll('circle')].map(dot =>
    ({ dot, r: +dot.getAttribute('r'), x: +dot.getAttribute('cx'), y: +dot.getAttribute('cy') }));
  let pitch = Infinity;
  for (const a of dots) for (const b of dots) if (a !== b) pitch = Math.min(pitch, Math.hypot(a.x - b.x, a.y - b.y));
  for (const d of dots) {
    d.size = Math.max(1, Math.round(2 * d.r * scale));
    const snap = c => d.size % 2 ? Math.floor(c * scale) : Math.round(c * scale - d.size / 2);
    d.px = snap(d.x); d.py = snap(d.y);
    d.dot.setAttribute('cx', (d.px + d.size / 2) / scale); d.dot.setAttribute('cy', (d.py + d.size / 2) / scale);
    d.dot.setAttribute('r', d.size / 2 / scale);
  }
  if (pitch * scale >= 2) return;
  for (const a of dots) for (const b of dots) {
    if (a.dot.parentNode !== b.dot.parentNode || a.size !== b.size || b.y < a.y || (b.y === a.y && b.x <= a.x)) continue;
    if (Math.hypot(a.x - b.x, a.y - b.y) > pitch * Math.SQRT2 * 1.05) continue;
    const dx = b.px - a.px, dy = b.py - a.py, steps = Math.max(Math.abs(dx), Math.abs(dy));
    for (let k = 1; k < steps; k++) {
      const step = document.createElementNS('http://www.w3.org/2000/svg', 'rect');
      step.setAttribute('x', (a.px + Math.round(k * dx / steps)) / scale);
      step.setAttribute('y', (a.py + Math.round(k * dy / steps)) / scale);
      step.setAttribute('width', a.size / scale); step.setAttribute('height', a.size / scale);
      a.dot.parentNode.appendChild(step);
    }
  }
}

function dib(size, rgba) {
  // BITMAPINFOHEADER, bottom-up BGRA rows, then the 1-bit AND mask (set where fully clear).
  const stride = size * 4, maskStride = Math.ceil(size / 32) * 4;
  const buf = Buffer.alloc(40 + stride * size + maskStride * size);
  buf.writeUInt32LE(40, 0); buf.writeInt32LE(size, 4); buf.writeInt32LE(size * 2, 8);
  buf.writeUInt16LE(1, 12); buf.writeUInt16LE(32, 14); buf.writeUInt32LE(stride * size + maskStride * size, 20);
  let o = 40;
  for (let y = size - 1; y >= 0; y--) {
    for (let x = 0; x < size; x++) {
      const i = (y * size + x) * 4;
      buf[o++] = rgba[i + 2]; buf[o++] = rgba[i + 1]; buf[o++] = rgba[i]; buf[o++] = rgba[i + 3];
    }
  }
  for (let y = size - 1; y >= 0; y--) {
    for (let x = 0; x < size; x++) if (rgba[(y * size + x) * 4 + 3] === 0) buf[o + (x >> 3)] |= 0x80 >> (x & 7);
    o += maskStride;
  }
  return buf;
}

function ico(frames) {
  const entries = ICO_SIZES.map(size => ({ size, data: size >= 256 ? frames[size].png : dib(size, frames[size].rgba) }));
  const head = Buffer.alloc(6 + 16 * entries.length);
  head.writeUInt16LE(0, 0); head.writeUInt16LE(1, 2); head.writeUInt16LE(entries.length, 4);
  let offset = head.length;
  entries.forEach(({ size, data }, k) => {
    const e = 6 + 16 * k, d = size >= 256 ? 0 : size;
    head[e] = d; head[e + 1] = d; head.writeUInt16LE(1, e + 4); head.writeUInt16LE(32, e + 6);
    head.writeUInt32LE(data.length, e + 8); head.writeUInt32LE(offset, e + 12);
    offset += data.length;
  });
  return Buffer.concat([head, ...entries.map(e => e.data)]);
}

async function main() {
  const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');
  const browser = await chromium.launch(process.env.CHROMIUM_PATH ? { executablePath: process.env.CHROMIUM_PATH } : {});
  let count = 0;
  try {
    const page = await browser.newPage();
    await page.addScriptTag({ content: fitToGrid.toString() });
    for (const dir of FOLDERS) {
      for (const file of fs.readdirSync(dir).filter(f => f.endsWith('.svg') && !f.endsWith('-small.svg')).sort()) {
        const name = file.slice(0, -4);
        const full = fs.readFileSync(path.join(dir, file), 'utf8');
        const smallFile = path.join(dir, name + '-small.svg');
        const small = fs.existsSync(smallFile) ? fs.readFileSync(smallFile, 'utf8') : full;
        const sizes = ICO_SIZES;
        // Draw each size as an image; keep the PNG and the straight RGBA pixels.
        const shots = await page.evaluate(async ({ full, small, sizes, limit }) => {
          const shots = [];
          for (const size of sizes) {
            const svg = new DOMParser().parseFromString(size <= limit ? small : full, 'image/svg+xml').documentElement;
            if (size <= limit) fitToGrid(svg, size);
            svg.setAttribute('width', size); svg.setAttribute('height', size);
            const img = new Image();
            img.src = 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(new XMLSerializer().serializeToString(svg));
            await img.decode();
            const c = document.createElement('canvas');
            c.width = c.height = size;
            const x = c.getContext('2d', { willReadFrequently: true });
            x.drawImage(img, 0, 0, size, size);
            shots.push({ size, png: c.toDataURL('image/png').split(',')[1], rgba: Array.from(x.getImageData(0, 0, size, size).data) });
          }
          return shots;
        }, { full, small, sizes, limit: SMALL });
        const frames = {};
        for (const s of shots) frames[s.size] = { png: Buffer.from(s.png, 'base64'), rgba: s.rgba };
        fs.writeFileSync(path.join(dir, name + '.ico'), ico(frames));
        count++;
      }
    }
  } finally {
    await browser.close();
  }
  console.log(`Rendered ${count} icons.`);
}

module.exports = { ico, fitToGrid };
if (require.main === module) main();
