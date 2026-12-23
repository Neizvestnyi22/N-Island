// Пакет для скачивания: node pack.mjs <папка с kernel и start> <папка с кусками диска> <куда>
import fs from 'node:fs'; import path from 'node:path'; import zlib from 'node:zlib'; import crypto from 'node:crypto';
const [img, disk, out, q = '9'] = process.argv.slice(2);
const files = ['kernel', 'start'].map(n => [n, path.join(img, n)]).concat(fs.readdirSync(disk).filter(n => /^\d{4}$/.test(n)).sort().map(n => ['base/' + n, path.join(disk, n)]));
const parts = [Buffer.from('NIBOX1\n')];
for (const [n, p] of files) { const b = fs.readFileSync(p), h = Buffer.alloc(2 + n.length + 8); h.writeUInt16LE(n.length); h.write(n, 2, 'latin1'); h.writeBigInt64LE(BigInt(b.length), 2 + n.length); parts.push(h, b); }
parts.push(Buffer.alloc(2));
const all = Buffer.concat(parts), k = zlib.constants;
const z = zlib.brotliCompressSync(all, { params: { [k.BROTLI_PARAM_QUALITY]: +q, [k.BROTLI_PARAM_LGWIN]: 24, [k.BROTLI_PARAM_SIZE_HINT]: all.length } });
fs.writeFileSync(out, z);
console.log(files.length, 'файлов', (all.length / 1048576).toFixed(1), '→', (z.length / 1048576).toFixed(1), 'МБ', crypto.createHash('sha256').update(z).digest('hex'));
