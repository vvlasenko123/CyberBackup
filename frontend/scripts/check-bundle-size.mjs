// Проверка бюджета бандла по dist/ (запускать после `npm run build`): `npm run size`.
// Основной чанк — entry-скрипт из dist/index.html; начальная загрузка — он и все modulepreload из index.html.
// Размеры gzip считаются здесь же (zlib, уровень 9), без зависимостей.
import { readFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { gzipSync } from 'node:zlib';

const KB = 1024;
const BUDGET = {
    entryGzip: 170 * KB, // основной чанк (цель FE-QUALITY)
    initialGzip: 180 * KB, // всё, что грузится до первого экрана
    chunkGzip: 70 * KB, // любой отдельный чанк, включая ленивые
};

const dist = fileURLToPath(new URL('../dist', import.meta.url));
const assets = join(dist, 'assets');
let html;
try {
    html = readFileSync(join(dist, 'index.html'), 'utf8');
} catch {
    console.error('Нет dist/index.html — сначала выполните npm run build');
    process.exit(2);
}

const fileOf = src => src.replace(/^.*\/assets\//, '');
const entry = [...html.matchAll(/<script[^>]+type="module"[^>]+src="([^"]+)"/g)].map(m => fileOf(m[1]));
const preloads = [...html.matchAll(/<link[^>]+rel="modulepreload"[^>]+href="([^"]+)"/g)].map(m => fileOf(m[1]));
if (entry.length !== 1) {
    console.error(`Ожидался один entry-скрипт в dist/index.html, найдено: ${entry.length}`);
    process.exit(2);
}

const chunks = readdirSync(assets).filter(name => name.endsWith('.js')).map(name => {
    const source = readFileSync(join(assets, name));
    return { name, raw: source.length, gzip: gzipSync(source, { level: 9 }).length };
}).sort((a, b) => b.gzip - a.gzip);
const byName = new Map(chunks.map(chunk => [chunk.name, chunk]));
const initial = [...new Set([...entry, ...preloads])].map(name => byName.get(name)).filter(Boolean);

const kb = bytes => `${(bytes / KB).toFixed(1)} KB`;
const failures = [];
const check = (label, actual, budget) => {
    const ok = actual <= budget;
    if (!ok) failures.push(label);
    console.log(`${ok ? 'OK  ' : 'FAIL'} ${label}: ${kb(actual)} gzip (бюджет ${kb(budget)})`);
};

console.log('Чанки (gzip / без сжатия):');
for (const chunk of chunks.slice(0, 12)) {
    const mark = initial.includes(chunk) ? '*' : ' ';
    console.log(`  ${mark} ${kb(chunk.gzip).padStart(9)} / ${kb(chunk.raw).padStart(9)}  ${chunk.name}`);
}
console.log('  (* — грузится на первом экране)\n');

const entryChunk = byName.get(entry[0]);
check(`основной чанк ${entryChunk.name}`, entryChunk.gzip, BUDGET.entryGzip);
check(`первый экран (${initial.length} файлов)`, initial.reduce((sum, chunk) => sum + chunk.gzip, 0), BUDGET.initialGzip);
check(`самый большой чанк ${chunks[0].name}`, chunks[0].gzip, BUDGET.chunkGzip);

if (failures.length) {
    console.error(`\nБюджет превышен: ${failures.join('; ')}`);
    process.exit(1);
}
