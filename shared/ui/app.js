// 두 프로그램 공통: C# 과 메시지 주고받기 · 테마 · 알림
const $ = (s) => document.querySelector(s);
const host = window.chrome.webview;
const post = (cmd, data = {}) => host.postMessage({ cmd, ...data });

const mq = matchMedia('(prefers-color-scheme: dark)');
let picked = '';
function theme() {
  const t = picked || (mq.matches ? 'dark' : 'light');
  document.documentElement.dataset.theme = t;
  const b = $('[data-theme-btn]');
  b.textContent = t === 'dark' ? '☀' : '☾';
  b.setAttribute('aria-label', t === 'dark' ? '라이트 모드로' : '다크 모드로');
}
$('[data-theme-btn]').onclick = () => {
  picked = document.documentElement.dataset.theme === 'dark' ? 'light' : 'dark';
  post('theme', { theme: picked });
  theme();
};
mq.onchange = theme;
theme();

$('[data-min]').onclick = () => post('minimize');
$('[data-close]').onclick = () => post('close');

let toastTimer;
function toast(text) {
  const e = $('.toast');
  e.textContent = text;
  e.classList.add('show');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => e.classList.remove('show'), 1800);
}

function show(setting) {
  $('#main').hidden = setting;
  $('#setting').hidden = !setting;
}

function renderLog(rows, emptyText, html) {
  $('#log').innerHTML = rows.length
    ? rows.map((r) => `<div><span class="muted">${r.time}</span><span>${html(r)}</span></div>`).join('')
    : `<span class="muted">${emptyText}</span>`;
}
const arrow = (direction) => (direction === 'next' ? '다음 ▶' : '◀ 이전');

function renderUpdate(u) {
  $('#version').textContent = `버전 ${u.current}`;
  $('#update').hidden = !u.available;
  if (!u.available) return;
  const busy = u.percent !== null;
  $('#update-text').textContent = `새 버전 ${u.available}이 있어요`;
  $('#install').textContent = busy ? `${u.percent}%` : '업데이트';
  $('#install').disabled = busy || !!u.blocked;
  $('#update-note').textContent = u.blocked ?? '설치하면 프로그램이 다시 시작됩니다';
}
$('#install').onclick = () => post('update');

function listen(render) {
  host.addEventListener('message', ({ data }) => {
    if (data.type === 'toast') return toast(data.text);
    if (data.type === 'update') return renderUpdate(data);
    picked = data.theme;
    theme();
    render(data);
  });
  post('ready');
}
