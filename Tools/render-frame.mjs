// Render every phone of a design frame to PNG (one file per screen + an overview), headless Chrome on the real GPU
// (machine rule; CC_SOFTWARE_GL=1 opts into software GL).
//   node Tools/render-frame.mjs <frame.html> <outPrefix> [query] [--scale 2] [--phone 260]
// e.g. node Tools/render-frame.mjs design/frames/bright-v7.html design/frames/bright-v7
//      node Tools/render-frame.mjs design/frames/bright-v7.html design/frames/bright-v7-916 "h=693"
// Writes <outPrefix>-<screen>.png at 2x, <outPrefix>-overview.png (all phones), <outPrefix>-phone.png (all phones at true
// phone width, default 260 px, to judge legibility at the size a hand-held screen is seen), and prints console errors.
import { spawn } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import { pathToFileURL } from 'node:url';

const args = process.argv.slice(2);
const opt = (n, d) => { const i = args.indexOf(n); if (i < 0) return d; const v = args[i + 1]; args.splice(i, 2); return v; };
const scale = +opt('--scale', 2), phoneW = +opt('--phone', 260);
const [frame, outPrefix, query = ''] = args;
fs.mkdirSync(path.dirname(path.resolve(outPrefix)), { recursive: true });
const browserPath = ['C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(p => fs.existsSync(p));
const port = 9700 + Math.floor(Math.random() * 200);
const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'cc-frame-'));
const gpu = process.env.CC_SOFTWARE_GL === '1' ? ['--use-angle=swiftshader', '--enable-unsafe-swiftshader'] : ['--use-angle=d3d11', '--enable-gpu', '--force_high_performance_gpu'];
const chrome = spawn(browserPath, ['--headless=new', ...gpu, `--remote-debugging-port=${port}`, `--user-data-dir=${profile}`, '--no-first-run', '--allow-file-access-from-files', 'about:blank'], { stdio: 'ignore' });
const sleep = ms => new Promise(r => setTimeout(r, ms));
let ws, id = 1; const pend = new Map(), logs = [];
for (let i = 0; i < 80; i++) { try { const t = (await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()).find(t => t.type === 'page'); ws = new WebSocket(t.webSocketDebuggerUrl); break; } catch { await sleep(200); } }
await new Promise(r => ws.onopen = r);
ws.onmessage = e => { const m = JSON.parse(e.data); if (m.id && pend.has(m.id)) { pend.get(m.id)(m); pend.delete(m.id); }
  else if (m.method === 'Runtime.consoleAPICalled' && /error|warn/.test(m.params.type)) logs.push(m.params.type + ': ' + m.params.args.map(a => a.value ?? a.description).join(' '));
  else if (m.method === 'Runtime.exceptionThrown') logs.push('EXC ' + (m.params.exceptionDetails.exception?.description || m.params.exceptionDetails.text)); };
const send = (method, params = {}) => new Promise(r => { const i = id++; pend.set(i, r); ws.send(JSON.stringify({ id: i, method, params })); });
const ev = async e => (await send('Runtime.evaluate', { expression: e, returnByValue: true, awaitPromise: true })).result?.result?.value;
await send('Runtime.enable'); await send('Page.enable');
await send('Emulation.setDeviceMetricsOverride', { width: 2300, height: 1400, deviceScaleFactor: scale, mobile: false });
await send('Page.navigate', { url: pathToFileURL(path.resolve(frame)).href + (query ? '?' + query : '') });
for (let i = 0; i < 100 && !(await ev('document.body && document.body.dataset.ready === "1"')); i++) await sleep(150);
await ev('document.fonts.ready.then(() => 1)'); await sleep(600);
const rects = await ev(`[...document.querySelectorAll('.phone')].map(p => { const r = p.getBoundingClientRect(); return { id: p.dataset.screen, x: r.left + scrollX, y: r.top + scrollY, w: r.width, h: r.height }; })`);
const shot = async (clip, s, file) => { const r = await send('Page.captureScreenshot', { format: 'png', captureBeyondViewport: true, clip: { ...clip, scale: s / scale } }); fs.writeFileSync(file, Buffer.from(r.result.data, 'base64')); };
for (const r of rects) { await shot({ x: r.x, y: r.y, width: r.w, height: r.h }, scale, `${outPrefix}-${r.id}.png`); console.log(`${outPrefix}-${r.id}.png`); }
const full = await ev(`(() => { const r = document.getElementById('root').getBoundingClientRect(); return { x: 0, y: 0, width: Math.ceil(r.right + 30), height: Math.ceil(r.bottom + 30) }; })()`);
await shot(full, 1, `${outPrefix}-overview.png`); console.log(`${outPrefix}-overview.png`);
// true phone size strip: every phone scaled to phoneW px wide, side by side
const k = phoneW / 390;
await ev(`(() => { const ph = [...document.querySelectorAll('.phone:not(.flat)')]; const strip = document.createElement('div'); strip.id = '__strip';
  strip.style.cssText = 'position:absolute;left:0;top:0;z-index:999;background:#141518;display:flex;flex-wrap:wrap;gap:14px;padding:14px;width:${Math.round(7 * (phoneW + 14) + 14)}px';
  ph.forEach(p => { const w = document.createElement('div'); w.style.cssText = 'width:${phoneW}px;height:' + (p.offsetHeight * ${k}) + 'px;overflow:hidden;flex:none';
    const c = p.cloneNode(true); c.removeAttribute('id'); c.style.transform = 'scale(${k})'; c.style.transformOrigin = '0 0'; w.appendChild(c); strip.appendChild(w); });
  document.body.appendChild(strip); return 1; })()`);
await sleep(400);
const sr = await ev(`(() => { const r = document.getElementById('__strip').getBoundingClientRect(); return { x: 0, y: 0, width: Math.ceil(r.width), height: Math.ceil(r.height) }; })()`);
await shot(sr, 1, `${outPrefix}-phone.png`); console.log(`${outPrefix}-phone.png`);
if (logs.length) console.log('console:\n  ' + [...new Set(logs)].slice(0, 30).join('\n  '));
ws.close(); chrome.kill(); await sleep(300); try { fs.rmSync(profile, { recursive: true, force: true }); } catch { }
