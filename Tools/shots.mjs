// Quick screenshots of the WebGL build over raw CDP (real GPU per machine rule; CC_SOFTWARE_GL=1 to opt out).
//   node Tools/shots.mjs <baseUrl> <outDir> name=query@WxH[@wait] ...
// e.g. node Tools/shots.mjs http://127.0.0.1:8080/ verify home=?mute=1@390x844 frame=?debug=frame@390x844@3500
import { spawn } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';

const [base, outDir, ...specs] = process.argv.slice(2);
fs.mkdirSync(outDir, { recursive: true });
const browserPath = ['C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(p => fs.existsSync(p));
const port = 9400 + Math.floor(Math.random() * 300);
const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'cc-shots-'));
const gpu = process.env.CC_SOFTWARE_GL === '1' ? ['--use-angle=swiftshader', '--enable-unsafe-swiftshader'] : ['--use-angle=d3d11', '--enable-gpu', '--force_high_performance_gpu'];
const chrome = spawn(browserPath, ['--headless=new', ...gpu, `--remote-debugging-port=${port}`, `--user-data-dir=${profile}`, '--no-first-run', 'about:blank'], { stdio: 'ignore' });
const sleep = ms => new Promise(r => setTimeout(r, ms));
let ws, id = 1; const pend = new Map(); const logs = [];
for (let i = 0; i < 60; i++) { try { const t = (await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()).find(t => t.type === 'page'); ws = new WebSocket(t.webSocketDebuggerUrl); break; } catch { await sleep(200); } }
await new Promise(r => ws.onopen = r);
ws.onmessage = e => { const m = JSON.parse(e.data); if (m.id && pend.has(m.id)) { pend.get(m.id)(m); pend.delete(m.id); } else if (m.method === 'Runtime.consoleAPICalled' && /error|warn/.test(m.params.type)) logs.push(m.params.type + ': ' + m.params.args.map(a => a.value ?? a.description).join(' ')); else if (m.method === 'Runtime.exceptionThrown') logs.push('EXC ' + m.params.exceptionDetails.text); };
const send = (method, params = {}) => new Promise(r => { const i = id++; pend.set(i, r); ws.send(JSON.stringify({ id: i, method, params })); });
const ev = async e => (await send('Runtime.evaluate', { expression: e, returnByValue: true })).result?.result?.value;
await send('Runtime.enable'); await send('Page.enable');
for (const s of specs) {
  const eq = s.indexOf('='), name = s.slice(0, eq), rest = s.slice(eq + 1);
  const [q, wh, wait] = rest.split('@');
  const [w, h] = wh.split('x').map(Number);
  await send('Emulation.setDeviceMetricsOverride', { width: w, height: h, deviceScaleFactor: w > 600 ? 1 : 2, mobile: w <= 600 });
  await send('Page.navigate', { url: base + q });
  for (let i = 0; i < 400 && !(await ev('!!window.unityInstance && !!window.__coinchain')); i++) await sleep(150);
  await sleep(+(wait || 2500));
  const r = await send('Page.captureScreenshot', { format: 'png' });
  const f = path.join(outDir, name + '.png');
  fs.writeFileSync(f, Buffer.from(r.result.data, 'base64'));
  console.log(f);
}
if (logs.length) console.log('console:\n  ' + [...new Set(logs)].filter(l => !/INVALID_ENUM|ASTC/.test(l)).slice(0, 30).join('\n  '));
ws.close(); chrome.kill(); await sleep(300); try { fs.rmSync(profile, { recursive: true, force: true }); } catch { }
