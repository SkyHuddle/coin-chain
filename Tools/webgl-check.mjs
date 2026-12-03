// Headless check of the CoinChain WebGL build over raw CDP (Node 22+ built-in WebSocket, no npm packages).
// Real GPU (machine rule): --use-angle=d3d11 --enable-gpu --force_high_performance_gpu; CC_SOFTWARE_GL=1 opts into SwiftShader.
// Usage: node Tools/webgl-check.mjs [baseUrl=http://127.0.0.1:8080/] [outDir=verify]
// Phases (CC_ONLY=core|cashcow|campaign|savingup|design, comma list; default all):
//   core      Free Play / Lab run: drags, undo, cancel, chain cap, bills + fuel, Lab preset, streak run, dead board, aspect ratios
//   cashcow   benchmark play feel: drag-back, soft cancel, result coin in the tag, change meter, bill landing, crate refills
//   campaign  levels by touch, undo, loss + retry, 60-level autoplay with savings per win, map / home / wish list persistence
//   savingup  the saving-up flow: first session (ghost finger, L1 -> L2, guided first wish), goal card, start popup only from
//             the map, savings = pay + bills + change, lose retry in one tap, restart / home confirms, padlocked modes, v1 save
//             migration, Daily Deal, and the scene-measured audit (no text under 13 pt, no touch target under 44 pt) per screen
//   design    the 19 screens2 screens (?scene=<screen>) at 390 x 844 and 360 x 640 (3x), each compared with its design
//             render by Tools/design-compare.py: SSIM, mean colour difference, largest element position error vs
//             render/resolved; side-by-sides and design-compare.json / .md in <outDir>/newlook (CC_SCENES=a,b limits it)
// Taps use the button rects the game publishes (window.__coinchain.buttons, frame pt), so layout changes do not break them.
import { spawn } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';

const base = process.argv[2] || 'http://127.0.0.1:8080/';
const outDir = path.resolve(process.argv[3] || 'verify');
fs.mkdirSync(outDir, { recursive: true });
const browserPath = ['C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(p => fs.existsSync(p));
const port = 9333 + Math.floor(Math.random() * 400);
const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'cc-chrome-'));
const gpuFlags = process.env.CC_SOFTWARE_GL === '1' ? ['--use-angle=swiftshader', '--enable-unsafe-swiftshader'] : ['--use-angle=d3d11', '--enable-gpu', '--force_high_performance_gpu'];
// no autoplay override: the first-tap audio unlock is part of what is checked
const chrome = spawn(browserPath, ['--headless=new', ...gpuFlags, `--remote-debugging-port=${port}`, `--user-data-dir=${profile}`,
  '--no-first-run', '--no-default-browser-check', '--allow-file-access-from-files', '--window-size=1280,800', 'about:blank'], { stdio: 'ignore' });

const sleep = ms => new Promise(r => setTimeout(r, ms));
const log = [];
const report = { gpu: null, steps: [], audits: [], console: { errors: [], warnings: [], astc: 0, total: 0 } };
let phaseName = '';
function step(name, ok, info) { report.steps.push({ phase: phaseName, name, ok, info }); console.log((ok ? 'PASS ' : 'FAIL ') + name + (info ? '  ' + JSON.stringify(info) : '')); }
async function getJson(url) { for (let i = 0; i < 50; i++) { try { return await (await fetch(url)).json(); } catch { await sleep(200); } } throw new Error('no CDP at ' + url); }

let ws, nextId = 1;
const pending = new Map(), listeners = [];
async function connect() {
  const page = (await getJson(`http://127.0.0.1:${port}/json/list`)).find(t => t.type === 'page');
  ws = new WebSocket(page.webSocketDebuggerUrl);
  await new Promise((res, rej) => { ws.onopen = res; ws.onerror = rej; });
  ws.onmessage = ev => {
    const msg = JSON.parse(ev.data);
    if (msg.id && pending.has(msg.id)) { const { res, rej } = pending.get(msg.id); pending.delete(msg.id); msg.error ? rej(new Error(JSON.stringify(msg.error))) : res(msg.result); }
    else if (msg.method) listeners.forEach(l => l(msg));
  };
}
const send = (method, params = {}) => { const id = nextId++; ws.send(JSON.stringify({ id, method, params })); return new Promise((res, rej) => pending.set(id, { res, rej })); };
async function evaluate(expr) { const r = await send('Runtime.evaluate', { expression: expr, returnByValue: true, awaitPromise: true }); return r.result.value; }
let shotDir = outDir;
let lastMetrics = null;
// headless Chrome sometimes never returns a capture of the map at devicePixelRatio 3 (frames keep running); after 20 s
// the shot is retaken at 2x (logged) so the run continues
async function capture() {
  const r = await Promise.race([send('Page.captureScreenshot', { format: 'png' }), sleep(20000).then(() => null)]);
  if (r || !lastMetrics) return r;
  console.log('  (screenshot stalled at ' + lastMetrics.deviceScaleFactor + 'x: retaken at 2x)');
  await send('Emulation.setDeviceMetricsOverride', { ...lastMetrics, deviceScaleFactor: 2 });
  await sleep(800);
  const r2 = await send('Page.captureScreenshot', { format: 'png' });
  await send('Emulation.setDeviceMetricsOverride', lastMetrics);
  await sleep(500);
  return r2;
}
async function shot(name) { const r = await capture(); const f = path.join(shotDir, name + '.png'); fs.writeFileSync(f, Buffer.from(r.data, 'base64')); console.log('  screenshot ' + path.relative(process.cwd(), f)); return f; }
async function waitFor(expr, timeoutMs, label) {
  const t0 = Date.now();
  while (Date.now() - t0 < timeoutMs) { try { const v = await evaluate(expr); if (v) return v; } catch { } await sleep(120); }
  throw new Error('timeout waiting for ' + (label || expr));
}
const S = 'window.__coinchain';
const state = () => evaluate(`${S} ? JSON.parse(JSON.stringify(${S})) : null`);
const idle = (extra = 'true') => waitFor(`${S} && ${S}.screen === "game" && !${S}.busy && (${extra})`, 15000, 'idle: ' + extra);
const pub = () => sleep(650); // window.__coinchain is republished every 0.5 s

function onConsole(msg) {
  let level, text;
  if (msg.method === 'Runtime.consoleAPICalled') { level = msg.params.type; text = msg.params.args.map(a => a.value ?? a.description ?? '').join(' '); }
  else if (msg.method === 'Runtime.exceptionThrown') { level = 'error'; text = 'EXCEPTION ' + (msg.params.exceptionDetails.exception?.description || msg.params.exceptionDetails.text); }
  else if (msg.method === 'Log.entryAdded') { level = msg.params.entry.level; text = '[' + msg.params.entry.source + '] ' + msg.params.entry.text + (msg.params.entry.url ? ' ' + msg.params.entry.url : ''); }
  else return;
  report.console.total++;
  log.push(`[${level}] ${text}`);
  if (/ASTC/i.test(text)) { report.console.astc++; return; }
  if (/getInternalformatParameter/.test(text)) { report.console.unityFormatProbe = (report.console.unityFormatProbe || 0) + 1; return; }
  if (level === 'error') report.console.errors.push(text);
  else if (level === 'warning' || level === 'warn') report.console.warnings.push(text);
}

const canvasRect = () => evaluate('(() => { const r = document.querySelector("#unity-canvas").getBoundingClientRect(); return { left: r.left, top: r.top, width: r.width, height: r.height }; })()');
function cellCss(s, rect, cell) {
  const c = cell % s.cols, r = Math.floor(cell / s.cols);
  return { x: rect.left + (s.grid.x + (c + 0.5) / s.cols * s.grid.w) * rect.width, y: rect.top + (s.grid.y + (r + 0.5) / s.rows * s.grid.h) * rect.height };
}
async function framePt(fx, fy) { const s = await state(), rect = await canvasRect(); const [fw, fh] = s.frameSize || [390, 844]; return { x: rect.left + (s.frameRect.x + fx / fw * s.frameRect.w) * rect.width, y: rect.top + (s.frameRect.y + fy / fh * s.frameRect.h) * rect.height }; }
async function tap(fx, fy, waitMs = 450) {
  const p = await framePt(fx, fy);
  await send('Input.dispatchMouseEvent', { type: 'mouseMoved', x: p.x, y: p.y, button: 'none' }); await sleep(40);
  await send('Input.dispatchMouseEvent', { type: 'mousePressed', x: p.x, y: p.y, button: 'left', buttons: 1, clickCount: 1 }); await sleep(90);
  await send('Input.dispatchMouseEvent', { type: 'mouseReleased', x: p.x, y: p.y, button: 'left', buttons: 0, clickCount: 1 }); await sleep(waitMs);
}
/** Tap a published button by name (exact, else prefix); waits until it is visible and interactable. */
async function tapBtn(name, { timeout = 8000, waitMs = 500 } = {}) {
  const t0 = Date.now();
  let b = null;
  while (Date.now() - t0 < timeout) {
    const s = await state();
    const list = (s && s.buttons) || [];
    b = list.find(x => x.n === name && x.on) || list.find(x => x.n.startsWith(name) && x.on);
    if (b) break;
    await sleep(150);
  }
  if (!b) throw new Error('button not found: ' + name);
  await tap(b.x + b.w / 2, b.y + b.h / 2, waitMs);
  return b;
}
const hasBtn = async name => ((await state()).buttons || []).some(x => x.n === name || x.n.startsWith(name));
/** The scene audit: smallest rendered text (pt) and smallest touch target (pt) on screen now. */
async function audit(screen) {
  const before = (await state()).audit?.stamp || 0;
  await evaluate(`window.unityInstance.SendMessage("CoinChain", "RequestAudit", "")`);
  await waitFor(`${S} && ${S}.audit && ${S}.audit.stamp !== ${before}`, 5000, 'audit');
  const a = (await state()).audit;
  report.audits.push({ screen, ...a });
  step(`audit ${screen}: smallest text ${a.minText} pt (>= 13), smallest touch target ${a.minTarget} pt (>= 44) [${a.texts} texts, ${a.targets} targets]`,
    a.minText >= 12.95 && (a.targets === 0 || a.minTarget >= 43.9), a.minText < 12.95 || a.minTarget < 43.9 ? { smallTexts: a.smallTexts, smallTargets: a.smallTargets, minTextName: a.minTextName, minTargetName: a.minTargetName } : undefined);
  return a;
}

const TARGETS = new Set([5, 10, 25, 100]);
function nbrs(s, i) { const W = s.cols, H = s.rows, c = i % W, r = Math.floor(i / W), o = []; if (c > 0) o.push(i - 1); if (c < W - 1) o.push(i + 1); if (r > 0) o.push(i - W); if (r < H - 1) o.push(i + W); return o; }
// all simple orthogonal paths up to maxLen, scored; same rules as Core for a valid release
function findPath(s, score, { maxLen = Math.min(s.chainCap, 6), validOnly = true, minLen = 2 } = {}) {
  let best = null, bestScore = -Infinity;
  const crate = new Set();
  const valid = (p, sum) => TARGETS.has(sum) && !(sum === 100 && s.bar4Q && !(p.length === 4 && p.every(c => s.cells[c] === 25)));
  const dfs = (p, sum) => {
    if (sum > 100 && validOnly) return;
    if (p.length >= minLen && (!validOnly || valid(p, sum))) { const sc = score(p, sum); if (sc > bestScore) { bestScore = sc; best = p.slice(); } }
    if (p.length >= maxLen) return;
    for (const n of nbrs(s, p[p.length - 1])) if (!p.includes(n) && s.cells[n] > 0) { p.push(n); dfs(p, sum + s.cells[n]); p.pop(); }
  };
  for (let i = 0; i < s.cells.length; i++) if (s.cells[i] > 0) dfs([i], s.cells[i]);
  return best;
}

async function drag(s, cells, { touch = false, midShot = null, afterShot = null, holdMs = 250 } = {}) {
  const rect = await canvasRect();
  const pts = cells.map(c => cellCss(s, rect, c));
  const ev = (type, p) => touch
    ? send('Input.dispatchTouchEvent', { type: type === 'down' ? 'touchStart' : type === 'move' ? 'touchMove' : 'touchEnd', touchPoints: type === 'up' ? [] : [{ x: p.x, y: p.y, id: 1 }] })
    : send('Input.dispatchMouseEvent', { type: type === 'down' ? 'mousePressed' : type === 'move' ? 'mouseMoved' : 'mouseReleased', x: p.x, y: p.y, button: 'left', buttons: type === 'up' ? 0 : 1, clickCount: 1 });
  if (!touch) { await send('Input.dispatchMouseEvent', { type: 'mouseMoved', x: pts[0].x, y: pts[0].y, button: 'none' }); await sleep(40); }
  await ev('down', pts[0]); await sleep(80);
  for (let i = 1; i < pts.length; i++) for (let k = 1; k <= 5; k++) {
    await ev('move', { x: pts[i - 1].x + (pts[i].x - pts[i - 1].x) * k / 5, y: pts[i - 1].y + (pts[i].y - pts[i - 1].y) * k / 5 }); await sleep(30);
  }
  await sleep(holdMs);
  if (midShot) await shot(midShot);
  await ev('up', pts[pts.length - 1]);
  if (afterShot) { await sleep(afterShot.ms); await shot(afterShot.name); }
}

async function load(url, metrics, settle = 1400) {
  lastMetrics = metrics;
  await send('Emulation.setDeviceMetricsOverride', metrics);
  await send('Page.navigate', { url });
  await waitFor('!!window.unityInstance && !!window.__coinchain', 120000, 'unity instance');
  await sleep(settle);
}

const ONLY = (process.env.CC_ONLY || '').split(',').filter(Boolean);
const runs = ph => ONLY.length === 0 || ONLY.includes(ph);
const campaign = JSON.parse(fs.readFileSync(path.resolve('Levels/campaign.json'), 'utf8'));
const solution = id => campaign.levels[id - 1].calibration.solution;
const phone = { width: 390, height: 844, deviceScaleFactor: 3, mobile: true };
const phone2 = { width: 390, height: 844, deviceScaleFactor: 2, mobile: true };
const desktop = { width: 1280, height: 800, deviceScaleFactor: 1, mobile: false };
const P = q => base + q;
const money = c => c % 100 === 0 ? '$' + (c / 100) : '$' + Math.floor(c / 100) + '.' + String(c % 100).padStart(2, '0');
// the economy table (Levels/economy-report.md): level pay by place, parsed so the checks follow the report
const econ = fs.readFileSync(path.resolve('Levels/economy-report.md'), 'utf8');
const payLine = (econ.match(/Level pay by place: (.*)\./) || [])[1] || '';
const payTable = [...payLine.matchAll(/L\d+-\d+ \$(\d+(?:\.\d+)?)/g)].map(m => Math.round(parseFloat(m[1]) * 100));
const changePerMove = +((econ.match(/\((\d+)¢ per move left\)/) || [])[1] || 10);
const payFor = id => payTable[Math.min(3, Math.floor((id - 1) / 15))];

async function playPath(p, { touch = true, midShot = null } = {}) {
  const s = await state();
  const mp = s.movesPlayed;
  await drag(s, p, { touch, midShot });
  await waitFor(`${S} && (${S}.movesPlayed === ${mp + 1} || ${S}.overlay === "winseq" || ${S}.overlay === "win" || ${S}.overlay === "ribbon" || ${S}.overlay === "lose") && !${S}.busy`, 15000, 'move ' + (mp + 1));
}
const waitOverlay = (o, ms = 15000) => waitFor(`${S} && ${S}.overlay === "${o}"`, ms, 'overlay ' + o);

// ================================================================== design (screens2 comparison)

const SCENES = ['gameplay', 'gameplay_select', 'gameplay_valid', 'gameplay_blockers', 'tutorial', 'goal_card', 'toast', 'win', 'out_of_moves',
  'pause', 'restart_confirm', 'home', 'wishlist', 'buy_wish', 'settings', 'daily', 'freeplay', 'map', 'level_start'];

async function designChecks() {
  shotDir = path.join(outDir, 'newlook');
  fs.mkdirSync(shotDir, { recursive: true });
  const { execFileSync } = await import('node:child_process');
  const profiles = [['tall', { width: 390, height: 844, deviceScaleFactor: 3, mobile: true }, '47,34'], ['compact', { width: 360, height: 640, deviceScaleFactor: 3, mobile: true }, '24,0']];
  const only = (process.env.CC_SCENES || '').split(',').filter(Boolean);
  const results = [];
  for (const scene of SCENES.filter(s => only.length === 0 || only.includes(s))) {
    for (const [prof, metrics, safe] of profiles) {
      if (process.env.CC_TRACE) console.log('  load', scene, prof);
      // headless Chrome's screenshot stalls on the map at 3x (frames keep running); the map screens are shot at 2x
      const m = scene === 'map' || scene === 'level_start' ? { ...metrics, deviceScaleFactor: 2 } : metrics;
      await load(P(`?scene=${scene}&mute=1&safe=${safe}`), m, 300);
      if (process.env.CC_TRACE) console.log('  loaded');
      await waitFor(`${S} && ${S}.sceneReady`, 30000, 'scene ' + scene);
      if (process.env.CC_TRACE) console.log('  ready');
      const resolved = JSON.parse(fs.readFileSync(path.resolve(`design/screens2/render/resolved/${scene}@${prof}.json`), 'utf8'));
      const ids = [...new Set(resolved.nodes.map(n => n.id).filter(Boolean))].join(',');
      await evaluate(`unityInstance.SendMessage("CoinChain", "RequestRects", ${JSON.stringify(ids)})`);
      await waitFor(`${S} && ${S}.rects`, 5000, 'rects');
      if (process.env.CC_TRACE) console.log('  rects');
      const rectsNow = await evaluate(`JSON.stringify(${S}.rects || {})`);
      if (process.env.CC_TRACE) console.log('  got rects');
      const f = await shot(`${scene}@${prof}`);
      if (process.env.CC_TRACE) console.log('  shot');
      const rf = path.join(shotDir, `rects-${scene}@${prof}.json`);
      fs.writeFileSync(rf, rectsNow);
      let r;
      try { r = JSON.parse(execFileSync('python', ['-I', path.resolve('Tools/design-compare.py'), scene, prof, f, rf, shotDir]).toString().trim().split('\n').pop()); }
      catch (e) { r = { screen: scene, profile: prof, error: String(e).slice(0, 300) }; }
      results.push(r);
      step(`design: ${scene} @ ${prof} rendered and compared (SSIM ${r.ssim}, max element error ${r.maxErr} pt ${r.maxErrId || ''})`, !r.error,
        r.error ? r : { within2: r.within2, elements: r.elements, over2: (r.over2 || []).slice(0, 6) });
    }
    try {
      execFileSync('python', ['-I', path.resolve('Tools/design-compare-join.py'), path.join(shotDir, `compare-${scene}-tall.png`),
        path.join(shotDir, `compare-${scene}-compact.png`), path.join(shotDir, `compare-${scene}.png`)]);
    } catch { }
  }
  // round 2: My Place with every wish bought and the three later places (screenshots only; no screens2 render to compare)
  for (const extra of ['home_all', 'home_afford', 'place2', 'place3', 'place4']) {
    if (only.length && !only.includes(extra)) continue;
    await load(P(`?scene=${extra}&mute=1&safe=47,34`), { ...profiles[0][1], deviceScaleFactor: 2 }, 300);
    await waitFor(`${S} && ${S}.sceneReady`, 30000, 'scene ' + extra);
    await shot(`${extra}@tall`);
    const st = await state();
    step(`design: ${extra} @ tall shown`, st && st.screen === 'home', { screen: st && st.screen });
  }
  // round 5: the sum tag never covers a coin's centre (straight chain, L-shaped chain, chains ending at each board edge,
  // a single coin), on both profiles
  const TAG_PATHS = [['straight', '3,1;3,2;3,3'], ['L-shape', '2,1;3,1;3,2'], ['top edge', '2,2;1,2;0,2'], ['bottom edge', '4,3;5,3;6,3'],
    ['left edge', '3,2;3,1;3,0'], ['right edge', '3,3;3,4;3,5'], ['single coin', '0,0']];
  if (!only.length || only.includes('sumtag')) {
    for (const [prof, metrics, safe] of profiles) {
      for (const [label, sel] of TAG_PATHS) {
        await load(P(`?scene=gameplay&mute=1&safe=${safe}&select=${sel}`), { ...metrics, deviceScaleFactor: 2 }, 300);
        await waitFor(`${S} && ${S}.sceneReady`, 30000, 'scene gameplay');
        await pub();
        const st = await state();
        const ok = st && st.tag && st.tag.length > 0 && Array.isArray(st.tagCovers) && st.tagCovers.length === 0;
        if (label === 'L-shape' || label === 'right edge') await shot(`sumtag-${label.replace(' ', '-')}@${prof}`);
        step(`design: sum tag (${label}, ${prof}) covers no coin centre`, ok, { tag: st && st.tag, covers: st && st.tagCovers, chain: st && st.chain });
      }
    }
  }
  report.design = results;
  fs.writeFileSync(path.join(shotDir, 'design-compare.json'), JSON.stringify(results, null, 1));
  const rows = results.map(r => `| ${r.screen} | ${r.profile} | ${r.ssim ?? '-'} | ${r.mad ?? '-'} | ${r.within2 ?? '-'}/${r.elements ?? '-'} | ${r.maxErr ?? '-'} | ${r.maxErrId ?? ''} |`);
  fs.writeFileSync(path.join(shotDir, 'design-compare.md'), '| screen | profile | SSIM | mean diff | elements within 2 pt | max error (pt) | worst element |\n|---|---|---|---|---|---|---|\n' + rows.join('\n') + '\n');
}

// ================================================================== core (Free Play, Lab)
async function coreChecks() {
  let s;
  // 1. launch with no save: straight into level 1 (no home); first-tap audio unlock (sound on for this one)
  await load(P(''), phone);
  s = await state();
  step('launch with an empty save lands in level 1 (no home before the first wish)', s && s.screen === 'game' && s.level === 1, { screen: s.screen, level: s.level });
  const audioBefore = await evaluate('window.__ccAudio ? window.__ccAudio() : null');
  await shot('01-launch-level1-phone');
  await tap(195, 30);
  await sleep(300);
  const audioAfter = await evaluate('window.__ccAudio ? window.__ccAudio() : null');
  step('audio context resumes on the first tap', Array.isArray(audioAfter) && audioAfter.includes('running'), { before: audioBefore, after: audioAfter });

  // 2. scripted demo chain (Free Play)
  await load(P('?autostart=endless&demo=1&demohold=4&seed=7&mute=1'), phone);
  await waitFor(`${S} && ${S}.demo === "holding"`, 30000, 'demo holding');
  await sleep(600);
  await shot('02-demo-midchain-phone');
  await waitFor(`${S} && (${S}.demo === "done" || ${S}.demo === "failed")`, 30000, 'demo done');
  s = await state();
  step('demo chain committed and resolved', s.demo === 'done' && s.movesPlayed === 1, { movesPlayed: s.movesPlayed, movesLeft: s.movesLeft });
  await sleep(500);
  await shot('03-demo-after-phone');

  // 3. mouse drag, 4. touch drag, 5. undo, 6. invalid cancel, 7. chain-cap shake
  await load(P('?autostart=endless&seed=42&mute=1'), phone);
  await idle();
  s = await state();
  step('Free Play HUD: goal note shows Free Play + total, moves pill, jar and change meter visible', s.hud.noteLabel.startsWith('Free Play') && s.hud.jar && s.hud.meter && s.hud.undo, { hud: s.hud });
  const p1 = findPath(s, (p, sum) => (sum === 100 ? 0 : sum) * 10 + p.length);
  const before1 = s.cells.slice();
  await drag(s, p1, { midShot: '04-mouse-drag-midchain-phone' });
  await idle(`${S}.movesPlayed === 1`);
  s = await state();
  step('mouse drag move resolved', s.movesPlayed === 1 && s.movesLeft === 19, { path: p1, values: p1.map(c => before1[c]) });
  await shot('05-after-mouse-move-phone');
  const p2 = findPath(s, (p, sum) => (sum === 100 ? 10000 : 0) + p.length);
  const s0 = s;
  await drag(s, p2, { touch: true });
  try { await idle(`${S}.movesPlayed === 2`); s = await state(); step('touch drag move resolved', true, { path: p2, values: p2.map(c => s0.cells[c]) }); }
  catch (e) { s = await state(); step('touch drag move resolved', false, { error: e.message, movesPlayed: s.movesPlayed }); }
  await sleep(900);
  await shot('06-after-touch-move-phone');
  const u0 = await state();
  await tapBtn('Undo');
  await pub();
  const u1 = await state();
  step('one undo restores the previous move ("Undone. One undo per try.")', u1.movesPlayed === u0.movesPlayed - 1 && u1.undoAvailable === false && /Undone/.test(u1.lastToast), { before: u0.movesPlayed, after: u1.movesPlayed, toast: u1.lastToast });
  await tap(16 + 28, 730 + 28);
  await pub();
  const u2 = await state();
  step('second undo is refused (button disabled)', u2.movesPlayed === u1.movesPlayed && !u2.buttons.find(b => b.n === 'Undo').on, { movesPlayed: u2.movesPlayed });
  s = await state();
  {
    let pair = null;
    for (let i = 0; i < s.cells.length && !pair; i++) for (const j of nbrs(s, i)) if (!TARGETS.has(s.cells[i] + s.cells[j])) { pair = [i, j]; break; }
    const mp = s.movesPlayed, ml = s.movesLeft;
    await drag(s, pair);
    await pub();
    const s2 = await state();
    const sum = pair.reduce((a, c) => a + s.cells[c], 0);
    step('invalid chain cancels with no penalty; reactive hint names the sum', s2.movesPlayed === mp && s2.movesLeft === ml && s2.cancels >= 1 && s2.tutorial.lastHint === `${sum}¢ isn't a coin. Make 5¢, 10¢, 25¢ or $1.`,
      { pair, values: pair.map(c => s.cells[c]), cancels: s2.cancels, hint: s2.tutorial.lastHint });
  }
  s = await state();
  {
    const p7 = findPath(s, (p) => p.length === 7 && !TARGETS.has(p.slice(0, 6).reduce((a, c) => a + s.cells[c], 0)) ? 1 : 0, { maxLen: 7, validOnly: false, minLen: 7 });
    const mp = s.movesPlayed, ch = s.capHits;
    await drag(s, p7, { midShot: '07-chain-cap-shake-phone', holdMs: 90 });
    await pub();
    const s2 = await state();
    step('chain cap: 7th coin refused (shake + "Six coins at most."), no move made', s2.capHits > ch && s2.movesPlayed === mp && s2.tutorial.lastHint === 'Six coins at most.', { capHits: s2.capHits, chainCap: s.chainCap, hint: s2.tutorial.lastHint });
  }

  // 8. play until a dollar: bill flies to the jar, jar label counts, Free Play refund, lifetime bills
  {
    let banked = false;
    for (let m = 0; m < 18 && !banked; m++) {
      s = await state();
      if (s.runOver || s.movesLeft <= 0) break;
      const p = findPath(s, (p, sum) => (sum === 100 ? 100000 : 0) + (sum === 25 ? 1000 : sum === 10 ? 500 : 0) + p.length);
      if (!p) break;
      const sum = p.reduce((a, c) => a + s.cells[c], 0);
      const mp = s.movesPlayed, ml = s.movesLeft, bank0 = s.bank, life0 = s.lifetimeBars;
      if (sum === 100) {
        await drag(s, p, { midShot: '08-dollar-midchain-phone', afterShot: { ms: 470, name: '09-bill-in-flight-phone' } });
        await idle(`${S}.movesPlayed === ${mp + 1}`);
        await sleep(900);
        const s2 = await state();
        const gained = s2.bank - bank0;
        step('dollar made: bill lands in the jar (label ' + s2.hud.jarLabel + '), Free Play moves refunded, lifetime bills +1', gained >= 100 && s2.movesLeft === ml - 1 + 2 * (gained / 100) && s2.lifetimeBars === life0 + 1 && s2.hud.jarLabel === money(s2.bank),
          { values: p.map(c => s.cells[c]), gained, movesLeft: s2.movesLeft, jar: s2.hud.jarLabel });
        await shot('10-after-dollar-phone');
        banked = true;
      } else {
        await drag(s, p);
        await idle(`${S}.movesPlayed === ${mp + 1}`);
      }
    }
    if (!banked) step('dollar made within 18 greedy moves', false, {});
  }

  // 9. Lab (5 taps on the version in Settings): Long chains preset -> Free Play with an unlimited chain; then defaults
  {
    await tapBtn('Pause');
    s = await state();
    step('pause opens', s.overlay === 'pause', { overlay: s.overlay });
    await tapBtn('PauseHome');
    await waitOverlay('confirm', 3000).catch(() => { });
    await tapBtn('ConfirmOk');
    await waitFor(`${S}.screen === "home"`, 5000, 'home');
    await tapBtn('Settings');
    for (let i = 0; i < 5; i++) await tapBtn('VersionTap', { waitMs: 120 });
    await waitOverlay('lab', 4000);
    await shot('11-lab-phone');
    await tapBtn('Preset');
    await tapBtn('LabDone');
    await sleep(600);
    await load(P('?unlockall=1&autostart=endless&mute=1'), phone);
    await idle();
    s = await state();
    step('Long chains preset -> Free Play with an unlimited chain', s.movesPlayed === 0 && s.chainCap === 42 && s.bar4Q === true, { chainCap: s.chainCap, bar4Q: s.bar4Q });
    const pl = findPath(s, (p, sum) => (sum === 100 ? -1000 : 0) + p.length * 10, { maxLen: 9 });
    if (pl && pl.length >= 7) {
      await drag(s, pl, { midShot: '12-long-chain-midchain-phone' });
      try { await idle(`${S}.movesPlayed === 1`); step('long chain (' + pl.length + ' coins) accepted with unlimited cap', true, { values: pl.map(c => s.cells[c]) }); }
      catch (e) { step('long chain accepted with unlimited cap', false, { path: pl, error: e.message }); }
    } else step('long chain available on board', false, { found: pl });
    // back to the default rules for the rest of the run
    await load(P('?mute=1'), phone);
    await tapBtn('Settings');
    for (let i = 0; i < 5; i++) await tapBtn('VersionTap', { waitMs: 120 });
    await waitOverlay('lab', 4000);
    await tapBtn('Defaults');
    await tapBtn('LabDone');
  }

  // 10. streak dollar (x2+) on a seeded debug board, run-over card with new best; then reload: best persisted
  const streakUrl = P('?autostart=run40&debug=streak&moves=4&seed=3&mute=1');
  async function playStreakRun(tag) {
    await load(streakUrl, phone);
    await idle();
    const order = [];
    for (let m = 0; m < 4; m++) {
      s = await state();
      const hotV = s.hot >= 0 ? s.cells[s.hot] : 0;
      const want = hotV === 0 ? 5 : hotV === 5 ? 10 : hotV === 10 ? 25 : 100;
      const p = findPath(s, (p, sum) => (sum === want ? 1000 : 0) + (s.hot >= 0 && p.includes(s.hot) ? 500 : 0) + (want === 5 && sum === 5 ? p.length : 0));
      order.push({ want, values: p.map(c => s.cells[c]), hot: s.hot >= 0 && p.includes(s.hot) });
      const mp = s.movesPlayed;
      const last = m === 3;
      await drag(s, p, last && tag === 'first' ? { midShot: '13-streak-dollar-midchain-phone', afterShot: { ms: 560, name: '14-streak-bill-flight-phone' } } : {});
      if (!last) await idle(`${S}.movesPlayed === ${mp + 1}`);
    }
    await waitOverlay('over', 8000);
    await sleep(tag === 'first' ? 380 : 700);
    return { s: await state(), order };
  }
  {
    const r1 = await playStreakRun('first');
    await shot('15-run-over-new-best-phone');
    step('streak dollar: x' + r1.s.lastMult + ' banked (streak >= 2), "Streak ×N" toast, paper confetti', r1.s.lastMult >= 2 && r1.s.confetti >= 1 && /^Streak ×\d$/.test(r1.s.lastToast), { lastMult: r1.s.lastMult, bank: r1.s.bank, toast: r1.s.lastToast });
    step('run-over card with new best', r1.s.runOver && r1.s.newBest === true && r1.s.runOverBest === r1.s.bank, { bank: r1.s.bank, runOverBest: r1.s.runOverBest });
    const r2 = await playStreakRun('second');
    step('best score persisted across reload', r2.s.newBest === false && r2.s.runOverBest === r1.s.bank && r2.s.bestThisMode === r1.s.bank, { firstBank: r1.s.bank, secondBank: r2.s.bank, bestAfterReload: r2.s.bestThisMode });
  }

  // 11. lifetime bills persisted across reload
  await load(P('?mute=1'), phone);
  s = await state();
  step('lifetime bill count persisted across reload', s.lifetimeBars >= 1, { lifetimeBars: s.lifetimeBars });

  // 12. forced dead board -> reshuffle ("No moves left — shuffling.")
  await load(P('?autostart=endless&debug=dead&mute=1'), phone);
  await idle();
  s = await state();
  await drag(s, [36, 37], { afterShot: { ms: 640, name: '16-dead-board-reshuffle-phone' } });
  await idle(`${S}.movesPlayed === 1`);
  await pub();
  s = await state();
  step('dead board detected and reshuffled', s.deadBoards === 1 && s.lastToast === 'No moves left — shuffling.', { deadBoards: s.deadBoards, toast: s.lastToast });

  // 13. aspect ratios 9:16 / 9:21 (portrait phones) + desktop letterbox
  for (const [nm, w, h] of [['9x16', 390, 693], ['9x21', 390, 910]]) {
    await load(P('?debug=frame&mute=1'), { width: w, height: h, deviceScaleFactor: 2, mobile: true });
    await sleep(1800);
    await shot(`17-game-${nm}`);
    await load(P('?debug=framehome&mute=1'), { width: w, height: h, deviceScaleFactor: 2, mobile: true });
    await shot(`18-home-${nm}`);
  }
  await load(P('?debug=frame&mute=1'), desktop);
  await sleep(1800);
  await shot('19-game-desktop');
  await load(P('?mute=1'), desktop);
  await shot('20-home-desktop');
}

// ================================================================== Cash Cow benchmark features
async function cashCowChecks() {
  shotDir = path.join(outDir, 'cashcow');
  fs.mkdirSync(shotDir, { recursive: true });
  const ptr = async (type, p) => send('Input.dispatchMouseEvent', { type: type === 'down' ? 'mousePressed' : type === 'move' ? 'mouseMoved' : 'mouseReleased', x: p.x, y: p.y, button: 'left', buttons: type === 'up' ? 0 : 1, clickCount: 1 });
  const glide = async (a, b) => { for (let k = 1; k <= 5; k++) { await ptr('move', { x: a.x + (b.x - a.x) * k / 5, y: a.y + (b.y - a.y) * k / 5 }); await sleep(30); } };
  const sumOf = (s, p) => p.reduce((a, c) => a + s.cells[c], 0);
  let s;

  // K1. drag-back deselect, repeatedly, back to the first coin; region (no links, no dimming) while dragging
  await load(P('?unlockall=1&autostart=endless&seed=42&mute=1'), phone);
  await idle();
  s = await state();
  {
    const p4 = findPath(s, (p, sum) => p.length === 4 && sum < 100 ? 1 : 0, { maxLen: 4, minLen: 4, validOnly: false });
    const rect = await canvasRect();
    const pts = p4.map(c => cellCss(s, rect, c));
    await ptr('move', pts[0]); await sleep(40);
    await ptr('down', pts[0]); await sleep(80);
    for (let i = 1; i < 4; i++) await glide(pts[i - 1], pts[i]);
    await pub();
    const fwd = await state();
    await shot('k01-drag-4-region-no-links');
    // round 4: per-coin selection (a soft fill per tile and a ring per coin, no outline round the group)
    step('cashcow: 4-coin drag fills each selected tile and rings each coin, no group outline, no link/line objects, no dimmed coins', fwd.chain.length === 4 && fwd.regionFills === 4 && fwd.selRings === 4 && fwd.regionEdges === 0 && fwd.linkObjects === 0 && fwd.dimmedCoins === 0 && fwd.halos === 0,
      { chain: fwd.chain, regionFills: fwd.regionFills, selRings: fwd.selRings, regionEdges: fwd.regionEdges, linkObjects: fwd.linkObjects, dimmedCoins: fwd.dimmedCoins, tag: fwd.tag });
    const lens = [];
    for (let i = 3; i >= 1; i--) { await glide(pts[i], pts[i - 1]); await pub(); const t = await state(); lens.push(t.chain.length); if (i === 2) await shot('k02-drag-back-two-coins'); }
    step('cashcow: dragging back onto the previous coin removes the last coin, repeatedly, back to the first', JSON.stringify(lens) === '[3,2,1]', { lengths: lens });
    const mp = (await state()).movesPlayed;
    await ptr('up', pts[0]); await sleep(500);
    const after = await state();
    step('cashcow: releasing on the single first coin spends no move', after.movesPlayed === mp && after.chain.length === 0, { movesPlayed: after.movesPlayed });
  }

  // K2. invalid release: soft cancel, no move spent
  s = await state();
  {
    let pair = null;
    for (let i = 0; i < s.cells.length && !pair; i++) for (const j of nbrs(s, i)) if (!TARGETS.has(s.cells[i] + s.cells[j])) { pair = [i, j]; break; }
    const mp = s.movesPlayed, ml = s.movesLeft, sc = s.softCancels, bank = s.bank;
    await drag(s, pair, { holdMs: 700 });
    await sleep(60);
    await shot('k03-invalid-release-soft-cancel');
    await sleep(500);
    const s2 = await state();
    step('cashcow: invalid release cancels softly, no move spent', s2.movesPlayed === mp && s2.movesLeft === ml && s2.bank === bank && s2.softCancels === sc + 1 && s2.chain.length === 0 && s2.regionFills === 0,
      { pair, values: pair.map(c => s.cells[c]), softCancels: s2.softCancels });
  }

  // K3. valid chain: tag shows the coin it will make; then drag off the board and let go: cancelled, no move spent
  s = await state();
  {
    const pv = findPath(s, (p, sum) => (sum === 25 ? 100 : sum === 10 ? 50 : sum === 5 ? 10 : -100) - p.length, { maxLen: 4 });
    const rect = await canvasRect();
    const pts = pv.map(c => cellCss(s, rect, c));
    const want = sumOf(s, pv);
    await ptr('move', pts[0]); await sleep(40);
    await ptr('down', pts[0]); await sleep(80);
    for (let i = 1; i < pts.length; i++) await glide(pts[i - 1], pts[i]);
    await pub();
    const v = await state();
    await shot('k04-valid-tag-shows-coin');
    step(`cashcow: valid sum ${want} - the tag shows the ${want}¢ coin it will make`, v.tag === 'coin:coin_' + want || (want === 100 && /^coin:(bill|bar)$/.test(v.tag)), { tag: v.tag, values: pv.map(c => s.cells[c]) });
    const off = { x: pts[pts.length - 1].x, y: rect.top + (s.grid.y - 0.12) * rect.height };
    await glide(pts[pts.length - 1], off);
    await pub();
    const o = await state();
    await shot('k05-off-board-let-go-to-cancel');
    const mp = o.movesPlayed, ml = o.movesLeft, oc = o.offBoardCancels;
    await ptr('up', off); await sleep(600);
    const o2 = await state();
    step('cashcow: dragging off the board shows "Let go to cancel"; letting go there cancels, no move spent', o.offBoard === true && /let go to cancel/i.test(o.tag) && o2.movesPlayed === mp && o2.movesLeft === ml && o2.offBoardCancels === oc + 1,
      { tag: o.tag, offBoard: o.offBoard, offBoardCancels: o2.offBoardCancels });
  }

  // K4. a non-dollar merge: "+N¢" floats up and the change meter fills by N ("N¢ toward $1"), jar unchanged
  s = await state();
  {
    const pm = findPath(s, (p, sum) => (sum === 25 ? 100 : sum === 10 ? 50 : sum === 5 ? 10 : -100) - p.length, { maxLen: 4 });
    const n = sumOf(s, pm), c0 = s.change, f0 = s.mergeFloats, bank0 = s.bank, mp = s.movesPlayed;
    await drag(s, pm, { holdMs: 150, afterShot: { ms: 330, name: 'k06-merge-float-gain' } });
    await idle(`${S}.movesPlayed === ${mp + 1}`);
    await sleep(900);
    const s2 = await state();
    await shot('k07-change-meter-after-merge');
    step(`cashcow: merge to ${n}¢ floats +${n}¢ and the change meter reads "${Math.min(100, c0 + n)}¢ toward $1" (jar unchanged)`, s2.change === c0 + n && s2.changeShown === Math.min(100, c0 + n) && s2.mergeFloats === f0 + 1 && s2.bank === bank0 && s2.hud.changeLabel === `${Math.min(100, c0 + n)}¢ toward $1`,
      { change: s2.change, changeLabel: s2.hud.changeLabel, mergeFloats: s2.mergeFloats });
  }

  // K5. a dollar: the bill flies to the jar, lands with a bounce, jar counts up, meter consumes 100
  await load(P('?autostart=run40&debug=streak&moves=8&seed=3&mute=1'), phone);
  await idle();
  s = await state();
  {
    const pb = findPath(s, (p, sum) => sum === 100 ? 100 - p.length : -1, { maxLen: 6 });
    const mp = s.movesPlayed, lb = s.landedBars, bars0 = s.bars, c0 = s.change;
    await drag(s, pb, { holdMs: 120, afterShot: { ms: 640, name: 'k08-bill-landing-in-jar' } });
    await sleep(90);
    await shot('k09-bill-bounce');
    await idle(`${S}.movesPlayed === ${mp + 1}`);
    await sleep(1000);
    const s2 = await state();
    await shot('k10-after-bill-jar-counted');
    step('cashcow: bill flies to the jar and lands (bounce), bills +1, jar counted up, meter consumed 100', s2.landedBars === lb + 1 && s2.bars === bars0 + 1 && s2.bank >= 100 && s2.change === Math.max(0, c0 - 100) && s2.hud.jarLabel === money(s2.bank),
      { landedBars: s2.landedBars, bars: s2.bars, bank: s2.bank, jar: s2.hud.jarLabel, change: s2.change });
  }

  // K6. Free Play with no move limit (?relaxed=1): moves are not spent, the pill shows ∞
  await load(P('?autostart=endless&relaxed=1&seed=42&mute=1'), phone);
  await idle();
  s = await state();
  {
    const p = findPath(s, (p, sum) => (sum === 100 ? -1000 : sum) - p.length, { maxLen: 4 });
    const ml = s.movesLeft;
    await playPath(p, { touch: false });
    await pub();
    const s2 = await state();
    await shot('k11-free-play-no-limit');
    step('cashcow: Free Play "No limit" spends no move and shows ∞', s2.relaxed === true && s2.movesPlayed === 1 && s2.movesLeft === ml && s2.hud.movesLabel === '∞', { relaxed: s2.relaxed, movesLeft: s2.movesLeft, pill: s2.hud.movesLabel });
  }

  // K7. refills below a box slide out from under it with fall timing (no pop in place)
  {
    let done = false;
    for (const L of campaign.levels.filter(l => l.board.some(r => /\dc\b/.test(r)))) {
      const toks = L.board.flatMap(r => r.trim().split(/\s+/));
      const crates = toks.map((t, i) => /c$/.test(t) ? i : -1).filter(i => i >= 0);
      await load(P(`?unlockall=1&level=${L.id}&mute=1`), phone2);
      await idle();
      s = await state();
      let best = null;
      for (const c of crates) {
        const near = new Set([c, ...nbrs(s, c)]);
        const below = [];
        for (let r = Math.floor(c / s.cols) + 2; r < s.rows; r++) below.push(r * s.cols + (c % s.cols));
        const p = findPath(s, (p, sum) => p.some(x => below.includes(x)) && !p.some(x => near.has(x) || crates.includes(x)) ? 100 - p.length : -1, { maxLen: 4 });
        if (p && p.some(x => below.includes(x)) && !p.some(x => near.has(x) || crates.includes(x)) && !(s.cells[c + s.cols] <= 0)) { best = p; break; }
      }
      if (!best) continue;
      const before = s.crateSlides, mp = s.movesPlayed;
      await drag(s, best, { touch: true, holdMs: 60, afterShot: { ms: 360, name: `k12-box-refill-midfall-level${L.id}` } });
      await waitFor(`${S} && ${S}.movesPlayed === ${mp + 1} && !${S}.busy`, 15000, 'box move');
      await pub();
      const a = await state();
      await shot(`k13-box-refill-settled-level${L.id}`);
      if (a.crateSlides > before) { step(`cashcow: refills under a box slide in with fall timing (level ${L.id}, ${a.crateSlides - before} coin(s))`, true, { path: best }); done = true; break; }
      try { fs.rmSync(path.join(shotDir, `k12-box-refill-midfall-level${L.id}.png`), { force: true }); fs.rmSync(path.join(shotDir, `k13-box-refill-settled-level${L.id}.png`), { force: true }); } catch { }
    }
    if (!done) step('cashcow: refills under a box slide in with fall timing', false, { note: 'no qualifying move found on any box level' });
  }
  shotDir = outDir;
}

// ================================================================== campaign
async function campaignChecks() {
  shotDir = path.join(outDir, 'campaign');
  fs.mkdirSync(shotDir, { recursive: true });
  let s;
  // C1. fresh progress -> level 1 directly; levels 1-3 by real touch drags (stored solutions), win card, Continue
  await load(P('?resetprogress=1&mute=1'), phone2);
  s = await state();
  step('campaign: fresh progress lands in level 1 (savings $0, highest 1)', s.screen === 'game' && s.level === 1 && s.savings === 0 && s.highest === 1, { level: s.level, savings: s.savings });
  for (let id = 1; id <= 3; id++) {
    await waitFor(`${S} && ${S}.screen === "game" && ${S}.level === ${id} && !${S}.goalCard`, 8000, 'goal card gone ' + id);
    await sleep(400);
    for (const p of solution(id)) await playPath(p, { touch: true });
    await waitOverlay('win', 15000);
    await sleep(1400);
    s = await state();
    step(`campaign: level ${id} won by touch (${solution(id).length} drags), level ${id + 1} unlocked`, s.levelStatus === 'Won' && s.highest === id + 1, { winCard: s.winCard, savings: s.savings });
    if (id === 1) await shot('c01-win-level1');
    if (id === 2) {
      // guided first wish: Buy -> home with the coach note -> tag -> buy card -> Buy
      await tapBtn('WinPrimary');
      await waitFor(`${S}.screen === "home" && ${S}.tutorial.homeCoach`, 6000, 'home coach');
      await tapBtn('WishTag');
      await waitOverlay('buy', 4000);
      await tapBtn('BuyButton');
      await waitFor(`${S}.bought[0] === 1`, 4000, 'bought');
      await sleep(900);
      await tapBtn('LevelButton');
    } else await tapBtn('WinPrimary');
    await waitFor(`${S} && ${S}.screen === "game" && ${S}.level === ${id + 1} && ${S}.overlay === ""`, 8000, 'level ' + (id + 1));
    step(`campaign: Continue -> level ${id + 1}`, true);
  }

  // C2. level 4: one undo per try, then the stored line still wins (levels are deterministic)
  {
    await waitFor(`${S} && !${S}.goalCard`, 8000, 'goal card gone 4');
    await sleep(2600);  // the coach (forced step) starts after the goal card
    s = await state();
    const p0 = solution(4)[0];
    // a forced step only accepts its own path; play it, undo it, play it again
    await playPath(p0);
    await sleep(300);
    const a = await state();
    if (a.overlay === '') {
      await tapBtn('Undo');
      await pub();
      const b = await state();
      step('campaign: undo restores the move in a level', b.movesPlayed === a.movesPlayed - 1 && b.movesLeft === a.movesLeft + 1 && b.undoAvailable === false, { before: a.movesPlayed, after: b.movesPlayed });
    } else step('campaign: undo restores the move in a level (level 4 ends on its first move; undo checked in core)', true, { overlay: a.overlay });
    s = await state();
    if (s.overlay === '') for (const q of solution(4).slice(s.movesPlayed)) await playPath(q);
    await waitOverlay('win', 15000);
    await sleep(1200);
    s = await state();
    step('campaign: level 4 won (same board, same refills)', s.levelStatus === 'Won' && s.highest === 5, { highest: s.highest });
    await tapBtn('WinPrimary');
  }

  // C3. level 5 by its coached steps; level 6 deliberate loss -> lose card -> Try Again (no unlock from a loss)
  {
    await waitFor(`${S} && ${S}.screen === "game" && ${S}.level === 5 && !${S}.goalCard`, 10000, 'level 5');
    await waitFor(`${S}.coach.finger`, 6000, 'coach L5');
    for (const p of solution(5)) { await waitFor(`${S}.coach.finger || ${S}.overlay !== ""`, 6000, 'coach step'); await playPath(p); }
    await waitOverlay('win', 15000);
    await sleep(1200);
    await tapBtn('WinPrimary');
    await waitFor(`${S} && ${S}.screen === "game" && ${S}.level === 6`, 8000, 'level 6');
    await idle();
    for (let m = 0; m < 40; m++) {
      s = await state();
      if (s.overlay || s.levelStatus !== 'Playing') break;
      const q = findPath(s, (p, sum) => (sum === 25 ? -1e6 : 0) + (sum === 5 ? 50 : 0) - p.length, { maxLen: 3 });
      if (!q) break;
      await playPath(q, { touch: m % 2 === 0 });
    }
    await waitOverlay('lose', 15000);
    await sleep(700);
    s = await state();
    step('campaign: deliberate loss (level 6) shows the lose card with 0 moves', s.level === 6 && s.levelStatus === 'Lost' && s.movesLeft === 0, { goals: s.goals });
    await shot('c02-lose-level6');
    await tapBtn('TryAgain');
    await pub();
    s = await state();
    step('campaign: Try Again restarts the level at once (no unlock from a loss)', s.screen === 'game' && s.level === 6 && s.movesPlayed === 0 && s.overlay === '' && s.highest === 6, { movesPlayed: s.movesPlayed, highest: s.highest });
  }

  // C4. autoplay hook: every level's calibrated solution through the real game, fresh progress, in order;
  //     each first win pays exactly pay + bills + change (the economy table) and the win card shows it
  {
    await load(P('?resetprogress=1&autoplay=1&speed=12&mute=1'), phone2);
    const t0 = Date.now();
    await waitFor(`${S} && ${S}.autoplay === "done"`, 900000, 'autoplay done');
  await sleep(2000); // PlayerPrefs reach IndexedDB asynchronously: let the last level's save land before navigating
    s = await state();
    const res = s.autoplayResults;
    const bad = res.filter(r => r.status !== 'Won' || r.highest !== Math.min(r.id + 1, campaign.levels.length) || r.error);
    step(`campaign: autoplay won all ${campaign.levels.length} levels in order (N+1 unlocked after N)`, res.length === campaign.levels.length && bad.length === 0,
      { played: res.length, failures: bad.slice(0, 8), seconds: Math.round((Date.now() - t0) / 1000) });
    const econBad = res.filter(r => r.pay !== payFor(r.id) || r.bills !== r.banked || r.change !== changePerMove * r.movesLeft || r.savingsDelta !== r.pay + r.bills + r.change || r.card !== '+' + money(r.pay + r.bills + r.change));
    const total = res.reduce((a, r) => a + r.savingsDelta, 0);
    step(`campaign: every win paid pay + bills + change per the economy table (pay ${payTable.map(money).join('/')}, ${changePerMove}¢ per move), card amount matches; total ${money(total)}`,
      econBad.length === 0 && payTable.length === 4 && JSON.stringify(s.payTable) === JSON.stringify(payTable), { mismatches: econBad.slice(0, 5), gamePay: s.payTable, reportPay: payTable });
    fs.writeFileSync(path.join(outDir, 'autoplay.json'), JSON.stringify(res, null, 1));
  }

  // C5. mid-play screenshots: IOU slips (level 31) and boxes + gaps (level 47), two solution moves in
  for (const [id, name] of [[31, 'c03-level31-ious-midplay'], [47, 'c04-level47-boxes-midplay']]) {
    await load(P(`?level=${id}&mute=1`), phone2);
    await idle();
    await waitFor(`${S} && !${S}.goalCard`, 5000, 'goal card');
    const sol = solution(id);
    await playPath(sol[0]);
    await sleep(500);
    s = await state();
    await drag(s, sol[1], { touch: true, midShot: name });
    await waitFor(`${S} && !${S}.busy && ${S}.movesPlayed === 2`, 15000, 'second move ' + id);
    await sleep(700);
    s = await state();
    await shot(name.replace('midplay', 'after2'));
    step(`campaign: level ${id} plays (${id === 31 ? 'IOUs' : 'boxes'}) - goals ${JSON.stringify(s.goals.map(g => g.phrase))}`, s.levelStatus === 'Playing' || s.levelStatus === 'Won', { goals: s.goals });
  }

  // C6. map, home, wish list after all 60: buy the next wish, reload, persisted
  await load(P('?screen=map&mute=1'), phone2);
  await sleep(900);
  s = await state();
  step('campaign: map opens (Maple Street, 60 nodes)', s.screen === 'map' && s.mapNodes === 60, { scroll: s.mapScrollY, nodes: s.mapNodes });
  await shot('c05-map-all-beaten');
  await load(P('?mute=1'), phone2);
  await sleep(500);
  await shot('c06-home-all-beaten');
  s = await state();
  const sv0 = s.savings, b0 = s.bought.reduce((a, b) => a + b, 0);
  await tapBtn('LaunchWishList');
  await waitOverlay('wishlist', 4000);
  await shot('c07-wishlist-all-beaten');
  const rows = (await state()).buttons.filter(b => b.n.startsWith('RowBuy_'));
  if (rows.length) {
    await tapBtn(rows[0].n);
    await waitOverlay('buy', 4000);
    const price = (await state()).buttons.find(b => b.n === 'BuyButton');
    await tapBtn('BuyButton');
    await sleep(1200);
    s = await state();
    const b1 = s.bought.reduce((a, b) => a + b, 0);
    step('campaign: buying a wish from the list spends savings and places it', b1 === b0 + 1 && s.savings < sv0, { savings: [sv0, s.savings], bought: s.bought });
    await shot('c08-home-after-buy');
    await load(P('?mute=1'), phone2);
    const s2 = await state();
    step('campaign: wishes + savings persisted across reload', s2.bought.reduce((a, b) => a + b, 0) === b1 && s2.savings === s.savings, { savings: s2.savings, bought: s2.bought });
  } else step('campaign: a wish is affordable after 60 levels', false, { savings: sv0 });

  // C7. mid-campaign state (reset, then win 1..22 by autoplay): home, map, wish list; win + lose cards on level 31
  await load(P('?resetprogress=1&autoplay=1&to=22&speed=12&mute=1'), phone2);
  await waitFor(`${S} && ${S}.autoplay === "done"`, 300000, 'autoplay 1-22');
  await sleep(2000); // PlayerPrefs reach IndexedDB asynchronously: let the last level's save land before navigating
  await load(P('?mute=1'), phone2);
  await sleep(600);
  await shot('c09-home-level23');
  await load(P('?screen=map&mute=1'), phone2);
  await sleep(900);
  await shot('c10-map-level23');
  await load(P('?screen=wishlist&mute=1'), phone2);
  await sleep(900);
  await shot('c11-wishlist-level23');
  await load(P('?unlockall=1&level=31&mute=1'), phone2);
  await idle();
  await waitFor(`${S} && !${S}.goalCard`, 5000, 'goal card');
  for (const p of solution(31)) await playPath(p);
  await waitOverlay('win', 15000);
  await sleep(1600);
  await shot('c12-win-level31');
  await load(P('?level=31&mute=1'), phone2);
  await idle();
  for (let m = 0; m < 40; m++) {
    s = await state();
    if (s.overlay || s.levelStatus !== 'Playing') break;
    const q = findPath(s, (p, sum) => -p.length, { maxLen: 4 });
    if (!q) break;
    await playPath(q);
  }
  await waitOverlay('lose', 15000);
  await sleep(900);
  s = await state();
  await shot('c13-lose-level31');
  step('campaign: level 31 lose card (HUD shows 0 moves, "left" strips for the missing goals)', s.overlay === 'lose' && s.movesLeft === 0, { movesLeft: s.movesLeft });
  shotDir = outDir;
}

// ================================================================== saving-up flow (new)
async function savingUpChecks() {
  // devicePixelRatio 2: headless Chrome's screenshot of this build stalls at 3x after a while in one page session
  // (frames keep running; the 3x layout itself is covered by the design phase)
  const phoneS = phone2;
  shotDir = path.join(outDir, 'savingup');
  fs.mkdirSync(shotDir, { recursive: true });
  let s;

  // S1. fresh save: level 1 at once, auto goal card (1.6 s), then the ghost finger on the exact coins with the rest dimmed
  await load(P('?resetprogress=1&mute=1'), phoneS, 0);
  await waitFor(`${S} && ${S}.screen === "game"`, 5000, 'game');
  s = await state();
  await shot('s01-first-launch-level1-goal-card');
  step('first session: a fresh save lands in level 1 (no menu, no home)', s.screen === 'game' && s.level === 1 && s.homeSeen === false && s.overlay === '', { screen: s.screen, level: s.level });
  step('goal card appears automatically on entry ("Make 2 nickels")', s.goalCard === true && s.goalCards >= 1 && s.goals[0].phrase === 'Make 2 nickels', { goalCard: s.goalCard, phrase: s.goals[0].phrase });
  await audit('level 1 + goal card');
  await waitFor(`${S} && !${S}.goalCard`, 4000, 'goal card auto-dismiss');
  step('goal card dismisses itself (about 1.6 s)', true);
  await waitFor(`${S}.coach.finger`, 4000, 'ghost finger');
  await sleep(700);
  s = await state();
  const sol1 = solution(1);
  step('ghost finger traces the exact coins of the first path; rest of the board dimmed; one short line', s.coach.finger && s.coach.restrict && JSON.stringify(s.coach.lit) === JSON.stringify(sol1[0]) && s.coach.dim === s.cells.length - sol1[0].length && s.tutorial.line === 'Drag across coins that add up to 5¢.',
    { coach: s.coach, line: s.tutorial.line });
  await shot('s02-level1-ghost-finger');
  await audit('level 1 coach');
  // a drag outside the lit path is refused (the lit coins shake), no move spent
  {
    const outside = [...Array(s.cells.length).keys()].filter(i => !sol1[0].includes(i));
    const pr = findPath(s, (p) => p.every(c => outside.includes(c)) ? 10 - p.length : -100, { maxLen: 5 });
    const sh = s.coach.shakes;
    await drag(s, pr || [outside[0], outside[1]], { touch: true });
    await pub();
    const s2 = await state();
    step('forced step: touches outside the lit path shake it and spend no move', s2.movesPlayed === 0 && s2.coach.shakes > sh, { shakes: s2.coach.shakes, path: pr });
  }
  await playPath(sol1[0], { touch: true });
  await pub();
  s = await state();
  step('first nickel made: coach line gone, goal note ticks to 1', s.tutorial.line === '' && s.hud.goalCounts[0] === '1' && !s.coach.restrict, { counts: s.hud.goalCounts });
  // idle 4 s in level 1 -> the finger shows one valid path once, no text
  await waitFor(`${S}.tutorial.idleHints >= 1 && ${S}.coach.finger`, 7000, 'idle finger');
  s = await state();
  step('idle 4 s in level 1: the finger shows one valid path (no text)', s.tutorial.idleHints >= 1 && s.tutorial.line === '' && !s.coach.restrict, { idleHints: s.tutorial.idleHints });
  await shot('s03-level1-idle-finger');
  await playPath(sol1[1], { touch: true });
  await waitOverlay('winseq', 5000);
  await sleep(500);
  await shot('s04-level1-well-saved-banner');
  await waitOverlay('win', 6000);
  await sleep(1200);
  s = await state();
  const e1 = { pay: payFor(1), bills: 0, change: changePerMove * (campaign.levels[0].moveLimit - sol1.length) };
  step(`level 1 win card: one button, ${money(e1.pay + e1.bills + e1.change)} = pay ${money(e1.pay)} + bills $0 + change ${e1.change}¢ (economy table)`,
    s.lastEarn.pay === e1.pay && s.lastEarn.bills === 0 && s.lastEarn.change === e1.change && s.savings === e1.pay + e1.change && s.winCard.amount === '+' + money(e1.pay + e1.change) && s.winCard.primary === 'Continue' && !s.winCard.next,
    { winCard: s.winCard, savings: s.savings });
  await shot('s05-level1-win-card');
  await audit('win card');
  await tapBtn('WinPrimary');
  await waitFor(`${S} && ${S}.screen === "game" && ${S}.level === 2`, 6000, 'level 2');
  s = await state();
  step('level 1 -> level 2 directly (no home, no start popup)', s.screen === 'game' && s.level === 2 && s.overlay === '' && s.homeSeen === false, { screen: s.screen, overlay: s.overlay });
  await shot('s06-level2-goal-card');

  // S2. level 2 (bend coach), then the guided first wish
  await waitFor(`${S}.coach.finger`, 6000, 'coach L2');
  s = await state();
  step('level 2 coach: "Paths can turn corners. Make 10¢."', s.tutorial.line === 'Paths can turn corners. Make 10¢.' && s.coach.restrict, { line: s.tutorial.line });
  await shot('s07-level2-coach');
  for (const p of solution(2)) await playPath(p, { touch: true });
  await waitOverlay('win', 9000);
  await sleep(1500);
  s = await state();
  step('level 2 win card offers the first wish: "Buy houseplant" as the one button', s.winCard.primary === 'Buy houseplant' && !s.winCard.next && s.savings >= 200 && s.savings < 400, { winCard: s.winCard, savings: s.savings });
  await shot('s08-level2-win-buy-houseplant');
  await tapBtn('WinPrimary');
  await waitFor(`${S}.screen === "home" && ${S}.tutorial.homeCoach`, 6000, 'home coach');
  await sleep(500);
  s = await state();
  step('home opens for the first time with a coach note on the wish tag', s.screen === 'home' && s.homeSeen && s.tutorial.homeCoach, {});
  await shot('s09-home-first-time-coach');
  await audit('home + first-wish coach');
  await tapBtn('WishTag');
  await waitOverlay('buy', 4000);
  await shot('s10-buy-card-houseplant');
  await audit('buy card');
  const sv = (await state()).savings;
  await tapBtn('BuyButton');
  await waitFor(`${S}.bought[0] === 1`, 4000, 'bought');
  await sleep(500);
  await shot('s11-houseplant-dropping-in');
  await sleep(900);
  s = await state();
  step('guided first purchase: Houseplant bought for $2, savings count down', s.bought[0] === 1 && s.savings === sv - 200 && s.tutorial.purchases === 1, { savings: s.savings, bought: s.bought });
  await shot('s12-home-after-first-wish');
  s = await state();
  step('after the purchase home shows Level 3 and the next wish', s.buttons.some(b => b.n === 'LevelButton') && !s.tutorial.homeCoach, {});

  // S3. Level button -> level 3 with the goal card (no start popup in the main loop); Undo tip; moves become change
  await tapBtn('LevelButton');
  await waitFor(`${S} && ${S}.screen === "game" && ${S}.level === 3`, 6000, 'level 3');
  s = await state();
  step('main loop: the Level button starts the level with the auto goal card, no start popup', s.goalCard === true && s.overlay === '' && s.startPopup === '', { overlay: s.overlay, goalCard: s.goalCard });
  await waitFor(`${S} && !${S}.goalCard`, 4000, 'goal card L3');
  await waitFor(`${S}.lastToast === "Made a mistake? Undo once per try."`, 4000, 'undo tip').catch(() => { });
  s = await state();
  step('level 3: Undo appears with its one-line tip', s.hud.undo && s.lastToast === 'Made a mistake? Undo once per try.', { toast: s.lastToast });
  await waitFor(`${S}.coach.finger`, 5000, 'coach L3');
  await shot('s13-level3-coach-undo-tip');
  const save3 = (await state()).savings;
  for (const p of solution(3)) await playPath(p, { touch: true });
  await waitOverlay('winseq', 5000);
  await sleep(1900);
  await shot('s14-level3-moves-become-change');
  await waitOverlay('win', 8000);
  await sleep(1300);
  s = await state();
  {
    const ml = campaign.levels[2].moveLimit - solution(3).length;
    const exp = payFor(3) + 0 + changePerMove * ml;
    // the jar first appears at level 4 (D.2), so level 3's change is added silently, like levels 1-2
    step(`level 3: ${ml} leftover moves pay ${changePerMove * ml}¢ as change (silently: the jar appears at level 4); savings +${money(exp)} (pay + bills + change)`, s.winCard.dimes === 0 && s.savings - save3 === exp && s.lastEarn.total === exp && /Change \d+¢/.test(s.winCard.breakdown),
      { dimes: s.winCard.dimes, delta: s.savings - save3, breakdown: s.winCard.breakdown });
  }
  await shot('s15-level3-win-card');
  await tapBtn(s.winCard.next ? 'WinNext' : 'WinPrimary');
  await waitFor(`${S} && ${S}.screen === "game" && ${S}.level === 4`, 6000, 'level 4');
  // tap to skip the win sequence (level 4)
  await waitFor(`${S}.coach.finger`, 6000, 'coach L4');
  s = await state();
  step('level 4 coach: "Make $1 and it goes in the jar."; jar and change meter appear', s.tutorial.line === 'Make $1 and it goes in the jar.' && s.hud.jar && s.hud.meter, { line: s.tutorial.line, hud: s.hud });
  await shot('s16-level4-coach-jar');
  for (const p of solution(4)) await playPath(p, { touch: true });
  await waitOverlay('winseq', 5000);
  await sleep(1900);
  await shot('s16b-level4-moves-become-change');
  await waitOverlay('win', 8000);
  await sleep(1200);
  s = await state();
  const e4 = { pay: payFor(4), bills: 100, change: changePerMove * (campaign.levels[3].moveLimit - solution(4).length) };
  step(`level 4: leftover moves fly into the jar as ${e4.change / changePerMove} dimes; savings pay ${money(e4.pay)} + bills $1 + change ${e4.change}¢`,
    s.winCard.dimes === e4.change / changePerMove && s.lastEarn.pay === e4.pay && s.lastEarn.bills === e4.bills && s.lastEarn.change === e4.change, { lastEarn: s.lastEarn, dimes: s.winCard.dimes });
  await tapBtn(s.winCard.next ? 'WinNext' : 'WinPrimary');

  // S4. level 5: two forced steps (make a coin, then the shiny coin into a $1 streak)
  await waitFor(`${S} && ${S}.screen === "game" && ${S}.level === 5`, 6000, 'level 5');
  await waitFor(`${S}.coach.finger`, 6000, 'coach L5');
  s = await state();
  step('level 5 step 1: "Make a coin first."', s.tutorial.line === 'Make a coin first.' && s.coach.restrict, { line: s.tutorial.line });
  await playPath(solution(5)[0], { touch: true });
  await waitFor(`${S}.coach.finger && ${S}.tutorial.line !== ""`, 6000, 'coach L5 b');
  s = await state();
  step('level 5 step 2: the shiny coin is part of the lit path ("Shiny coin. Use it in your next path for a streak.")', s.coach.lit.includes(s.hot) && s.tutorial.line === 'Shiny coin. Use it in your next path for a streak.', { hot: s.hot, lit: s.coach.lit, line: s.tutorial.line });
  await shot('s17-level5-shiny-coin');
  await playPath(s.coach.lit.length ? (await state()).coach.lit : solution(5)[1], { touch: true }).catch(() => { });
  await waitFor(`${S}.overlay === "winseq" || ${S}.overlay === "win" || ${S}.overlay === "ribbon" || ${S}.overlay === "lose" || ${S}.levelStatus !== "Playing"`, 8000, 'L5 end').catch(() => { });
  s = await state();
  if (s.levelStatus === 'Playing') { for (const p of solution(5).slice(s.movesPlayed)) await playPath(p); }
  if ((await state()).overlay === 'winseq') {
    const tSkip = Date.now();
    await tap(195, 420, 100);
    await waitOverlay('win', 3000);
    step('the win sequence is skippable with one tap (level 5)', Date.now() - tSkip < 2500, { ms: Date.now() - tSkip });
  }
  await waitOverlay('win', 9000);
  await sleep(1200);
  await tapBtn((await state()).winCard.next ? 'WinNext' : 'WinPrimary');
  await waitFor(`${S} && ${S}.screen === "game" && ${S}.level === 6`, 6000, 'level 6');

  // S5. lose card: retry in one tap (level 6, never making a quarter)
  await waitFor(`${S} && !${S}.goalCard`, 4000, 'goal card L6');
  await idle();
  for (let m = 0; m < 40; m++) {
    s = await state();
    if (s.overlay || s.levelStatus !== 'Playing') break;
    const q = findPath(s, (p, sum) => (sum === 25 ? -1e6 : 0) + (sum === 5 ? 50 : 0) - p.length, { maxLen: 3 });
    if (!q) break;
    await playPath(q, { touch: true });
  }
  await waitOverlay('ribbon', 5000).catch(() => { });
  await sleep(300);
  await shot('s18-out-of-moves-ribbon');
  await waitOverlay('lose', 5000);
  await sleep(700);
  s = await state();
  await shot('s19-lose-card');
  await audit('lose card');
  step('lose card: "So close." with the missing goal and Try Again', s.overlay === 'lose' && s.buttons.some(b => b.n === 'TryAgain') && s.buttons.some(b => b.n === 'LoseHome'), {});
  await tapBtn('TryAgain');
  await pub();
  s = await state();
  step('lose card: Try Again restarts the level in one tap', s.screen === 'game' && s.level === 6 && s.movesPlayed === 0 && s.overlay === '', { movesPlayed: s.movesPlayed, overlay: s.overlay });

  // S6. pause: toggles with visible state; Restart and Home ask first
  await waitFor(`${S} && !${S}.goalCard`, 4000, 'goal card');
  await idle();
  s = await state();
  await playPath(findPath(s, (p, sum) => -p.length, { maxLen: 3 }), { touch: true });
  await tapBtn('Pause');
  await waitOverlay('pause', 3000);
  await shot('s20-pause');
  await audit('pause');
  s = await state();
  const snd0 = s.buttons.find(b => b.n === 'SoundToggle').toggle;
  await tapBtn('SoundToggle');
  await pub();
  s = await state();
  step('pause toggles show their state (Sound ' + (snd0 ? 'On -> Off' : 'Off -> On') + ')', s.buttons.find(b => b.n === 'SoundToggle').toggle === !snd0 && s.sound === !snd0, {});
  await tapBtn('SoundToggle');
  await tapBtn('Restart');
  await waitOverlay('confirm', 3000);
  await shot('s21-restart-confirm');
  await audit('restart confirm');
  await tapBtn('ConfirmCancel');
  await pub();
  s = await state();
  step('Restart asks first; Cancel keeps the try', s.movesPlayed === 1 && s.overlay === 'pause', { movesPlayed: s.movesPlayed, overlay: s.overlay });
  await tapBtn('Restart');
  await waitOverlay('confirm', 3000);
  await tapBtn('ConfirmOk');
  await pub();
  s = await state();
  step('Restart confirmed: the level restarts', s.movesPlayed === 0 && s.overlay === '', { movesPlayed: s.movesPlayed });
  await waitFor(`${S} && !${S}.goalCard`, 4000, 'goal card');
  await idle();
  s = await state();
  await playPath(findPath(s, (p, sum) => -p.length, { maxLen: 3 }), { touch: true });
  await tapBtn('Pause');
  await tapBtn('PauseHome');
  await waitOverlay('confirm', 3000);
  await shot('s22-home-confirm');
  await tapBtn('ConfirmOk');
  await waitFor(`${S}.screen === "home"`, 5000, 'home');
  step('Home from pause asks first (moves were made), then goes home', true);

  // S7. padlocked modes (highest 6: Map open, Daily Deal and Free Play locked with "Level 5"... until 5 is beaten)
  s = await state();
  await shot('s23-home-after-level5');
  await audit('home');
  {
    const lab = n => s.buttons.find(b => b.n === n);
    step('launcher: Map unlocked after level 3', !!lab('LaunchMap'), {});
  }
  await load(P('?resetprogress=1&autoplay=1&to=3&speed=12&mute=1'), phoneS);
  await waitFor(`${S} && ${S}.autoplay === "done"`, 120000, 'autoplay 1-3');
  await sleep(2000); // PlayerPrefs reach IndexedDB asynchronously: let the last level's save land before navigating
  await load(P('?mute=1'), phoneS);
  await sleep(600);
  s = await state();
  await shot('s24-home-padlocked-modes');
  await tapBtn('LaunchDailyDeal');
  await pub();
  const s2 = await state();
  step('padlocked Daily Deal: tap shows "Unlocks at level 5" and stays home', s2.screen === 'home' && s2.overlay === '' && s2.lastToast === 'Unlocks at level 5', { toast: s2.lastToast, screen: s2.screen, overlay: s2.overlay, highest: s2.highest });
  await tapBtn('LaunchFreePlay');
  await pub();
  const s3 = await state();
  step('padlocked Free Play: same, no refusal screen', s3.screen === 'home' && s3.lastToast === 'Unlocks at level 5', { toast: s3.lastToast, screen: s3.screen });
  await shot('s25-padlocked-tap-toast');
  await tapBtn('LaunchMap');
  await waitFor(`${S}.screen === "map"`, 5000, 'map');
  await sleep(700);
  await shot('s26-map');
  await audit('map');

  // S8. start popup only from the map: current node -> popup with the level's goals and moves -> Play (no goal card)
  s = await state();
  const cur = s.nextLevel;
  await tapBtn('Node' + cur);
  await waitOverlay('start', 3000);
  await sleep(400);
  s = await state();
  step(`map node -> start popup "Level ${cur} | ... | ${campaign.levels[cur - 1].moveLimit} moves" (moves match the level)`, s.startPopup.startsWith(`Level ${cur} |`) && s.startPopup.endsWith(`${campaign.levels[cur - 1].moveLimit} moves`), { startPopup: s.startPopup });
  await shot('s27-start-popup-from-map');
  await audit('start popup');
  await tapBtn('Play');
  await waitFor(`${S} && ${S}.screen === "game" && ${S}.level === ${cur}`, 5000, 'play from popup');
  await pub();
  s = await state();
  step('Play from the popup: no goal card on top (the popup showed the goals)', s.goalCard === false && s.overlay === '', { goalCard: s.goalCard });
  await shot('s28-level-from-map');
  await audit('gameplay HUD (level ' + cur + ')');

  // S9. settings (from the home gear), info cards, Lab is hidden behind 5 taps on the version
  await load(P('?mute=1'), phoneS);
  await tapBtn('Settings');
  await waitOverlay('settings', 3000);
  await sleep(400);
  await shot('s29-settings');
  await audit('settings');
  await tapBtn('Privacy');
  await waitOverlay('info', 3000);
  await shot('s30-privacy');
  await audit('privacy card');
  await tapBtn('InfoOk');
  await sleep(300);
  for (let i = 0; i < 5; i++) await tapBtn('VersionTap', { waitMs: 120 });
  await waitOverlay('lab', 3000);
  await audit('lab');
  await tapBtn('LabDone');

  // S10. wish list sheet + Free Play + Daily Deal (all unlocked)
  await load(P('?unlockall=1&savings=3000&mute=1'), phoneS);
  await tapBtn('LaunchWishList');
  await waitOverlay('wishlist', 3000);
  await sleep(500);
  await shot('s31-wishlist');
  await audit('wish list');
  await load(P('?mute=1'), phoneS);
  await tapBtn('LaunchDailyDeal');
  await waitOverlay('start', 3000);
  s = await state();
  step('Daily Deal opens its start popup ("Today\'s deal: Save $12", 40 moves)', /^Daily Deal \| Today's deal: Save \$12 \| 40 moves$/.test(s.startPopup), { startPopup: s.startPopup });
  await shot('s32-daily-deal-popup');
  await audit('daily deal popup');
  await tapBtn('Play');
  await waitFor(`${S} && ${S}.screen === "game" && ${S}.daily === true`, 5000, 'daily');
  await pub();
  s = await state();
  step('Daily Deal plays today\'s board with the goal note "Today\'s deal"', s.hud.noteLabel === "Today's deal" && s.movesLeft === 40, { hud: s.hud });
  await shot('s33-daily-deal-board');
  // round 2: the Free Play tab opens the Free Play popup (Play; "Resume run" once a run was left via Home)
  await load(P('?mute=1'), phoneS);
  await tapBtn('LaunchFreePlay');
  await waitOverlay('freeplay', 3000);
  s = await state();
  step('Free Play tab opens the Free Play popup (no run yet: no Resume)', !(s.buttons || []).some(x => x.n === 'ResumeRun' && x.on), { overlay: s.overlay });
  await shot('s34a-free-play-popup');
  await audit('free play popup');
  await tapBtn('FreePlayGo');
  await waitFor(`${S} && ${S}.screen === "game" && ${S}.mode === "endless"`, 5000, 'free play');
  await idle();
  await shot('s34-free-play');
  await audit('free play');
  s = await state();
  await playPath(findPath(s, (p, sum) => -p.length, { maxLen: 3 }));
  await idle();
  const fpMoves = (await state()).movesPlayed;
  await tapBtn('Pause');
  await tapBtn('PauseHome');
  await waitOverlay('confirm', 3000).catch(() => { });
  await tapBtn('ConfirmOk', { timeout: 3000 }).catch(() => { });
  await waitFor(`${S}.screen === "home"`, 5000, 'home');
  await tapBtn('LaunchFreePlay');
  await waitOverlay('freeplay', 3000);
  await shot('s34b-free-play-resume');
  await tapBtn('ResumeRun');
  await waitFor(`${S} && ${S}.screen === "game" && ${S}.mode === "endless"`, 5000, 'resume');
  s = await state();
  step('Free Play popup offers "Resume run" after leaving a run via Home; it resumes the same run', s.movesPlayed === fpMoves && fpMoves >= 1, { movesPlayed: s.movesPlayed, before: fpMoves });
  await load(P('?autostart=run40&debug=streak&moves=1&seed=3&mute=1'), phoneS);
  await idle();
  s = await state();
  await playPath(findPath(s, (p, sum) => -p.length, { maxLen: 3 }));
  await waitOverlay('over', 6000);
  await sleep(600);
  await shot('s35-run-over');
  await audit('run over card');

  // S11. save migration from an old star-based save (v1): stars -> savings, items kept, no wipe, no crash
  {
    const stars = [3, 2, 3, 1, 2, 3, 3, 2, 1, 2, ...Array(50).fill(0)];
    const v1 = { version: 1, highest: 11, stars, spent: 9, built: ['1:lights', '1:floor'] };
    const exp = 10 * payFor(1) + (stars.reduce((a, b) => a + b, 0) - 9) * 100;
    await load(P('?v1save=' + encodeURIComponent(JSON.stringify(v1)) + '&mute=1'), phoneS);
    await sleep(500);
    s = await state();
    step(`v1 star save migrates: 10 beaten levels x pay + 13 unspent stars x $1 = ${money(exp)}, 2 wishes kept, highest 11, lands on home`,
      s.migratedFrom === 1 && s.savings === exp && s.bought[0] === 2 && s.beaten === 10 && s.highest === 11 && s.screen === 'home' && s.homeSeen,
      { savings: s.savings, bought: s.bought, beaten: s.beaten, highest: s.highest, note: s.loadNote });
    await shot('s36-home-after-v1-migration');
    await load(P('?mute=1'), phoneS);
    s = await state();
    step('migrated save persists as v2 (reload keeps savings and wishes)', s.savings === exp && s.bought[0] === 2, { savings: s.savings });
    await load(P('?v1save=' + encodeURIComponent('{not json') + '&mute=1'), phoneS);
    s = await state();
    step('an unreadable v1 save starts fresh without crashing', s.savings === 0 && s.highest === 1 && s.screen === 'game' && s.level === 1, { note: s.loadNote, screen: s.screen });
  }

  // S12. 9:16 phone (390 x 693): gameplay + home
  await load(P('?unlockall=1&level=12&mute=1'), { width: 390, height: 693, deviceScaleFactor: 2, mobile: true });
  await sleep(2400);
  await shot('s37-level12-9x16');
  await audit('gameplay 9:16');
  await load(P('?mute=1'), { width: 390, height: 693, deviceScaleFactor: 2, mobile: true });
  await sleep(600);
  await shot('s38-home-9x16');
  await audit('home 9:16');
  shotDir = outDir;
}

try {
  await connect();
  listeners.push(onConsole);
  await send('Runtime.enable'); await send('Log.enable'); await send('Page.enable');
  report.gpu = await evaluate(`(() => { const c = document.createElement('canvas'); const gl = c.getContext('webgl2'); if (!gl) return 'no webgl2';
    const e = gl.getExtension('WEBGL_debug_renderer_info'); return e ? gl.getParameter(e.UNMASKED_RENDERER_WEBGL) : gl.getParameter(gl.RENDERER); })()`);
  step('GPU renderer is hardware (not SwiftShader)', !/swiftshader|software/i.test(report.gpu || ''), { renderer: report.gpu });
  await send('Emulation.setTouchEmulationEnabled', { enabled: true, maxTouchPoints: 5 });
  for (const [ph, fn] of [['core', coreChecks], ['cashcow', cashCowChecks], ['campaign', campaignChecks], ['savingup', savingUpChecks], ['design', designChecks]]) {
    if (!runs(ph)) continue;
    phaseName = ph;
    try { await fn(); } catch (e) { step(`${ph}: harness`, false, { error: String(e && e.stack || e).slice(0, 600) }); try { await shot(`${ph}-harness-failure`); } catch { } }
    shotDir = outDir;
  }
} catch (e) {
  step('harness', false, { error: String(e && e.stack || e) });
} finally {
  fs.writeFileSync(path.join(outDir, 'console.log'), log.join('\n'));
  fs.writeFileSync(path.join(outDir, 'report.json'), JSON.stringify(report, null, 2));
  const byPhase = {};
  for (const st of report.steps) { const k = st.phase || 'setup'; byPhase[k] = byPhase[k] || [0, 0]; byPhase[k][st.ok ? 0 : 1]++; }
  console.log('summary: ' + Object.entries(byPhase).map(([k, [p, f]]) => `${k} ${p}/${p + f}`).join(', ') + ` | total ${report.steps.filter(x => x.ok).length}/${report.steps.length}`);
  console.log(`console: ${report.console.total} messages, ${report.console.errors.length} errors, ${report.console.warnings.length} warnings, ${report.console.astc} ASTC notices, ${report.console.unityFormatProbe || 0} Unity format-probe warnings`);
  for (const e of report.console.errors.slice(0, 20)) console.log('  ERROR ' + e.slice(0, 300));
  for (const w of [...new Set(report.console.warnings)].slice(0, 15)) console.log('  WARN  ' + w.slice(0, 300));
  try { ws && ws.close(); } catch { }
  chrome.kill();
  await sleep(500);
  try { fs.rmSync(profile, { recursive: true, force: true }); } catch { }
  process.exit(report.steps.every(s => s.ok) ? 0 : 1);
}
