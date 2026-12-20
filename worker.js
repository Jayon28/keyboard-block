const PAGE = `<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>键盘鼠标远程开关</title>
<style>
  body { font-family: -apple-system, "Segoe UI", "Microsoft YaHei", sans-serif; margin: 0; padding: 24px; background: #111418; color: #e8eaed; }
  h1 { font-size: 20px; margin: 0 0 4px; }
  .sub { color: #9aa0a6; font-size: 13px; margin-bottom: 24px; }
  .card { background: #1c2128; border: 1px solid #30363d; border-radius: 14px; padding: 18px; margin-bottom: 16px; display: flex; align-items: center; justify-content: space-between; }
  .name { font-size: 17px; font-weight: 600; }
  .state { font-size: 13px; color: #9aa0a6; margin-top: 4px; }
  .state.on { color: #ff7b72; }
  .switch { position: relative; width: 62px; height: 34px; flex: none; }
  .switch input { opacity: 0; width: 0; height: 0; }
  .track { position: absolute; inset: 0; background: #3a4048; border-radius: 999px; transition: .2s; cursor: pointer; }
  .track:before { content: ""; position: absolute; width: 26px; height: 26px; left: 4px; top: 4px; background: #e8eaed; border-radius: 50%; transition: .2s; }
  .switch input:checked + .track { background: #d0382c; }
  .switch input:checked + .track:before { transform: translateX(28px); }
  #keyrow { margin-top: 20px; }
  #keyrow input { width: 100%; box-sizing: border-box; padding: 10px; border-radius: 8px; border: 1px solid #30363d; background: #0d1117; color: #e8eaed; }
  .err { color: #ff7b72; font-size: 13px; min-height: 18px; }
  .bigbtn { width: 100%; padding: 14px; font-size: 16px; font-weight: 600; border-radius: 12px; border: 1px solid #30363d; background: #21262d; color: #e8eaed; cursor: pointer; }
  .bigbtn:active { background: #d0382c; }
  .bigbtn:disabled { opacity: .5; }
</style>
</head>
<body>
<h1>键盘 / 鼠标远程开关</h1>
<div class="sub">开关打开 = 屏蔽本机物理设备（串流输入不受影响）。电脑端实时推送，拨动立即生效。</div>

<div class="card">
  <div><div class="name">本地键盘</div><div class="state" id="kbState">读取中…</div></div>
  <label class="switch"><input type="checkbox" id="kb"><span class="track"></span></label>
</div>
<div class="card">
  <div><div class="name">本地鼠标</div><div class="state" id="msState">读取中…</div></div>
  <label class="switch"><input type="checkbox" id="ms"><span class="track"></span></label>
</div>
<div class="card">
  <div><div class="name">全部屏蔽</div><div class="state" id="allState">键盘 + 鼠标一起</div></div>
  <label class="switch"><input type="checkbox" id="all"><span class="track"></span></label>
</div>
<div class="card">
  <div><div class="name">显示器</div><div class="state" id="monState">点按钮立即关闭显示器（电脑不睡）</div></div>
</div>
<button class="bigbtn" id="monOff">关闭显示器</button>

<div class="err" id="err"></div>
<div id="keyrow" style="display:none">
  <div class="sub">首次使用粘贴一次控制密钥（之后自动记住）：</div>
  <input id="key" type="password" placeholder="控制密钥">
</div>

<script>
let KEY = localStorage.getItem('kbkey') || new URLSearchParams(location.search).get('k') || '';
if (KEY) { localStorage.setItem('kbkey', KEY); history.replaceState(null, '', location.pathname); }
const $ = id => document.getElementById(id);
function showKeyRow() { $('keyrow').style.display = 'block'; }
if (!KEY) showKeyRow();
$('key').addEventListener('change', e => { KEY = e.target.value.trim(); localStorage.setItem('kbkey', KEY); connectWs(); refresh(); });

async function api(path, opts) {
  opts = opts || {};
  opts.headers = Object.assign({ 'X-Key': KEY, 'Content-Type': 'application/json' }, opts.headers || {});
  const r = await fetch(path, opts);
  if (r.status === 403) { showKeyRow(); throw new Error('密钥不对'); }
  if (!r.ok) throw new Error('HTTP ' + r.status);
  return r.json();
}
function render(s) {
  $('kb').checked = !!s.kb;
  $('ms').checked = !!s.mouse;
  $('all').checked = !!s.kb && !!s.mouse;
  $('kbState').textContent = s.kb ? '已屏蔽' : '未屏蔽';
  $('kbState').className = 'state' + (s.kb ? ' on' : '');
  $('msState').textContent = s.mouse ? '已屏蔽' : '未屏蔽';
  $('msState').className = 'state' + (s.mouse ? ' on' : '');
  $('allState').textContent = (s.kb && s.mouse) ? '已全部屏蔽' : '键盘 + 鼠标一起';
  $('allState').className = 'state' + ((s.kb && s.mouse) ? ' on' : '');
}
let ws = null, wsOpen = false;
function connectWs() {
  if (!KEY) return;
  try { if (ws) ws.close(); } catch (e) {}
  const proto = location.protocol === 'https:' ? 'wss://' : 'ws://';
  ws = new WebSocket(proto + location.host + '/ws?k=' + encodeURIComponent(KEY));
  ws.onopen = () => { wsOpen = true; $('err').textContent = ''; };
  ws.onmessage = ev => { try { const s = JSON.parse(ev.data); if (!s.action) render(s); } catch (e) {} };
  ws.onclose = () => { wsOpen = false; setTimeout(connectWs, 5000); };
  ws.onerror = () => { wsOpen = false; try { ws.close(); } catch (e) {} };
}
async function refresh() {
  if (!KEY || wsOpen) return;
  try { render(await api('/state')); $('err').textContent = ''; }
  catch (e) { $('err').textContent = '读取失败：' + e.message; }
}
async function setVar(patch) {
  try { render(await api('/set', { method: 'POST', body: JSON.stringify(patch) })); $('err').textContent = ''; }
  catch (e) { $('err').textContent = '设置失败：' + e.message; refresh(); }
}
$('monOff').addEventListener('click', async () => {
  const btn = $('monOff');
  btn.disabled = true;
  try {
    const r = await api('/monitor-off', { method: 'POST', body: '{}' });
    $('monState').textContent = r.notified > 0 ? '已发送，显示器应已关闭' : '电脑端不在线，没发出去';
    $('err').textContent = '';
  } catch (e) { $('err').textContent = '关闭显示器失败：' + e.message; }
  setTimeout(() => { btn.disabled = false; }, 1500);
});
$('kb').addEventListener('change', e => setVar({ kb: e.target.checked }));
$('ms').addEventListener('change', e => setVar({ mouse: e.target.checked }));
$('all').addEventListener('change', e => setVar({ kb: e.target.checked, mouse: e.target.checked }));
connectWs();
refresh();
setInterval(refresh, 3000);
</script>
</body>
</html>`;

function json(obj, status) {
  return new Response(JSON.stringify(obj), {
    status: status || 200,
    headers: { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' }
  });
}

export class StateDO {
  constructor(state, env) {
    this.state = state;
    this.storage = state.storage;
  }
  async current() {
    return (await this.storage.get('state')) || { kb: false, mouse: false };
  }
  broadcast(cur) {
    const msg = JSON.stringify(cur);
    for (const ws of this.state.getWebSockets()) {
      try { ws.send(msg); } catch (e) {}
    }
  }
  broadcastCommand(cmd) {
    const msg = JSON.stringify(cmd);
    let n = 0;
    for (const ws of this.state.getWebSockets()) {
      try { ws.send(msg); n++; } catch (e) {}
    }
    return n;
  }
  async fetch(request) {
    const url = new URL(request.url);
    if (url.pathname === '/ws') {
      if (request.headers.get('Upgrade') !== 'websocket') {
        return json({ error: 'expected websocket' }, 426);
      }
      const pair = new WebSocketPair();
      const client = pair[0];
      const server = pair[1];
      this.state.acceptWebSocket(server);
      try { server.send(JSON.stringify(await this.current())); } catch (e) {}
      return new Response(null, { status: 101, webSocket: client });
    }
    if (url.pathname === '/state') {
      return json(await this.current());
    }
    if (url.pathname === '/set') {
      let patch;
      try { patch = await request.json(); } catch (e) { return json({ error: 'bad json' }, 400); }
      const cur = await this.current();
      if (typeof patch.kb === 'boolean') cur.kb = patch.kb;
      if (typeof patch.mouse === 'boolean') cur.mouse = patch.mouse;
      await this.storage.put('state', cur);
      this.broadcast(cur);
      return json(cur);
    }
    if (url.pathname === '/monitor-off') {
      // One-shot command: broadcast only to currently connected clients, never stored,
      // so a reconnecting client never fires a stale monitor-off.
      const notified = this.broadcastCommand({ action: 'monitor_off', ts: Date.now() });
      return json({ ok: true, notified });
    }
    return json({ error: 'not found' }, 404);
  }
  async webSocketMessage(ws, message) {
    // Any client message (e.g. the PC client's heartbeat "ping") gets the current state back.
    try { ws.send(JSON.stringify(await this.current())); } catch (e) {}
  }
  webSocketClose(ws, code, reason, wasClean) {}
  webSocketError(ws, error) {}
}

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (url.pathname === '/' || url.pathname === '/index.html') {
      return new Response(PAGE, { headers: { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store' } });
    }
    const key = request.headers.get('X-Key') || url.searchParams.get('k');
    if (!env.CONTROL_KEY || key !== env.CONTROL_KEY) return json({ error: 'forbidden' }, 403);
    if ((url.pathname === '/state' && request.method === 'GET') ||
        (url.pathname === '/set' && request.method === 'POST') ||
        (url.pathname === '/monitor-off' && request.method === 'POST') ||
        (url.pathname === '/ws' && request.method === 'GET')) {
      const stub = env.KBDO.get(env.KBDO.idFromName('global'));
      return stub.fetch(request);
    }
    return json({ error: 'not found' }, 404);
  }
};
