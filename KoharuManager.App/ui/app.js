'use strict';
// 화면: 창 껍데기(C#)와 chrome.webview 메시지로 주고받는다. 요청은 {id, cmd, args}, 답은 {id, ok, result|error}, 알림은 {event}.
const $ = (id) => document.getElementById(id);
const pending = new Map();
let seq = 1;
function call(cmd, args = {}, files = null) {
  return new Promise((resolve, reject) => {
    const id = seq++;
    pending.set(id, { resolve, reject });
    // files: 떨군 파일. 화면은 경로를 모르므로 파일째 넘기면 프로그램이 경로를 읽는다
    if (files) window.chrome.webview.postMessageWithAdditionalObjects({ id, cmd, args }, files);
    else window.chrome.webview.postMessage({ id, cmd, args });
  });
}
window.chrome.webview.addEventListener('message', (e) => {
  const m = e.data;
  if (m.event === 'progress') { if (st.busy) $('status').textContent = m.msg; log(m.msg); return; }
  if (m.event === 'bundle') { onBundle(m.bundle); return; }
  if (m.event === 'glossary') { thinkGlossary(m); return; }
  const p = pending.get(m.id);
  if (!p) return;
  pending.delete(m.id);
  m.ok ? p.resolve(m.result) : p.reject(new Error(m.error));
});

const st = {
  cfg: null, data: null, page: 0, view: 'orig', previewUrl: null,
  sel: null, hits: [], hitIdx: -1, busy: false,
  blocksByPage: [], blockById: new Map(),
  asks: new Map(),   // 번들 id → 표기를 골라야 할 용어([용어집 만들기])
};

// 진행 상황·메시지·그 버튼은 창 오른쪽 아래 작은 창(#foot) 하나에 모은다(사용자 지시 2026-12-24). 화면을 덮거나 키 입력을 가로채지 않는다
// setStatus: 오류는 [확인]을 누를 때까지, 진행 중이면 진행 상황의 글, 그 밖은 잠깐 떴다 사라지는 알림(stay면 다음 알림까지 남김)
let noteTimer = null;
function setStatus(t, err, stay) {
  if (err) { popup('알림', t, true); return; }
  if (st.busy && t) { $('status').textContent = t; return; }
  clearTimeout(noteTimer);
  $('note').textContent = t || ''; $('note').classList.toggle('hide', !t);
  if (t && !stay) noteTimer = setTimeout(() => $('note').classList.add('hide'), 4000);
}
// 결과·오류: [확인]이나 Esc로 닫는다. 결과는 10초 뒤 저절로 닫히고(마우스를 올려 둔 동안은 남김), 오류와 stay(꼭 봐야 하는 것)는 남는다.
// 이미 떠 있으면 아래에 이어 적는다
const MSG_WAIT = 10000;
let msgTimer = null, msgStay = false;
function popup(title, text, err, stay) {
  const lines = String(text || '').split(/ · |\n+/).filter((x) => x).map((x) => `<div>${esc(x)}</div>`).join('');
  if (msgOpen()) { if (!$('msgBody').innerHTML.includes(lines)) $('msgBody').innerHTML += lines; if (err) $('msgBody').classList.add('err'); }
  else {
    $('msgTitle').textContent = title; $('msgBody').innerHTML = lines; $('msgBody').classList.toggle('err', !!err);
    setStatus(''); msgStay = false;
    $('msg').classList.remove('hide');
  }
  msgStay = msgStay || !!err || !!stay;
  armMsg();
}
const msgOpen = () => !$('msg').classList.contains('hide');
function armMsg() { clearTimeout(msgTimer); if (msgOpen() && !msgStay) msgTimer = setTimeout(() => { if (!$('msg').matches(':hover')) closeMsg(); else armMsg(); }, MSG_WAIT); }
function closeMsg() { clearTimeout(msgTimer); $('msg').classList.add('hide'); }
// 진행 창: 금방 끝나는 일에는 띄우지 않는다
let workTimer = null;
function showWork(label) {
  $('workTitle').textContent = label; $('status').textContent = '';
  clearTimeout(workTimer); workTimer = setTimeout(() => $('work').classList.remove('hide'), 500);
}
function hideWork() { clearTimeout(workTimer); $('work').classList.add('hide'); }
function log(t) { const l = $('log'); l.textContent += `[${new Date().toLocaleTimeString()}] ${t}\n`; l.scrollTop = l.scrollHeight; }
function esc(s) { return String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c])); }

async function run(label, cmd, args, quiet) {
  // 다른 작업 중이면 오류로 알린다(전에는 빈 값을 돌려줘, 거절된 [넣은 블록 지우기]가 "지웠습니다"라고 알리고
  // 거절된 [넣기]는 상자가 소리 없이 사라졌다. 2026-12-17). 부르는 쪽은 모두 try로 감싼다. quiet: 실패를 부르는 쪽이 알린다.
  if (st.busy) { if (!quiet) popup(label, '다른 작업이 진행 중입니다. 끝나거나 멈춘 뒤 다시 하세요', true); const e = new Error('다른 작업이 진행 중입니다'); e.busy = true; throw e; }
  st.busy = true; setStatus(''); showWork(label); log(label + ' 시작');
  let fail = null;
  try { const r = await call(cmd, args); log(label + ' 끝'); return r; }
  catch (e) { fail = e; log(label + ' 실패: ' + e.message); throw e; }
  finally {
    st.busy = false; hideWork();
    if (fail && fail.message === '멈춤') { fail.stopped = true; setStatus(label + ': 멈췄습니다'); }
    else if (fail && !quiet) popup(label, fail.message, true);
  }
}

// ---------- 준비 ----------
// 화면을 비운다(프로젝트를 바꾸거나 리셋할 때): 고르기 화면을 닫고 준비 화면으로
function clearView() {
  Object.assign(st, { data: null, page: 0, previewUrl: null, sel: null, hits: [], hitIdx: -1, blocksByPage: [], blockById: new Map() });
  $('pick').classList.add('hide'); $('find').classList.add('hide'); $('setup').classList.remove('hide');
  ['nav', 'btnSave', 'btnApply', 'btnExport', 'exportMode'].forEach((id) => $(id).classList.add('hide'));
  st.opened = false; st.keptTold = 0; st.pvErr = null;
  $('pageImg').removeAttribute('src'); $('boxes').innerHTML = ''; $('list').innerHTML = ''; $('pages').innerHTML = '';
}

// 단추 나누기(사용자 지시 2026-12-24): 열린 프로젝트가 없을 때는 [코하루 연결], 편집 중에는 [프로젝트 닫기]와 [코하루에서 읽어오기]
function showProjectBtns(open) {
  $('btnConnect').classList.toggle('hide', open);
  $('btnClose').classList.toggle('hide', !open);
}

// 코하루 연결: Koharu가 꺼져 있으면 켜고, Koharu에 열린 프로젝트를 연다. 전에 하던 작업이 있으면 이어서 연다
async function connect() {
  clearView();
  let r;
  try { r = await run('코하루 연결', 'connect'); } catch { return; }
  if (r.noProject) {
    popup('코하루 연결', (r.started ? '코하루를 켰습니다.' : '코하루에 연결했습니다. 열린 프로젝트가 없습니다.') + '\n코하루에서 프로젝트를 연 뒤 [코하루 연결]을 다시 누르세요.', false, true);
    return;
  }
  await showOpened(r);
}

// 연 프로젝트를 화면에 보인다([코하루 연결], 번들의 [열기])
async function showOpened(r) {
  showProjectBtns(true);
  $('proj').textContent = `${r.bundle ? r.bundle + ' › ' : ''}「${r.name}」 · Koharu ${r.koharu || ''} · ${r.pages}쪽 · 블록 ${r.blocks}개 · 번역됨 ${r.translated}`;
  $('proj').title = r.file || '';
  $('setupInfo').textContent = r.stage === 'translated'
    ? `이 프로젝트는 이미 번역 후보가 있습니다(${r.models.join(', ')}). 이어서 고르거나 다시 준비할 수 있습니다.`
    : r.sessionBlocks > 0 ? '원문을 읽어 둔 상태입니다. [일괄 번역]을 누르세요.'
    : r.blocks === 0 ? '아직 글자 찾기·OCR 전인 프로젝트입니다. [일괄 번역]을 누르면 OCR부터 합니다.'
    : '[일괄 번역]을 누르면 원문을 읽고 번역합니다.';
  $('btnTranslate').disabled = false;
  $('btnRefresh').classList.toggle('hide', !(r.sessionBlocks > 0));
  $('btnToPick').classList.toggle('hide', r.stage !== 'translated');
  $('btnWork').classList.remove('hide');
  $('btnReset').classList.toggle('hide', !r.stage);
  if (r.stage === 'translated') await openPick();
}

// 일괄 번역: OCR이 안 됐으면 OCR, 원문을 안 읽었으면 읽기, 그다음 번역이 없는 블록을 번역하고 고르기 화면을 연다
async function translateAll() {
  let all = false;
  try {
    const p = await call('pending');
    if (p.translated && (p.full || p.need === 0)) {
      const why = p.full ? '번역 모델 구성이 바뀌어 모든 블록을 다시 번역합니다.' : '모든 블록이 이미 번역돼 있습니다. 모든 블록을 다시 번역합니다.';
      if (!confirm(why + (p.choices ? `\n\n고른 것·직접 고친 글 ${p.choices}개가 지워집니다.` : '') + '\n\n진행할까요?')) return;
      all = true;
    }
  } catch (e) { setStatus(e.message, true); return; }
  let r;
  try { r = await run('일괄 번역', 'startAll', { all }); } catch { return; }
  $('btnRefresh').classList.remove('hide'); $('btnReset').classList.remove('hide');
  await openPick();
  if (r && r.warning) popup('일괄 번역', r.warning, true);
}

// 파일 하나만 번역(사용자 지시 2026-12-24): 코하루에 프로젝트를 만들고 번역한 뒤 고르기 화면을 연다. 반영은 고른 뒤 사용자가 한다
// 칸을 누르면 파일 고르기 창, 떨구면 그 파일이 칸에 뜬다. 여러 개를 떨구면 하나만(사용자 지시)
function setOne(f) {
  st.one = f;
  $('oneName').textContent = f ? f.name : ''; $('oneDrop').title = f ? f.path : '';
  $('oneDrop').classList.toggle('has', !!f); $('btnOne').disabled = !f;
}
async function pickOne() { try { const f = await call('pickOne'); if (f) setOne(f); } catch (e) { setStatus(e.message, true); } }
async function dropOne(files) { try { setOne(await call('dropOne', {}, files)); } catch (e) { popup('파일 하나 번역', e.message, true); } }
// 파일을 떨굴 수 있는 곳은 두 군데: 첫 화면의 [파일 하나 번역] 칸, 열려 있는 번들 창 전체(사용자 지시 2026-12-25)
function initDrop() {
  const box = $('oneDrop');
  // 지금 마우스가 있는 곳이 받는 칸(강조할 칸). 받지 않는 곳이면 null
  const spot = (e) => ![...e.dataTransfer.types].includes('Files') ? null
    : modalOpen() ? (bundleOpen() && !st.busy && $('dlg').contains(e.target) ? $('gItems') : null) : box.contains(e.target) ? box : null;
  const mark = (to) => { for (const x of [box, $('gItems')]) if (x) x.classList.toggle('over', x === to); };
  box.onclick = pickOne;
  box.onkeydown = (e) => { if (e.code === 'Enter' || e.code === 'Space') { e.preventDefault(); e.stopPropagation(); pickOne(); } };
  // 다른 곳에 떨군 파일은 받지 않는다(막지 않으면 화면이 그 파일로 바뀌거나 내려받기가 된다)
  window.addEventListener('dragover', (e) => { e.preventDefault(); const to = spot(e); e.dataTransfer.dropEffect = to ? 'copy' : 'none'; mark(to); });
  window.addEventListener('dragleave', (e) => { if (!e.relatedTarget) mark(null); });
  window.addEventListener('drop', (e) => {
    e.preventDefault(); mark(null);
    const to = spot(e), files = [...e.dataTransfer.files];
    if (to && files.length) to === box ? dropOne(files) : addToBundle('bundleAddDropped', files);
  });
}
async function translateOne() {
  if (st.busy) { popup('파일 하나 번역', '다른 작업이 진행 중입니다. 끝나거나 멈춘 뒤 다시 하세요', true); return; }
  const f = st.one;
  if (!f) return;
  let on;
  try { on = await call('koharuOn'); } catch (e) { setStatus(e.message, true); return; }
  if (on && !confirm('코하루를 껐다 켜서 이 파일의 프로젝트를 새로 만듭니다.\n\n진행할까요?')) return;
  showClosed();
  let r;
  try { r = await run('파일 하나 번역', 'oneRun', { path: f.path }); } catch { return; }   // 실패하면 파일을 남겨 다시 할 수 있게
  setOne(null);
  await showOpened(r);
  if (r.existed) popup('파일 하나 번역', `코하루에 같은 이름의 프로젝트 「${r.name}」이 이미 있어, 새로 만들지 않고 그 프로젝트를 열었습니다.`, false, true);
  else if (r.warning) popup('파일 하나 번역', r.warning, true);
}

// 프로젝트 닫기: 작업을 저장하고 처음 화면으로 돌아간다. Koharu는 건드리지 않는다
async function closeProject() {
  if (st.busy) { popup('프로젝트 닫기', '다른 작업이 진행 중입니다. 끝나거나 멈춘 뒤 닫으세요', true); return; }
  if (modalOpen()) return;
  let name;
  try {
    await flushTyping();
    if (st.data) await call('save', { page: st.page });
    name = await call('closeProject');
  } catch (e) { popup('프로젝트 닫기', e.message, true); return; }
  showClosed();
  setStatus(`「${name}」 작업을 저장하고 닫았습니다`);
}
function showClosed() {
  clearTimeout(pageSaveTimer); clearTimeout(st.trTimer); st.trTimer = null; st.trWant = false;
  clearView(); showProjectBtns(false);
  $('proj').textContent = ''; $('proj').title = ''; $('setupInfo').textContent = ''; $('btnTranslate').disabled = true;
  for (const id of ['btnRefresh', 'btnToPick', 'btnWork', 'btnReset']) $(id).classList.add('hide');
  loadBundles();
}

// ---------- 번들: 여러 파일을 묶어 차례로 번역하고 메모·용어집을 함께 쓴다(사용자 지시 2026-12-24) ----------
async function loadBundles() {
  let list;
  try { list = await call('bundles'); } catch (e) { setStatus(e.message, true); return; }
  $('bundles').innerHTML = list.length ? '' : '<div class="muted">아직 번들이 없습니다.</div>';
  for (const g of list) {
    const el = document.createElement('div'); el.className = 'brow'; el.dataset.id = g.id;
    el.innerHTML = `<b>${esc(g.name)}</b><span class="muted">${g.total ? `파일 ${g.total}개 중 ${g.done}개 끝남` : '파일 없음'}</span><span class="grow"></span><button class="open">열기</button><button class="drop">삭제</button>`;
    el.querySelector('.open').onclick = () => openBundle(g.id);
    el.querySelector('.drop').onclick = () => dropBundle(g);
    $('bundles').append(el);
  }
}
// 새 번들: 창만 연다. 첫 파일을 넣을 때 만들어지고, 그냥 닫으면 아무것도 남지 않는다(사용자 지시 2026-12-24)
function newBundle() { showBundle({ name: '새 번들', glossary: '', memo: '', names: '', collect: true, items: [] }); $('gName').select(); }
// 번들 삭제(첫 화면 목록, 번들 창, 마지막 파일을 뺄 때). 지웠으면 true
async function dropBundle(g, why = '') {
  if (!confirm(`${why}번들 「${g.name}」을 지웁니다.\n\n지워지는 것: 파일 목록, 메모, 용어집, 모은 이름\n남는 것: 원본 파일, 코하루에 만든 프로젝트와 그 번역\n\n진행할까요?`)) return false;
  try { await call('bundleDrop', { id: g.id }); } catch (e) { popup('번들 삭제', e.message, true); return false; }
  if (st.bundle && st.bundle.id === g.id) { st.bundle = null; closeModal(); }
  await loadBundles(); return true;
}
async function openBundle(id) { try { showBundle(await call('bundle', { id })); } catch (e) { setStatus(e.message, true); loadBundles(); } }

const KIND = { folder: '폴더', archive: '압축', pdf: 'PDF', image: '그림' };
const bundleOpen = (id) => st.bundle && modalOpen() && $('gItems') && (!id || st.bundle.id === id);
function showBundle(g) {
  openModal(`<div class="bundle fit">
    <div class="row"><input id="gName" maxlength="120" title="번들 이름"><span id="gCount" class="muted"></span></div>
    <div class="row"><button id="gFolder" title="그림이 든 폴더는 프로젝트 하나가 됩니다. 폴더 안의 압축 파일·PDF와 아래 폴더는 하나씩 따로 프로젝트가 됩니다">폴더 추가</button>
      <button id="gFiles" title="zip·cbz·rar·cbr·pdf·그림. 고른 파일마다 프로젝트 하나가 됩니다">파일 추가</button></div>
    <div id="gItems" class="flex"></div>
    <div class="row lg"><button id="gMake" class="primary" title="모든 파일의 원문에서 이름·땅·기술 같은 고유명사를 뽑아 번역어를 정하고, 검수해서 아래 용어집에 더합니다. 적어 둔 용어는 바꾸지 않습니다. 설정에서 고른 첫 번째 번역 모델을 씁니다">용어집 만들기</button>
      <span class="muted">원문을 읽고 용어집을 채우는 데까지 한 번에 합니다</span></div>
    <div class="row lg"><span class="muted">LinguaGacha로 만들 때:</span><button id="gSource" title="번들에 든 모든 파일의 원문을 텍스트 파일 하나로 저장합니다. 글자를 아직 읽지 않은 파일은 코하루로 글자 찾기·OCR부터 합니다">원문 내보내기</button>
      <button id="gImport" title="LinguaGacha에서 만들어 내보낸 용어집(.json)을 아래 용어집에 더합니다">용어집 불러오기</button></div>
    <div id="gAsk" class="hide"></div>
    <div class="gcols flex">
      <label class="fld"><span><b>용어집</b> <span class="muted">모든 파일에 씁니다. 한 줄에 하나: 원문 → 번역어 (설명)</span> <span id="gGlossN" class="muted"></span></span><textarea id="gGloss" rows="7" spellcheck="false"></textarea></label>
      <label class="fld"><span><b>메모</b> <span class="muted">모든 파일에 쓰는 화자·관계·말투</span></span><textarea id="gMemo" rows="7" spellcheck="false"></textarea></label>
    </div>
    <label class="chk" title="파일 하나를 번역하며 정한 이름 표기를 모아, 다음 파일에도 같은 표기를 쓰게 합니다. 용어집에 있는 말은 용어집을 따릅니다"><input id="gCollect" type="checkbox"> 번역하며 정한 이름을 모아 다음 파일에도 쓰기</label>
    <textarea id="gNames" class="flex" rows="3" spellcheck="false" placeholder="아직 모은 이름이 없습니다. 잘못된 표기는 여기서 고치거나 지우세요"></textarea>
    <div class="row"><button id="gDrop">번들 삭제</button><span class="grow"></span>
      <label class="chk" title="용어집을 바꾼 뒤 끝난 파일에도 넣을 때 켭니다. 그 파일에서 고른 것·직접 고친 글은 지워집니다"><input id="gRedo" type="checkbox"> 끝난 파일도 다시 번역</label>
      <button id="gRun" class="primary">배치 실행</button><button id="gClose">닫기</button></div></div>`);
  st.bundle = g;
  $('gName').value = g.name; $('gGloss').value = g.glossary; $('gMemo').value = g.memo; $('gNames').value = g.names; $('gCollect').checked = g.collect;
  for (const id of ['gName', 'gGloss', 'gMemo', 'gNames', 'gCollect']) $(id).onchange = saveBundle;   // 고치면 바로 저장
  $('gRedo').onchange = renderBundle;
  $('gFolder').onclick = () => addToBundle('bundleAddFolder');
  $('gFiles').onclick = () => addToBundle('bundleAddFiles');
  $('gRun').onclick = runBundle;
  $('gMake').onclick = makeBundleGlossary;
  $('gSource').onclick = exportSource;
  $('gImport').onclick = importGlossary;
  $('gClose').onclick = closeModal;
  $('gDrop').onclick = () => dropBundle(st.bundle);
  renderBundle();
}
// 파일 목록·버튼만 다시 그린다(치던 글은 건드리지 않음)
function renderBundle() {
  const g = st.bundle, busy = st.busy, redo = $('gRedo').checked;
  const state = (i) => ({ done: i.stale ? '끝남 · 용어집 바뀜' : '끝남', running: '번역 중', reading: '글자 읽는 중', read: '원문 읽음', failed: '실패', stopped: '멈춤' }[i.state] || '대기');
  $('gItems').innerHTML = g.items.length ? g.items.map((i) => `<div class="gitem ${i.state}" data-id="${esc(i.id)}">
      <span class="muted kind">${KIND[i.kind] || ''}</span><span class="name" title="${esc(i.source)}">${esc(i.name)}</span>
      <span class="state" title="${esc(i.error)}">${state(i)}${i.pages ? ` · ${i.pages}쪽` : ''}</span>
      ${i.made ? '<button class="open" title="코하루에서 이 프로젝트를 열고 번역을 고릅니다">열기</button>' : ''}<button class="del" title="목록에서만 뺍니다. 원본 파일과 만든 프로젝트는 그대로 둡니다">빼기</button>
      ${i.error ? `<div class="err">${esc(i.error)}</div>` : ''}</div>`).join('') : '<div class="muted pad">번역할 만화(폴더·압축 파일·PDF·그림)를 끌어다 놓거나 [폴더 추가]·[파일 추가]로 넣으세요.' + (g.id ? '' : ' 파일을 넣으면 번들이 만들어집니다.') + '</div>';
  $('gItems').querySelectorAll('.gitem').forEach((el) => {
    const id = el.dataset.id, open = el.querySelector('.open');
    if (open) { open.disabled = busy; open.onclick = () => openBundleItem(id); }
    el.querySelector('.del').disabled = busy;
    el.querySelector('.del').onclick = async () => {
      if (g.items.length === 1) { await dropBundle(g, '남은 파일이 이것뿐이라, 빼면 번들도 지워집니다.\n\n'); return; }
      try { st.bundle = await call('bundleRemove', { id: g.id, item: id }); renderBundle(); loadBundles(); } catch (e) { setStatus(e.message, true); }
    };
  });
  const done = g.items.filter((i) => i.state === 'done').length, todo = redo ? g.items.length : g.items.length - done;
  $('gCount').textContent = g.items.length ? `파일 ${g.items.length}개 중 ${done}개 끝남` : '';
  for (const id of ['gName', 'gGloss', 'gMemo', 'gNames', 'gCollect', 'gRedo', 'gFolder', 'gFiles', 'gDrop']) $(id).disabled = busy;
  $('gRun').disabled = busy || !todo;
  $('gMake').disabled = $('gSource').disabled = $('gImport').disabled = busy || !g.items.length;
  renderAsks();
  $('gDrop').classList.toggle('hide', !g.id);
  const lines = $('gGloss').value.split('\n').filter((x) => x.trim() && !x.trim().startsWith('#')).length, n = g.glossary ? g.glossary.split('\n').length : 0;
  $('gGlossN').textContent = lines > n ? `읽지 못한 줄 ${lines - n}개` : ''; $('gGlossN').classList.toggle('err', lines > n);
}
// 배치 실행 중 파일 상태가 바뀔 때
function onBundle(g) {
  if (!bundleOpen(g.id)) return;
  st.bundle = g; $('gNames').value = g.names; renderBundle();
}
const bundleFields = () => ({ name: $('gName').value, glossary: $('gGloss').value, memo: $('gMemo').value, names: $('gNames').value, collect: $('gCollect').checked });
async function saveBundle() {
  const id = st.bundle.id;
  if (!id) return true;   // 아직 파일이 없는 새 번들: 저장하지 않는다
  try {
    const g = await call('bundleSave', { id, ...bundleFields() });
    // 같은 이름의 번들이 있으면 번호가 붙어 온다
    if (bundleOpen(id)) { st.bundle = g; if (document.activeElement !== $('gName')) $('gName').value = g.name; renderBundle(); }
    loadBundles(); return true;
  } catch (e) { setStatus(e.message, true); return false; }
}
async function addToBundle(cmd, files = null) {
  if (st.adding) return;   // 큰 폴더를 훑는 사이 또 누르면 새 번들이 둘 생긴다
  const cur = st.bundle;
  st.adding = true;
  let g;
  try {
    if (!await saveBundle()) return;
    g = await call(cmd, cur.id ? { id: cur.id } : bundleFields(), files);
  } catch (e) { popup('번들', e.message, true); return; } finally { st.adding = false; }
  if (!g) return;   // 고르기를 취소함
  if (!g.found) { popup('번들', '번역할 그림·압축 파일·PDF를 찾지 못했습니다', true); return; }
  if (cur.id ? bundleOpen(cur.id) : bundleOpen() && st.bundle === cur) { st.bundle = g; $('gName').value = g.name; renderBundle(); }
  loadBundles();
  if (g.added < g.found) setStatus(`이미 있는 파일 ${g.found - g.added}개는 넣지 않았습니다`);
}
async function runBundle() {
  if (st.busy) { popup('배치 실행', '다른 작업이 진행 중입니다. 끝나거나 멈춘 뒤 다시 하세요', true); return; }
  const redo = $('gRedo').checked, id = st.bundle.id;
  if (!await saveBundle()) return;
  const n = st.bundle.items.filter((i) => redo || i.state !== 'done').length;
  if (!confirm(`파일 ${n}개를 차례로 번역합니다.\n\n`
    + '파일마다 코하루에 프로젝트를 만들고, 글자 찾기·OCR·글자 지우기·번역을 한 뒤 코하루에 반영하고 저장합니다.\n'
    + '그동안 코하루를 껐다 켜며, 다 끝나면 코하루를 끕니다. 진행 중에는 코하루를 만지지 마세요.\n'
    + `\n새 프로젝트를 저장할 곳: ${st.cfg.saveDir ? `${st.cfg.saveDir} 안의 번들 이름 폴더` : '코하루의 projects 폴더'}\n`
    + (redo ? '\n끝난 파일에서 고른 것·직접 고친 글은 지워집니다.\n' : '') + '\n진행할까요?')) return;
  showClosed();
  const job = run('배치 실행', 'bundleRun', { id, redo });
  renderBundle();
  let r = null;
  try { r = await job; } catch {}
  if (bundleOpen(id)) { try { st.bundle = await call('bundle', { id }); $('gNames').value = st.bundle.names; } catch {} renderBundle(); }
  loadBundles();
  if (r) popup('배치 실행', [`파일 ${r.done}개를 번역해 저장했습니다`, ...r.errors, r.warning].filter((x) => x).join('\n'), r.errors.length > 0 || !!r.warning, true);
}
// [용어집 만들기](사용자 결정 2026-12-24): 원문 읽기부터 용어집 채우기까지 한 번에. 프로그램(C#)이 원문을 읽고 서버를 띄운 뒤 glossary 알림으로 원문을 준다
async function thinkGlossary({ lines, have, source, target }) {
  let say = '';
  try {
    const result = await makeGlossary({ lines, have, source, target, say: (t) => { say = t; }, ask: (requests) => call('glossaryAsk', { requests, say }) });
    await call('glossaryDone', { result });
  } catch (e) { call('glossaryDone', { error: e.message }).catch(() => {}); }   // 멈춘 뒤면 프로그램이 이미 끝냈다
}
async function makeBundleGlossary() {
  const label = '용어집 만들기', id = st.bundle.id;
  if (st.busy) { popup(label, '다른 작업이 진행 중입니다. 끝나거나 멈춘 뒤 다시 하세요', true); return; }
  if (!await saveBundle()) return;
  let unread;
  try { unread = await call('bundleUnread', { id }); } catch (e) { popup(label, e.message, true); return; }
  if (unread && !confirm(`파일 ${st.bundle.items.length}개의 원문으로 용어집을 만듭니다.\n\n`
    + `글자를 아직 읽지 않은 ${unread}개는 코하루에 프로젝트를 만들어 글자 찾기·OCR을 합니다(번역은 하지 않음).\n`
    + '그동안 코하루를 껐다 켜며, 다 읽으면 코하루를 끕니다. 진행 중에는 코하루를 만지지 마세요.\n\n진행할까요?')) return;
  showClosed();
  const job = run(label, 'bundleGlossaryMake', { id });
  renderBundle();
  let r = null;
  try { r = await job; } catch {}
  if (r) st.asks.set(id, r.asks);
  if (bundleOpen(id)) { try { st.bundle = await call('bundle', { id }); $('gGloss').value = st.bundle.glossary; } catch {} renderBundle(); }
  loadBundles();
  if (!r) return;
  popup(label, [!r.lines ? '읽은 원문이 없어 용어집을 만들지 못했습니다' : r.added ? `용어 ${r.added}개를 용어집에 더했습니다` : '새로 더할 용어가 없습니다',
    r.asks.length ? `표기가 갈리는 ${r.asks.length}개는 번들 창에서 골라 주세요` : '',
    r.failed ? `원문 ${r.failed}줄은 모델이 답하지 않아 살피지 못했습니다` : '',
    r.skipped ? `한 줄로 적을 수 없는 ${r.skipped}개는 넣지 않았습니다` : '',
    r.errors.length ? '아래 파일은 원문을 읽지 못해 빠졌습니다' : '', ...r.errors, r.warning].filter((x) => x).join('\n'), r.errors.length > 0 || !!r.warning || !r.lines, true);
}
// 표기가 갈려 사용자가 고를 용어. 프로그램을 끄면 사라지고, 용어집에는 지금 번역어가 이미 들어 있다
function renderAsks() {
  const id = st.bundle.id, asks = st.asks.get(id) || [], box = $('gAsk');
  box.classList.toggle('hide', !asks.length);
  if (!asks.length) { box.innerHTML = ''; return; }
  box.innerHTML = `<div><b>표기를 골라 주세요</b> <span class="muted">체크한 것만 새 표기로 바꿉니다</span></div><div class="asks">${asks.map((a, i) => `<label class="chk" title="${esc(a.reason)}">
      <input type="checkbox" data-i="${i}"> ${esc(a.src)}: ${a.before ? esc(a.before) : '<span class="muted">없음</span>'} → <b>${a.after ? esc(a.after) : '지우기'}</b> <span class="muted">${esc(a.reason)}</span></label>`).join('')}</div>
    <div class="row"><button id="gAskOk">체크한 것 바꾸기</button><button id="gAskNo">모두 그대로 두기</button></div>`;
  $('gAskOk').disabled = $('gAskNo').disabled = st.busy;
  $('gAskNo').onclick = () => { st.asks.delete(id); renderAsks(); };
  $('gAskOk').onclick = async () => {
    const fixes = [...box.querySelectorAll('input:checked')].map((x) => asks[x.dataset.i]).map((a) => ({ src: a.src, dst: a.after }));
    if (!fixes.length) { setStatus('바꿀 용어를 체크하세요'); return; }
    if (!await saveBundle()) return;   // 치던 용어집을 먼저 저장해야 그 위에서 바뀐다
    try {
      const g = await call('bundleGlossaryFix', { id, fixes });
      st.asks.delete(id);
      if (bundleOpen(id)) { st.bundle = g; $('gGloss').value = g.glossary; renderBundle(); }
      loadBundles(); setStatus(`용어 ${fixes.length}개를 바꿨습니다`);
    } catch (e) { popup('용어집', e.message, true); }
  };
}
// LinguaGacha에서 만들 때: 모든 파일의 원문을 텍스트 하나로 내보내고, 만든 용어집을 불러온다
async function exportSource() {
  const label = '원문 내보내기', id = st.bundle.id;
  if (st.busy) { popup(label, '다른 작업이 진행 중입니다. 끝나거나 멈춘 뒤 다시 하세요', true); return; }
  if (!await saveBundle()) return;
  if (!confirm(`파일 ${st.bundle.items.length}개의 원문을 텍스트 파일 하나로 저장합니다.\n\n`
    + '글자를 아직 읽지 않은 파일은 코하루에 프로젝트를 만들어 글자 찾기·OCR을 합니다(번역은 하지 않음).\n'
    + '그동안 코하루를 껐다 켜며, 다 끝나면 코하루를 끕니다. 진행 중에는 코하루를 만지지 마세요.\n\n진행할까요?')) return;
  let path;
  try { path = await call('bundleSourcePath', { id }); } catch (e) { popup(label, e.message, true); return; }
  if (!path) return;
  showClosed();
  const job = run(label, 'bundleSource', { id, path });
  renderBundle();
  let r = null;
  try { r = await job; } catch {}
  if (bundleOpen(id)) { try { st.bundle = await call('bundle', { id }); } catch {} renderBundle(); }
  loadBundles();
  if (!r) return;
  const bad = r.errors.length > 0 || !!r.warning || !r.lines;
  popup(label, [r.lines ? `파일 ${r.files}개의 원문 ${r.lines}줄을 저장했습니다` : '내보낼 원문이 없어 파일을 만들지 않았습니다', r.lines ? path : '',
    r.errors.length ? '아래 파일은 원문에 들어가지 않았습니다' : '', ...r.errors, r.warning,
    r.lines ? 'LinguaGacha에서 이 파일로 새 프로젝트를 만들고 "용어집 만들어"를 한 뒤, 용어집을 내보내 [용어집 불러오기]로 가져오세요' : ''].filter((x) => x).join('\n'), bad, true);
}
async function importGlossary() {
  const label = '용어집 불러오기', id = st.bundle.id;
  if (!await saveBundle()) return;   // 치던 용어집을 먼저 저장해야 그 위에 더해진다
  try {
    const f = await call('bundleGlossary', { id });
    if (!f) return;
    let replace = false;
    if (f.differ.length) replace = confirm(`이미 적은 용어 ${f.differ.length}개는 번역어가 다릅니다.\n\n`
      + f.differ.slice(0, 10).map((d) => `${d.src}: ${d.mine} → ${d.dst}`).join('\n') + (f.differ.length > 10 ? `\n… 외 ${f.differ.length - 10}개` : '')
      + '\n\n[확인] 불러온 번역어로 바꿉니다\n[취소] 적어 둔 번역어를 그대로 두고, 없는 용어만 더합니다');
    const g = await call('bundleGlossaryAdd', { id, text: f.text, replace });
    if (bundleOpen(id)) { st.bundle = g; $('gGloss').value = g.glossary; renderBundle(); }
    loadBundles();
    popup(label, [`용어 ${g.added}개를 더했습니다` + (g.changed ? `, ${g.changed}개를 바꿨습니다` : ''),
      f.differ.length && !replace ? `번역어가 다른 ${f.differ.length}개는 적어 둔 것을 그대로 두었습니다` : '',
      f.skipped ? `번역어가 비었거나 한 줄로 적을 수 없는 ${f.skipped}개는 넣지 않았습니다` : ''].filter((x) => x).join('\n'));
  } catch (e) { popup(label, e.message, true); }
}
async function openBundleItem(item) {
  const id = st.bundle.id;
  closeModal(); showClosed();
  let r;
  try { r = await run('프로젝트 열기', 'bundleOpen', { id, item }); } catch { return; }
  await showOpened(r);
}

// 코하루에서 읽어오기: Koharu에서 바뀐 원문·번역문·쓰기 방향·상자·블록을 지금 작업으로 가져오고, 번역이 없는 블록만 번역한다
async function refresh() {
  if (st.data) { await flushTyping(); await call('save', { page: st.page }); }
  let r;
  try { r = await run('코하루에서 읽어오기', 'refreshRead'); } catch { return; }
  let koharu = [];
  if (r.asks.length || r.lost > 0) {
    koharu = await askEdits(r);
    if (!koharu) { await call('refreshDrop'); setStatus('읽어오기를 취소했습니다. 바뀐 것은 없습니다'); return; }
  }
  if (r.any) await call('refreshApply', { koharu }); else await call('refreshDrop');
  const parts = [['원문', r.changed], ['번역문', r.texts + koharu.length], ['쓰기 방향', r.dirs], ['상자', r.boxes], ['새 블록', r.added], ['없어진 블록', r.removed]]
    .filter((x) => x[1] > 0).map((x) => `${x[0]} ${x[1]}`);
  let msg = parts.length ? `Koharu에서 가져왔습니다: ${parts.join(', ')}` : r.any ? '매니저의 번역을 그대로 둡니다' : 'Koharu에서 바뀐 것이 없습니다';
  let p = {}, warn = false;
  try { p = await call('pending'); } catch {}
  if (!p.translated) { if (st.data) await openPick(); popup('코하루에서 읽어오기', msg); return; }   // 아직 번역 전이면 읽기만 한다
  if (p.need > 0 && p.full) { warn = true; msg += ' · 번역 모델 구성이 바뀌어 빈 블록만 번역할 수 없습니다'; }
  else if (p.need > 0) {
    try { await run('번역이 없는 블록 번역', 'startAll', { all: false }, true); msg += ` · 번역한 블록 ${p.need}`; }
    catch (e) { warn = true; msg += ` · 번역하지 못한 블록 ${p.need} (${e.message})`; }
  }
  await openPick();
  await waitIdle();   // 번역본을 보고 있었으면 다시 그리기가 끝난 뒤 알린다
  popup('코하루에서 읽어오기', msg, warn);
}

// 코하루에서 읽어오기에서 묻는 창: 고른 것이 지워지는 블록 수를 알리고, 양쪽 글이 다른 블록마다 어느 쪽을 쓸지 고른다. 취소하면 null
function askEdits(r) {
  const why = { both: '양쪽에서 고침', unknown: '써 넣은 기록 없음', new: 'Koharu의 새 블록' };
  return new Promise((done) => {
    openModal(`<h3>코하루에서 읽어오기</h3>
      ${r.lost > 0 ? `<div class="err">원문이 바뀌거나 없어진 블록에서 고른 것·직접 고친 글 ${r.lost}개가 지워집니다.</div>` : ''}
      ${r.asks.length ? `<div>Koharu와 매니저의 번역문이 다른 블록 <b>${r.asks.length}</b>개입니다. 블록마다 쓸 글을 고르세요.</div>
      <div class="row"><button id="askK">모두 Koharu 글로</button><button id="askM">모두 매니저 글로</button><span id="askN" class="muted"></span></div>
      <div class="asks">${r.asks.map((a, i) => `<div class="ask" data-id="${esc(a.id)}">
        <div class="muted">${a.page + 1}쪽 #${a.no} · ${why[a.kind] || ''} · ${esc(a.source)}</div>
        <label><input type="radio" name="ask${i}" value="k" ${a.preferKoharu ? 'checked' : ''}> <b>Koharu</b> <span>${esc(a.koharu)}</span></label>
        <label><input type="radio" name="ask${i}" value="m" ${a.preferKoharu ? '' : 'checked'}> <b>매니저</b> <span>${esc(a.mine) || `<i class="muted">${a.kind === 'new' ? '(새로 번역)' : '(빈 글)'}</i>`}</span></label></div>`).join('')}</div>` : ''}
      <div class="row"><span class="grow"></span><button id="askOk" class="primary">가져오기</button><button id="askNo">취소</button></div>`);
    const dlg = $('dlg');
    const picked = () => [...dlg.querySelectorAll('.ask')].filter((el) => el.querySelector('input[value=k]').checked).map((el) => el.dataset.id);
    const count = () => { const n = $('askN'); if (n) n.textContent = `Koharu ${picked().length} · 매니저 ${r.asks.length - picked().length}`; };
    const all = (v) => { dlg.querySelectorAll(`.ask input[value=${v}]`).forEach((x) => { x.checked = true; }); count(); };
    if ($('askK')) { $('askK').onclick = () => all('k'); $('askM').onclick = () => all('m'); }
    dlg.querySelectorAll('.ask input').forEach((x) => (x.onchange = count));
    count();
    let over = false;
    const end = (v) => { if (over) return; over = true; watch.disconnect(); if (modalOpen()) closeModal(); done(v); };
    // Esc 같은 다른 길로 창이 닫혀도 취소로 본다
    const watch = new MutationObserver(() => { if (!modalOpen()) end(null); });
    watch.observe($('modal'), { attributes: true, attributeFilter: ['class'] });
    $('askOk').onclick = () => end(picked());
    $('askNo').onclick = () => end(null);
  });
}

// 리셋: 이 프로젝트의 읽기·번역·고르기를 비우고 준비 화면으로 돌아간다
async function reset() {
  if (!confirm('이 프로젝트를 처음부터 다시 합니다.\n\n'
    + '지워지는 것: 읽은 쪽·원문, 번역 후보, 고른 것·직접 고친 글, 되돌리기 기록\n'
    + '남는 것: 작품 메모·용어집, 효과음 빼기 설정, 번역 안 하는 쪽\n'
    + '코하루에 이미 반영한 번역은 그대로입니다.\n\n진행할까요?')) return;
  try { await run('리셋', 'reset'); } catch { return; }
  clearView(); $('log').textContent = '';
  await connect();
  $('setupInfo').textContent = '리셋했습니다. [일괄 번역]으로 다시 시작하세요.';
  setStatus('리셋 끝');
}

// ---------- 고르기 ----------
async function loadData() {
  st.data = await call('data');
  st.blocksByPage = st.data.pages.map(() => []);
  st.blockById = new Map();
  for (const b of st.data.blocks) { st.blocksByPage[b.page].push(b); st.blockById.set(b.id, b); }
  $('btnUndo').disabled = !st.data.undo;
  showMarks();
}

async function openPick() {
  await loadData();
  $('setup').classList.add('hide'); $('pick').classList.remove('hide');
  ['nav', 'btnSave', 'btnApply', 'btnExport', 'exportMode'].forEach((id) => $(id).classList.remove('hide'));
  if (!st.opened) { st.opened = true; st.page = Math.min(Math.max(0, st.data.lastPage || 0), st.data.pages.length - 1); }
  $('typeset').value = st.data.typeset || 'uniformfill';
  $('typesetFont').replaceChildren(...(st.data.typesetFonts || []).map((f) => {
    const o = document.createElement('option'); o.value = f.id; o.textContent = f.label; return o;
  }));
  $('typesetFont').value = st.data.typesetFont || 'crema';
  $('pageCount').textContent = '/ ' + st.data.pages.length;
  $('pageNo').max = st.data.pages.length;
  setPagesOpen(localStorage.getItem('pagesOpen') === '1');
  goPage(st.page);
}

function choiceOf(id) { return st.data.choices[id] || { pick: 0, custom: null }; }
function allSame(b) {
  const c = st.data.candidates[b.id] || [];
  return c.length > 0 && c.every((x) => x === c[0]) && !choiceOf(b.id).custom;   // 아직 번역이 없는 블록은 줄이지 않는다
}
// 빠진 블록: 번역하지 않고 Koharu에서 숨겨 원래 그림을 남긴다(직접 고친 글이 있으면 그 글을 넣는다)
function isSkipped(b) { return b.skipped; }
// [문장기호 번역]: 글자 없이 문장 기호만 있는 블록은 기본으로 빼고, 누른 동안만 번역에 넣는다(사용자 지시 2026-12-25)
function showMarks() {
  const b = $('btnMarks'), on = !!st.data.translateMarks, n = st.data.blocks.filter((x) => x.isMarks).length;
  b.classList.toggle('pressed', on); b.setAttribute('aria-pressed', on ? 'true' : 'false');
  b.disabled = !n && !on;
  b.title = !n ? '이 프로젝트에는 문장 기호만 있는 블록이 없습니다'
    : on ? `문장 기호만 있는 블록 ${n}개를 번역에 넣은 상태입니다. 다시 누르면 빼고 원래 그림을 남깁니다`
    : `문장 기호만 있는 블록 ${n}개는 번역하지 않고 원래 그림을 남깁니다. 누르면 번역에 넣고, 한국에서 쓰지 않는 기호를 한국에서 쓰는 기호로 바꿉니다`;
}
async function toggleMarks() {
  if (st.busy) { popup('문장기호 번역', '다른 작업이 진행 중입니다. 끝나거나 멈춘 뒤 다시 하세요', true); return; }
  const on = !st.data.translateMarks;
  try { await flushTyping(); await call('marks', { on }); } catch (e) { setStatus(e.message, true); return; }
  await openPick();
}
async function setSkip(id, skip) {
  await call('skip', { block: id, skip });
  await loadData(); renderList(); select(id, false);
}

// 번역 쓰기 방향: 손으로 정한 것이 있으면 그것, 없으면 마지막 식자 계산이 정한 것(아직 계산 전이면 가로)
function autoDir(id) { return (st.data.typesetVertical || []).includes(id) ? 'vertical' : 'horizontal'; }
function dirOf(id) { return (st.data.directions || {})[id] || autoDir(id); }
// 단추 글은 누르면 바뀔 방향. 손으로 정한 블록은 눌린 모양으로 보인다
function showDirBtn(btn, id) {
  const v = dirOf(id) === 'vertical', hand = !!(st.data.directions || {})[id];
  btn.textContent = v ? '가로로' : '세로로';
  btn.classList.toggle('pressed', hand);
  btn.title = `지금 번역은 ${v ? '세로' : '가로'}쓰기(${hand ? '직접 정함' : '자동'}). 누르면 ${v ? '가로' : '세로'}쓰기로 바꿉니다`;
}
function showDirBtns() { document.querySelectorAll('.blk .dirBtn').forEach((b) => showDirBtn(b, b.closest('.blk').dataset.id)); showAllDir(); }
// [모두 세로로]·[모두 가로로]: 이 쪽에서 번역하는 블록 전부. 모두 그 방향으로 직접 정한 상태면 눌린 모양이고, 다시 누르면 자동으로 돌아간다
function dirTargets() { return pageSkipped(st.page) ? [] : st.blocksByPage[st.page].filter((b) => !isSkipped(b) || choiceOf(b.id).custom != null).map((b) => b.id); }
function allDir(dir) { const t = dirTargets(); return t.length > 0 && t.every((id) => (st.data.directions || {})[id] === dir); }
function showAllDir() {
  for (const [id, dir] of [['allVert', 'vertical'], ['allHorz', 'horizontal']]) {
    const b = $(id), on = allDir(dir);
    b.disabled = !dirTargets().length;
    b.classList.toggle('pressed', on); b.setAttribute('aria-pressed', on ? 'true' : 'false');
  }
}
async function setAllDir(to) {
  const blocks = dirTargets(), dir = allDir(to) ? null : to;
  try { await call('directions', { blocks, dir }); } catch (e) { setStatus(e.message, true); return; }
  st.data.directions = st.data.directions || {};
  for (const id of blocks) if (dir) st.data.directions[id] = dir; else delete st.data.directions[id];
  showDirBtns();
  if (st.view === 'trans' && !st.busy) { await flushTyping(); await loadPreview(); }
}
async function flipDir(id) {
  const to = dirOf(id) === 'vertical' ? 'horizontal' : 'vertical';
  const dir = to === autoDir(id) ? null : to;   // 자동과 같은 방향으로 돌아가면 자동으로 둔다
  try { await call('direction', { block: id, dir }); } catch (e) { setStatus(e.message, true); return; }
  st.data.directions = st.data.directions || {};
  if (dir) st.data.directions[id] = dir; else delete st.data.directions[id];
  showDirBtns(); select(id, false);
  const name = to === 'vertical' ? '세로쓰기' : '가로쓰기', no = st.blockById.get(id).no;
  if (st.view === 'trans' && !st.busy) { await flushTyping(); await loadPreview(); }
  else setStatus(`#${no} ${name}로 바꿈 · 번역본 보기와 [코하루에 반영]에 쓰입니다`);
}

// 번역 안 하는 쪽: 번역에 보내지 않고, 반영·미리 보기 때 Koharu의 그 쪽을 건드리지 않는다
function pageSkipped(n) { return st.data.skipPages.includes(st.data.pages[n].id); }
// [이 쪽 번역 안 함] 토글 단추: 눌린 상태 = 번역 안 함, 올라온 상태 = 번역함
function showPageSkip(on) {
  const b = $('pageSkip');
  b.classList.toggle('pressed', on);
  b.setAttribute('aria-pressed', on ? 'true' : 'false');
}
async function setPageSkip(skip, page = st.page) {
  try { st.data.skipPages = await call('pageSkip', { page, skip }); }
  catch (e) { setStatus(e.message, true); showPageSkip(pageSkipped(st.page)); renderPages(); return; }
  showPageSkip(pageSkipped(st.page));
  renderPages();
  const noCand = !skip && st.blocksByPage[page].some((b) => !b.skipped && !(st.data.candidates[b.id] || []).some((x) => x));
  setStatus(skip ? `${page + 1}쪽: 번역 안 함` : `${page + 1}쪽: 번역함` + (noCand ? ' · 이 쪽은 번역 후보가 없습니다. 윗줄 [코하루에서 읽어오기]를 누르면 후보가 없는 블록만 번역합니다' : ''));
  renderList(); renderBoxes();
}

// ---------- 작품 메모·용어집 ----------
async function openWork() {
  let w;
  try { w = await call('work'); } catch (e) { setStatus(e.message, true); return; }
  openModal(`<div class="work fit"><h3>작품 메모·용어집</h3>${w.bundle ? `<div class="muted">번들 「${esc(w.bundle)}」의 메모·용어집도 함께 쓰입니다. 같은 원문이 있으면 여기 것이 우선입니다.</div>` : ''}
    <div class="muted">번역할 때 모든 요청에 넣습니다. 바꾼 뒤 새로 번역하는 블록에는 바로 쓰입니다. 이미 번역한 블록까지 다시 하려면 [리셋] 뒤 [일괄 번역]을 누르세요.</div>
    <label class="fld flex"><span><b>작품 메모</b> <span class="muted">화자·관계·말투 등 (예: 화자 ボク는 남자아이다. お兄ちゃん은 사촌 형이다.)</span></span>
    <textarea id="wMemo" rows="5"></textarea></label>
    <label class="fld flex"><span><b>용어집</b> <span class="muted">한 줄에 하나: 원문 → 번역어 (설명). 원문에 그 말이 있는데 번역어가 빠지면 다시 묻습니다.</span></span>
    <textarea id="wGloss" rows="8" placeholder="お兄ちゃん → 형"></textarea></label>
    <label class="chk"><input id="wBalloon" type="checkbox"> 효과음은 번역하지 않음 (말풍선 밖의 짧은 소리말·글자 조각은 원래 그림을 남김. 말풍선 밖이라도 문장은 번역)</label>
    <div class="muted">블록 ${w.blocks}개 가운데 말풍선 밖 ${w.outside}개, 효과음으로 본 것 ${w.sfx}개 · 지금 빠지는 블록 ${w.skipped}개 (블록마다 [넣기]·[빼기]로 바꿀 수 있습니다)</div>
    <div class="row"><span class="grow"></span><button id="wSave" class="primary">저장</button><button onclick="closeModal()">취소</button></div></div>`);
  $('wMemo').value = w.memo; $('wGloss').value = w.glossary; $('wBalloon').checked = w.skipSfx;
  $('wSave').onclick = async () => {
    try {
      const r = await call('saveWork', { memo: $('wMemo').value, glossary: $('wGloss').value, skipSfx: $('wBalloon').checked });
      closeModal(); setStatus(`저장: 용어 ${r.glossary}개, 빠지는 블록 ${r.skipped}개`);
      if (st.data) { await loadData(); renderList(); renderBoxes(); }
    } catch (e) { setStatus(e.message, true); }
  };
}

// 식자 방식: 바꾸면 번역본 보기를 다시 그린다. Koharu 전체에는 [코하루에 반영] 때 들어간다.
async function setTypeset(mode) {
  const old = st.data.typeset || 'uniformfill';
  try { await call('typeset', { mode }); }
  catch (e) { setStatus(e.message, true); $('typeset').value = old; return; }
  st.data.typeset = mode;
  setStatus(`식자: ${$('typeset').selectedOptions[0].textContent} · 번역본 보기와 [코하루에 반영]에 쓰입니다`);
  if (st.view === 'trans') loadPreview();
}

async function setTypesetFont(id) {
  const old = st.data.typesetFont || 'crema';
  try { await call('typesetFont', { id }); }
  catch (e) { setStatus(e.message, true); $('typesetFont').value = old; return; }
  st.data.typesetFont = id;
  setStatus(`식자 글꼴: ${$('typesetFont').selectedOptions[0].textContent} · 번역본 보기와 [코하루에 반영]에 쓰입니다`);
  if (st.view === 'trans') loadPreview();
}

function goPage(n) {
  clearTimeout(pageSaveTimer);
  pageSaveTimer = setTimeout(() => { if (st.data) call('save', { page: st.page }).catch(() => {}); }, 1500);
  if (!st.data) return;
  n = Math.max(0, Math.min(st.data.pages.length - 1, n));
  st.page = n; st.previewUrl = null; st.sel = null;
  $('drawLayer').innerHTML = '';
  $('pageNo').value = n + 1;
  showPageSkip(pageSkipped(n));
  setView(st.view === 'trans' ? 'trans' : 'orig', true);
  renderList();
  renderPages();
}

// ---------- 쪽 목록(사이드바): 번역 안 함 쪽을 체크로 보여 주고 바꾼다 ----------
function renderPages() {
  const el = $('pages');
  if (!st.data || el.classList.contains('hide')) return;
  const off = st.data.pages.filter((_, i) => pageSkipped(i)).length;
  el.innerHTML = `<div class="pgHead" title="번역 안 함으로 둔 쪽 수">번역 안 함 ${off}쪽</div>` + st.data.pages.map((p, i) => {
    const sk = pageSkipped(i), nb = st.blocksByPage[i].length;
    return `<div class="pg${i === st.page ? ' cur' : ''}${sk ? ' skip' : ''}" data-i="${i}" title="${i + 1}쪽 · 블록 ${nb}개${sk ? ' · 번역 안 함' : ''}">`
      + `<input type="checkbox" ${sk ? 'checked' : ''} title="체크하면 이 쪽을 번역하지 않습니다"><b>${i + 1}</b>`
      + (sk ? '<span class="off">안 함</span>' : nb === 0 ? '<span class="zero">블록 0</span>' : '') + '</div>';
  }).join('');
  el.querySelectorAll('.pg').forEach((r) => {
    const i = +r.dataset.i;
    r.onclick = (e) => { if (e.target.tagName !== 'INPUT') goPage(i); };
    r.querySelector('input').onchange = (e) => setPageSkip(e.target.checked, i);
  });
  el.querySelector('.pg.cur')?.scrollIntoView({ block: 'nearest' });
}
function setPagesOpen(on) {
  $('pages').classList.toggle('hide', !on);
  $('pick').classList.toggle('withPages', on);
  const b = $('btnPages'); b.classList.toggle('pressed', on); b.setAttribute('aria-pressed', on ? 'true' : 'false');
  localStorage.setItem('pagesOpen', on ? '1' : '0');
  renderPages();
  requestAnimationFrame(() => st.data && renderBoxes());   // 쪽 그림 폭이 바뀌므로 상자를 다시 놓는다
}

function setView(v, quiet) {
  st.view = v;
  $('viewOrig').classList.toggle('on', v === 'orig');
  $('viewTrans').classList.toggle('on', v === 'trans');
  if (v === 'trans') loadPreview(quiet); else showImage(st.data.pages[st.page].url);
}

async function loadPreview() {
  const page = st.page;
  try {
    const url = await run(`${page + 1}쪽 번역본 그리기`, 'preview', { page }, true);
    st.pvErr = null;
    refreshSmall().then((n) => { if (n && n !== st.keptTold) popup('번역본', keptText(n), false, true); st.keptTold = n; });
    if (url && st.page === page && st.view === 'trans') { st.previewUrl = url; showImage(url); }
  } catch (e) {
    if (!st.data) return;
    if (st.page === page) showImage(st.data.pages[page].url);
    // 쪽을 넘길 때마다 같은 오류 창이 뜨지 않게, 같은 오류는 한 번만 창으로 알린다
    if (e.busy) setStatus('다른 작업 중이라 원본을 보여 줍니다');
    else if (!e.stopped) { if (e.message === st.pvErr) setStatus('번역본을 그리지 못했습니다'); else popup('번역본', e.message, true); st.pvErr = e.message; }
  }
}

function showImage(url) {
  const img = $('pageImg');
  img.onload = renderBoxes;
  img.src = url;
  if (img.complete) renderBoxes();
}

function renderBoxes() {
  const img = $('pageImg'), pg = st.data.pages[st.page], wrap = $('boxes');
  wrap.innerHTML = '';
  if (!pg.width || !img.clientWidth) return;
  const k = img.clientWidth / pg.width;
  const onlyDiff = $('onlyDiff').checked, pskip = pageSkipped(st.page);
  for (const b of st.blocksByPage[st.page]) {
    if (!b.box) continue;
    const d = document.createElement('div');
    d.className = 'box' + (allSame(b) ? ' same' : '') + (pskip || isSkipped(b) ? ' skip' : '') + (isAdded(b.id) ? ' added' : '') + (isSmall(b.id) ? ' small' : '') + (st.sel === b.id ? ' sel' : '');
    if (isSmall(b.id)) d.title = `식자 ${st.data.typesetSmall[b.id]}px: 시작 크기 하한(40) 아래로 줄여 놓음`;
    if (onlyDiff && allSame(b) && !isSkipped(b)) d.style.opacity = '0.7';   // 줄인 번역: 녹색이 회색(뺀 블록)과 헷갈리지 않게 너무 옅게 하지 않는다
    Object.assign(d.style, { left: b.box.x * k + 'px', top: b.box.y * k + 'px', width: b.box.w * k + 'px', height: b.box.h * k + 'px' });
    d.innerHTML = `<span>${b.no}</span>`;
    d.onclick = () => select(b.id, true);
    wrap.appendChild(d);
  }
  // 넣기 줄에 있는(아직 Koharu에 만들지 않은) 상자
  for (const q of st.pendAdds || []) {
    if (q.page !== st.page) continue;
    const d = document.createElement('div');
    d.className = 'box pend'; d.title = '넣는 중';
    Object.assign(d.style, { left: q.box.x * k + 'px', top: q.box.y * k + 'px', width: q.box.w * k + 'px', height: q.box.h * k + 'px' });
    d.innerHTML = '<span>…</span>';
    wrap.appendChild(d);
  }
}

function select(id, scroll) {
  st.sel = id;
  document.querySelectorAll('.blk').forEach((e) => e.classList.toggle('sel', e.dataset.id === id));
  renderBoxes();
  if (scroll) document.querySelector(`.blk[data-id="${id}"]`)?.scrollIntoView({ block: 'center', behavior: 'smooth' });
}

// 동일 번역 축소: 모든 모델의 번역이 같은 블록은 후보와 [직접 고치기] 칸을 접어 한 칸으로 보인다(단추는 그대로)
function isFolded(b) { return $('onlyDiff').checked && allSame(b) && !isSkipped(b); }

function renderList() {
  const list = $('list'), models = st.data.models;
  list.innerHTML = '';
  showAllDir();
  if (pageSkipped(st.page)) {
    list.innerHTML = `<div class="same-note">이 쪽은 번역하지 않습니다. 반영할 때 Koharu의 이 쪽(블록 ${st.blocksByPage[st.page].length}개)은 건드리지 않습니다.<br>위의 [이 쪽 번역 안 함] 단추를 다시 눌러 올리면 다시 고를 수 있습니다.</div>`;
    return;
  }
  for (const b of st.blocksByPage[st.page]) {
    const cands = st.data.candidates[b.id] || [];
    const ch = choiceOf(b.id);
    const skip = isSkipped(b);
    const fold = isFolded(b);
    const el = document.createElement('div');
    el.className = 'blk' + (st.sel === b.id ? ' sel' : '') + (skip ? ' skip' : '') + (fold ? ' fold' : '');
    el.dataset.id = b.id;
    // 같은 번역을 낸 후보는 한 줄로 묶는다
    const groups = [];
    cands.forEach((t, i) => { const g = groups.find((x) => x.text === t); g ? g.idx.push(i) : groups.push({ text: t, idx: [i] }); });
    const added = isAdded(b.id);
    const where = (added ? '<span class="tag added" title="[글자 블록 추가]로 넣은 블록">넣은 블록</span>' : '')
      + (b.isMarks ? '<span class="tag">기호만</span>' : b.isSfx ? '<span class="tag">효과음</span>' : b.inBalloon ? '' : '<span class="tag">말풍선 밖</span>');
    el.innerHTML = `<div class="src"><b>#${b.no}</b><span>${esc(b.source) || '<i class="muted">(원문 없음)</i>'}</span>${fold ? `<span class="same" title="모든 모델의 번역이 같습니다. 직접 고치려면 위의 [동일 번역 축소]를 푸세요">${esc(cands[0]) || '<i class="muted">(빈 번역)</i>'}</span>` : ''}${where}<span class="grow"></span>
      ${added ? '<button class="srcBtn" title="원문을 직접 고칩니다(Koharu 원문도 바뀜)">원문 고치기</button><button class="delBtn" title="넣은 블록을 Koharu와 목록에서 지웁니다">블록 지우기</button>' : ''}
      <button class="skipBtn" title="${skip ? (b.isMarks ? '번역에 넣습니다' : '번역에 넣습니다(윗줄 [코하루에서 읽어오기]를 누르면 후보가 생깁니다)') : '번역에서 빼고 원래 그림을 남깁니다'}">${skip ? '넣기' : '빼기'}</button>
      ${skip && ch.custom == null ? '' : '<button class="dirBtn"></button>'}
      <button class="icon zoom" title="이 부분 크게 보기">🔍</button></div>`;
    el.querySelector('.skipBtn').onclick = (e) => { e.stopPropagation(); setSkip(b.id, !skip); };
    const dirBtn = el.querySelector('.dirBtn');
    if (dirBtn) { showDirBtn(dirBtn, b.id); dirBtn.onclick = (e) => { e.stopPropagation(); flipDir(b.id); }; }
    if (added) {
      el.querySelector('.srcBtn').onclick = (e) => { e.stopPropagation(); editSource(b.id); };
      el.querySelector('.delBtn').onclick = (e) => { e.stopPropagation(); removeAdded(b.id); };
    }
    if (skip) {
      el.insertAdjacentHTML('beforeend', `<div class="muted skipNote">번역 안 함 · Koharu에서 이 블록을 숨겨 원래 그림을 남깁니다${ch.custom != null ? ' (직접 고친 글이 있어 그 글을 넣습니다)' : ''}</div>`);
      const inp = document.createElement('input');
      inp.className = 'custom' + (ch.custom != null ? ' on' : '');
      inp.placeholder = '직접 넣을 글 (비우면 숨김)';
      inp.value = ch.custom ?? '';
      inp.onchange = () => choose(b.id, 0, inp.value);
      inp.oninput = () => typing(b.id, 0, inp.value);
      inp.onfocus = () => select(b.id, false);
      el.appendChild(inp);
      el.querySelector('.zoom').onclick = (e) => { e.stopPropagation(); zoom(b.id); };
      el.addEventListener('mousedown', () => select(b.id, false));
      list.appendChild(el);
      continue;
    }
    if (fold) {
      el.querySelector('.zoom').onclick = (e) => { e.stopPropagation(); zoom(b.id); };
      el.addEventListener('mousedown', () => select(b.id, false));
      list.appendChild(el);
      continue;
    }
    for (const g of groups) {
      const btn = document.createElement('button');
      const on = ch.custom == null && g.idx.includes(ch.pick);
      btn.className = 'cand' + (on ? ' on' : '');
      btn.innerHTML = `<span class="tag" title="${esc(g.idx.map((i) => (i + 1) + ' ' + (models[i] || '')).join('\n'))}">${g.idx.map((i) => i + 1).join('·')}</span>${esc(g.text) || '<i class="muted">(빈 번역)</i>'}`;
      btn.onclick = () => choose(b.id, g.idx[0], null);
      el.appendChild(btn);
    }
    if (!cands.some((t) => t) && ch.custom == null) el.insertAdjacentHTML('beforeend', '<div class="muted skipNote">아직 번역이 없습니다. [코하루에서 읽어오기]를 누르면 번역합니다.</div>');
    const inp = document.createElement('input');
    inp.className = 'custom' + (ch.custom != null ? ' on' : '');
    inp.placeholder = '직접 고치기';
    inp.value = ch.custom ?? '';
    inp.onchange = () => choose(b.id, ch.custom != null || inp.value === '' ? 0 : ch.pick, inp.value);
    inp.oninput = () => typing(b.id, ch.custom != null || inp.value === '' ? 0 : ch.pick, inp.value);
    inp.onfocus = () => select(b.id, false);
    el.appendChild(inp);
    el.querySelector('.zoom').onclick = (e) => { e.stopPropagation(); zoom(b.id); };
    el.addEventListener('mousedown', () => select(b.id, false));
    list.appendChild(el);
  }
  // 후보 칸에는 번호만 쓰므로 번호가 어느 모델인지 목록 맨 위에 한 번 적는다
  if (models.length) list.insertAdjacentHTML('afterbegin', `<div class="legend">${models.map((m, i) => `<span><b>${i + 1}</b> ${esc(m)}</span>`).join('')}</div>`);
  if (!st.blocksByPage[st.page].length) list.innerHTML = '<div class="same-note">이 쪽에는 블록이 없습니다.</div>';
}

// 직접 고치는 글은 치는 동안 0.6초 쉬면 저장한다(창을 그냥 닫아도 남게). 목록은 다시 그리지 않는다.
const pendingType = new Map();
function typing(id, pick, value) {
  clearTimeout(pendingType.get(id)?.t);
  const p = { pick, value };
  p.t = setTimeout(() => { pendingType.delete(id); saveChoice(id, p.pick, p.value); }, 600);
  pendingType.set(id, p);
}
async function saveChoice(id, pick, custom) {
  if (custom === '') custom = null;
  if (custom == null && pick === 0) delete st.data.choices[id]; else st.data.choices[id] = { pick, custom };
  await call('choose', { block: id, pick, custom: custom ?? '' });
}
async function flushTyping() {
  const all = [...pendingType.entries()];
  pendingType.clear();
  for (const [id, p] of all) { clearTimeout(p.t); await saveChoice(id, p.pick, p.value); }
}

// 저장: 치던 글을 마저 저장하고, 보던 쪽을 남긴다. 다음에 [코하루 연결]을 누르면 이 쪽에서 이어서 고른다.
async function save() {
  if (!st.data) return;
  try {
    await flushTyping();
    await call('save', { page: st.page, flush: true });
    setStatus(`데이터 파일에 저장했습니다 (${new Date().toLocaleTimeString()}). 창을 닫아도 됩니다. 다음에 코하루에 이 프로젝트를 열고 [코하루 연결]을 누르면 ${st.page + 1}쪽에서 이어서 고릅니다`);
  } catch (e) { setStatus('저장 실패: ' + e.message, true); }
}
let pageSaveTimer = null;

async function choose(id, pick, custom) {
  if (pendingType.has(id)) { clearTimeout(pendingType.get(id).t); pendingType.delete(id); }
  if (custom === '') custom = null;
  if (custom == null && pick === 0) delete st.data.choices[id]; else st.data.choices[id] = { pick, custom };
  await call('choose', { block: id, pick, custom: custom ?? '' });
  renderList(); select(id, false);
}

async function zoom(id) {
  try {
    const url = await run('크게 보기', 'zoom', { block: id, original: st.view !== 'trans' });
    openModal(`<h3>#${st.blockById.get(id).no} 크게 보기</h3><img src="${url}"><div class="row"><span class="grow"></span><button onclick="closeModal()">닫기</button></div>`);
  } catch {}
}

// ---------- 찾기·바꾸기 ----------
function openFind(replace) {
  $('find').classList.remove('hide');
  (replace ? $('fr') : $('fq')).focus();
}
async function find() {
  const q = $('fq').value;
  if (!q) { setStatus('찾을 말을 넣으세요', true); return; }
  try {
    st.hits = await call('find', { q, field: $('ffield').value, regex: $('fregex').checked });
  } catch (e) { setStatus('찾기: ' + e.message, true); return; }
  st.hitIdx = st.hits.length ? 0 : -1;
  renderHits();
  if (st.hitIdx >= 0) gotoHit(0);
}
function hl(text, q, regex) {
  let re;
  try { re = new RegExp(regex ? q : q.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'), 'g'); } catch { return esc(text); }
  let out = '', last = 0, m;
  while ((m = re.exec(text))) {
    if (m[0] === '') { re.lastIndex++; continue; }
    out += esc(text.slice(last, m.index)) + '<mark>' + esc(m[0]) + '</mark>';
    last = m.index + m[0].length;
  }
  return out + esc(text.slice(last));
}
function whereText(h) {
  return h.where.map((w) => (w === -2 ? '원문' : w === -1 ? '직접 고침' : (w + 1) + ' ' + (st.data.models[w] || ''))).join(', ');
}
function renderHits() {
  const box = $('fList'), q = $('fq').value, rx = $('fregex').checked;
  $('fCount').textContent = st.hits.length ? `${st.hitIdx + 1} / ${st.hits.length}` : '없음';
  box.innerHTML = '';
  st.hits.forEach((h, i) => {
    const d = document.createElement('div');
    d.className = 'hit' + (i === st.hitIdx ? ' cur' : '');
    d.innerHTML = `<span class="where">${h.page + 1}쪽 #${h.no}</span><span class="grow">${hl(h.text, q, rx)}</span><span class="where">${esc(whereText(h))}</span>`;
    d.onclick = () => gotoHit(i);
    box.appendChild(d);
  });
}
function gotoHit(i) {
  if (!st.hits.length) return;
  st.hitIdx = (i + st.hits.length) % st.hits.length;
  const h = st.hits[st.hitIdx];
  if (h.page !== st.page) goPage(h.page);
  select(h.block, true);
  renderHits();
  $('fList').querySelector('.hit.cur')?.scrollIntoView({ block: 'nearest' });
}
async function replaceOne() {
  if ($('ffield').value === 'source') { setStatus('원문은 바꾸지 않습니다', true); return; }
  const h = st.hits[st.hitIdx];
  if (!h) { setStatus('먼저 찾으세요', true); return; }
  const r = await call('replace', { q: $('fq').value, repl: $('fr').value, regex: $('fregex').checked, blocks: [h.block] });
  setStatus(`${r.changed}블록 바꿈`);
  await loadData(); renderList(); await find();
}
async function bulkPreview() {
  if ($('ffield').value === 'source') { setStatus('원문은 바꾸지 않습니다', true); return; }
  const q = $('fq').value;
  if (!q) { setStatus('찾을 말을 넣으세요', true); return; }
  let hits;
  try { hits = await call('find', { q, field: 'translation', regex: $('fregex').checked, repl: $('fr').value }); }
  catch (e) { setStatus(e.message, true); return; }
  const list = $('fBulkList');
  list.innerHTML = '';
  for (const h of hits) {
    const d = document.createElement('label');
    d.className = 'hit';
    d.innerHTML = `<input type="checkbox" checked data-id="${h.block}"><span class="where">${h.page + 1}쪽 #${h.no}</span>
      <span class="grow">${esc(h.text)}<br><span class="after">→ ${esc(h.after)}</span></span><span class="where">${esc(whereText(h))}</span>`;
    list.appendChild(d);
  }
  $('fBulkCount').textContent = `${hits.length}블록 (그 블록의 모든 후보와 직접 고친 글에 적용)`;
  $('fBulk').classList.remove('hide');
}
async function bulkApply() {
  const ids = [...$('fBulkList').querySelectorAll('input:checked')].map((x) => x.dataset.id);
  if (!ids.length) { setStatus('체크한 블록이 없습니다', true); return; }
  const r = await call('replace', { q: $('fq').value, repl: $('fr').value, regex: $('fregex').checked, blocks: ids });
  setStatus(`${r.changed}블록 바꿈 · 되돌리기 가능`);
  $('fBulk').classList.add('hide');
  await loadData(); renderList(); await find();
}
async function undo() {
  const r = await call('undo');
  setStatus(r.label ? `되돌림: ${r.label}` : '되돌릴 것이 없습니다');
  await loadData(); renderList();
}

// ---------- 반영·내보내기 ----------
async function apply() {
  if (!confirm('모든 쪽의 선택을 코하루에 써 넣고, 아직 글자를 지우지 않은 블록은 글자 지우기까지 합니다.\n'
    + 'Koharu의 [실행]은 누르지 마세요. 글자 찾기·OCR부터 다시 해서 블록이 새로 만들어집니다.\n'
    + '덮어쓰기 전 번역은 작업 폴더 backups에 저장됩니다.\n진행할까요?')) return;
  try {
    const r = await run('코하루에 반영', 'apply');
    const kept = await refreshSmall();
    const ns = Object.keys(st.data.typesetSmall || {}).length;
    popup('코하루에 반영', `${r.changed}블록을 바꿨습니다` + (r.cleaned ? `, 글자 지우기 ${r.cleaned}블록` : '') + (ns ? ` · 하한 아래로 줄인 블록 ${ns}개(빨간 상자)` : '') + (kept ? ' · ' + keptText(kept) : ''), false, kept > 0);
  } catch {}
}
// 원본 압축 파일의 하위 폴더 그대로 나눠 내보낸다(사용자 지시 2026-12-26). 원본이 자리에 없거나, 원본을 모르는데 쪽 이름이 겹칠 때만 묻는다
const SOURCE_ASK = {
  missing: '원본 압축 파일이 넣었던 자리에 없어, 하위 폴더가 있었는지 확인할 수 없습니다.',
  unknown: '이름이 같은 쪽이 있습니다. 여러 폴더가 든 압축 파일로 만든 프로젝트로 보입니다.',
};
async function exportJpg() {
  let ask = '', source = null;
  try { ask = await call('exportAsk'); } catch (e) { popup('JPG 내보내기', e.message, true); return; }
  if (ask && confirm(SOURCE_ASK[ask] + '\n원본 압축 파일을 고르면 그 폴더 구조대로 나눠 내보냅니다.\n\n[확인] 원본 고르기   [취소] 나누지 않고 한 폴더에 내보내기')) {
    source = await call('pickSource');
    if (!source) return;
  }
  const dest = await call('pickFolder');
  if (!dest) return;
  const mode = exportMode();
  try {
    const r = await run('코하루에 반영하고 JPG 내보내기', 'export', { dest, mode, quality: 92, source });
    const kept = await refreshSmall();
    popup('JPG 내보내기', `${r.files}개를 내보냈습니다: ${r.path}` + (r.folders ? ` · 원본 압축 파일의 폴더 구조대로 ${r.folders}개 폴더에 나눴습니다` : '') + (r.note ? ` · ${r.note}` : '') + (r.changed ? ` · 코하루에 반영한 블록 ${r.changed}개` : '') + (kept ? ' · ' + keptText(kept) : ''), false, kept > 0 || !!r.note);
  } catch {}
}
// 내보내기 저장 방식(없음·폴더 생성·zip 파일 생성): 고른 것을 기억한다
function exportMode() {
  const el = document.querySelector('input[name="xmode"]:checked');
  return el ? el.value : 'none';
}
function initExportMode() {
  let m = 'none';
  try { m = localStorage.getItem('exportMode') || 'none'; } catch {}
  const el = document.querySelector(`input[name="xmode"][value="${m}"]`) || document.querySelector('input[name="xmode"][value="none"]');
  el.checked = true;
  document.querySelectorAll('input[name="xmode"]').forEach((r) => r.addEventListener('change', () => {
    try { localStorage.setItem('exportMode', exportMode()); } catch {}
  }));
}

// ---------- 설정(번역 모델, 쪽 이동 키) ----------
function keyName(e) {
  const mods = [e.ctrlKey && 'Ctrl', e.altKey && 'Alt', e.shiftKey && 'Shift'].filter(Boolean);
  if (['ControlLeft', 'ControlRight', 'ShiftLeft', 'ShiftRight', 'AltLeft', 'AltRight', 'MetaLeft', 'MetaRight'].includes(e.code)) return null;
  return [...mods, e.code].join('+');
}
// 단축키를 정하는 동작: 설정 이름, 화면 글, 단추(있으면 풍선말에 키를 적는다)
const KEY_ACTIONS = [
  { cfg: 'prevKeys', label: '이전 쪽', btn: 'btnPrev' },
  { cfg: 'nextKeys', label: '다음 쪽', btn: 'btnNext' },
  { cfg: 'pageSkipKeys', label: '이 쪽 번역 안 함', btn: 'pageSkip' },
  { cfg: 'rescanKeys', label: '다시 스캔', btn: 'rescan' },
  { cfg: 'addBlockKeys', label: '글자 블록 추가', btn: 'addBlock' },
];
const FIXED_KEYS = { 'Ctrl+KeyF': '찾기', 'Ctrl+KeyH': '바꾸기', 'Ctrl+KeyS': '저장' };
function showKeyTips() {
  for (const a of KEY_ACTIONS) {
    const b = $(a.btn), keys = st.cfg[a.cfg] || [];
    if (b.dataset.tip == null) b.dataset.tip = b.title;
    b.title = b.dataset.tip + (keys.length ? `${b.dataset.tip ? '\n' : ''}단축키: ${keys.map(showKey).join(', ')}` : '');
  }
}
function showKey(k) { return k.replace('Key', '').replace('Digit', '').replace('Arrow', '').replace('Left', '←').replace('Right', '→').replace('Space', 'Space'); }
function gb(n) { return (n / 1e9).toFixed(1) + ' GB'; }
async function openSettings() {
  const draft = Object.fromEntries(KEY_ACTIONS.map((a) => [a.cfg, [...(st.cfg[a.cfg] || [])]]));
  let saveDir = st.cfg.saveDir || '';   // 새 프로젝트를 둘 폴더(비면 코하루의 projects)
  let carrot = null;   // 당근 글꼴 칸(설치 상태·판단 현황). 다 읽으면 다시 그린다.
  let spc = null;      // 장평·자간 칸(켬·끔, 잰 값).
  let dna = null;      // FontDNA 칸(모델·후보 색인·판단 현황).
  openModal('<h3>설정</h3><div class="muted">PC에서 번역 모델을 찾는 중…</div>');
  let ms;
  try { ms = await call('models'); } catch (e) { openModal(`<h3>설정</h3><div class="err">모델 찾기 실패: ${esc(e.message)}</div><div class="row"><span class="grow"></span><button onclick="closeModal()">닫기</button></div>`); return; }
  // 고른 모델(순서대로, 3개까지): 파일 경로로 잡는다
  const pick = ms.selected.map((m) => ({ file: m.file, name: m.name, missing: m.missing }));
  const byFile = new Map(ms.found.map((m) => [m.file.toLowerCase(), m]));
  for (const p of pick) { const f = byFile.get(p.file.toLowerCase()); if (f) { p.name = f.name; p.missing = false; } }
  // 칸을 다 펴면 창보다 길어져서 하나씩 보인다(사용자 지시 2026-12-25: 스크롤바가 안 생기게)
  const TABS = [['model', '번역 모델'], ['save', '저장 폴더'], ['keys', '단축키'], ['carrot', '당근 글꼴'], ['dna', 'FontDNA·장평'], ['legal', '라이선스']];
  let tab = 'model';
  const render = () => {
    const chosen = new Set(pick.map((p) => p.file.toLowerCase()));
    const full = pick.length >= ms.max;
    let lastProg = '';
    const rows = ms.found.map((m) => {
      const head = m.program !== lastProg ? `<div class="mprog">${esc(m.program)}</div>` : '';
      lastProg = m.program;
      const on = chosen.has(m.file.toLowerCase());
      return head + `<div class="mrow${on ? ' on' : ''}" title="${esc(m.file)}"><span class="grow">${esc(m.name)}</span><span class="muted">${gb(m.size)}</span>
        <button class="mAdd" data-f="${esc(m.file)}" ${on || full ? 'disabled' : ''}>${on ? '고름' : '고르기'}</button></div>`;
    }).join('');
    const notFound = ms.sources.filter((s) => !s.installed).map((s) => s.program);
    const empty = ms.sources.filter((s) => s.installed && !ms.found.some((m) => m.program === s.program)).map((s) => s.program);
    if (empty.length) notFound.push(...empty.map((p) => p + '(설치됨, 모델 없음)'));
    openModal(`<div class="sets fit"><h3>설정</h3>
      <div class="seg stabs">${TABS.map(([k, name]) => `<button data-tab="${k}">${name}</button>`).join('')}</div>
      <div class="spane flex" data-pane="model"><div><b>번역 모델</b> <span class="muted">${ms.max}개까지 고릅니다. 고른 순서대로 번역하고, 후보도 그 순서로 보입니다.</span></div>
      <div class="msel">${pick.length ? pick.map((p, i) => `<div class="mrow on"><b>${i + 1}</b><span class="grow">${esc(p.name)}${p.missing ? ' <span class="err">(파일 없음)</span>' : ''}</span>
        <button class="icon mUp" data-i="${i}" title="앞으로" ${i === 0 ? 'disabled' : ''}>▲</button><button class="icon mDel" data-i="${i}" title="빼기">✕</button></div>`).join('')
        : '<div class="muted">고른 모델이 없습니다. 아래에서 고르세요.</div>'}</div>
      <div class="muted">찾은 모델 ${ms.found.length}개 (Koharu 먼저, 그다음 프로그램 이름 순)${notFound.length ? ` · 목록에 없는 프로그램: ${esc(notFound.map((p) => p.includes('(') ? p : p + '(설치 안 됨)').join(', '))}` : ''}</div>
      <div class="mlist">${rows || '<div class="muted">찾은 모델이 없습니다.</div>'}</div>
      </div><div class="spane" data-pane="save">${saveDirHtml(saveDir)}</div><div class="spane" data-pane="keys"><div><b>단축키</b> <span class="muted">번역 고르기 화면에서 씁니다. 글을 치는 칸에 있을 때는 듣지 않습니다(Esc로 나옴).</span></div>
      ${KEY_ACTIONS.map((a) => a.cfg).map((w) => `<div><b>${KEY_ACTIONS.find((a) => a.cfg === w).label}</b>
        <div class="keys">${draft[w].map((k, i) => `<span class="key">${esc(showKey(k))}<button data-w="${w}" data-i="${i}">✕</button></span>`).join('')}
        <button class="add" data-w="${w}">키 추가</button></div></div>`).join('')}
      </div><div class="spane flex" data-pane="carrot"><div><b>당근 글꼴</b> <span class="muted">식자 글꼴 "당근 판단"이 블록마다 고르는 글꼴입니다. Koharu가 쓰려면 Windows에 설치돼 있어야 합니다.</span></div>
      ${carrotHtml(carrot)}
      </div><div class="spane" data-pane="dna"><div><b>FontDNA 글꼴</b> <span class="muted">식자 글꼴 "FontDNA 판단"이 원문 글자 모양과 닮은 설치 글꼴(한글 있는 것)을 고릅니다. 모양이 비슷한 블록끼리 묶어 묶음마다 한 글꼴로 정합니다.</span></div>
      ${dnaHtml(dna)}
      <div><b>장평·자간</b> <span class="muted">원문에서 글자 폭(장평)과 글자 사이 빈틈(자간)을 재서 번역 글꼴에 맞춥니다. 자간은 벌려도 글자가 작아지지 않는 블록만 벌립니다. 한 줄에 들어가는 글자 수, 글자 크기, 줄 나누기 계산에도 들어갑니다. 세로쓰기로 바뀐 블록과 영문 원문은 글꼴 원래 값을 씁니다.</span></div>
      ${spacingHtml(spc)}
      </div><div class="spane" data-pane="legal">${legalHtml(st.cfg.version)}</div>
      <div id="keyMsg" class="muted"></div>
      <div class="row"><span class="grow"></span><button id="kSave" class="primary">저장</button><button onclick="closeModal()">취소</button></div></div>`);
    const showTab = (t) => { tab = t; $('dlg').querySelectorAll('.stabs button').forEach((b) => b.classList.toggle('on', b.dataset.tab === t)); $('dlg').querySelectorAll('.spane').forEach((p) => p.classList.toggle('hide', p.dataset.pane !== t)); };
    $('dlg').querySelectorAll('.stabs button').forEach((b) => (b.onclick = () => showTab(b.dataset.tab)));
    showTab(tab);
    const keepScroll = (fn) => { const l = $('dlg').querySelector('.mlist'), y = l ? l.scrollTop : 0; fn(); render(); const n = $('dlg').querySelector('.mlist'); if (n) n.scrollTop = y; };
    $('dlg').querySelectorAll('.mAdd').forEach((b) => (b.onclick = () => keepScroll(() => {
      const m = byFile.get(b.dataset.f.toLowerCase());
      if (m && pick.length < ms.max) pick.push({ file: m.file, name: m.name, missing: false });
    })));
    $('dlg').querySelectorAll('.mUp').forEach((b) => (b.onclick = () => keepScroll(() => { const i = +b.dataset.i; [pick[i - 1], pick[i]] = [pick[i], pick[i - 1]]; })));
    $('dlg').querySelectorAll('.mDel').forEach((b) => (b.onclick = () => keepScroll(() => pick.splice(+b.dataset.i, 1))));
    $('dlg').querySelectorAll('.key button').forEach((b) => (b.onclick = () => { draft[b.dataset.w].splice(+b.dataset.i, 1); render(); }));
    $('dlg').querySelectorAll('button.add').forEach((b) => (b.onclick = () => {
      $('keyMsg').textContent = '등록할 키를 누르세요 (Esc: 취소)';
      const h = (e) => {
        e.preventDefault(); e.stopPropagation();
        if (e.code === 'Escape') { window.removeEventListener('keydown', h, true); $('keyMsg').textContent = ''; return; }
        const k = keyName(e);
        if (!k) return;
        window.removeEventListener('keydown', h, true);
        const other = KEY_ACTIONS.find((a) => a.cfg !== b.dataset.w && draft[a.cfg].includes(k));
        const used = other ? other.label : FIXED_KEYS[k];
        if (used) { $('keyMsg').innerHTML = `<span class="err">${esc(showKey(k))} 키는 이미 [${esc(used)}]에 쓰입니다.</span>`; return; }
        if (!draft[b.dataset.w].includes(k)) draft[b.dataset.w].push(k);
        render();
      };
      window.addEventListener('keydown', h, true);
    }));
    $('sdPick').onclick = async () => {
      try { const d = await call('pickSaveDir'); if (d) { saveDir = d; keepScroll(() => {}); } }
      catch (e) { $('keyMsg').innerHTML = `<span class="err">${esc(e.message)}</span>`; }
    };
    $('sdClear').onclick = () => { saveDir = ''; keepScroll(() => {}); };
    const reCarrot = async (args) => {
      try { carrot = await call('carrotFonts', args); } catch (e) { carrot = { error: e.message }; }
      if ($('dlg').querySelector('#carrotBox')) keepScroll(() => {});
    };
    $('dlg').querySelectorAll('#legalBox button').forEach((b) => (b.onclick = async () => {
      const pre = $('legalText');
      if (!pre.classList.contains('hide') && pre.dataset.what === b.dataset.what) { pre.classList.add('hide'); return; }   // 한 번 더 누르면 접는다
      try { pre.textContent = await call('legalText', { what: b.dataset.what }); } catch (e) { pre.textContent = e.message; }
      pre.dataset.what = b.dataset.what; pre.classList.remove('hide'); pre.scrollTop = 0; pre.scrollIntoView({ block: 'nearest' });
    }));
    const cDir = $('cDir'), cInstall = $('cInstall'), cRecheck = $('cRecheck'), cJudge = $('cJudge');
    if (cDir) cDir.onclick = async () => {
      try { if (await call('pickCarrotDir')) await reCarrot(); }
      catch (e) { carrot = { ...carrot, note: e.message }; keepScroll(() => {}); }
    };
    if (cRecheck) cRecheck.onclick = () => { carrot = { ...carrot, note: '다시 검사하는 중…' }; keepScroll(() => {}); reCarrot({ update: true }); };
    if (cInstall) cInstall.onclick = async () => {
      if (!confirm(`당근 글꼴 ${carrot.missing}개를 이 사용자 계정에 설치합니다(관리자 권한 필요 없음).\n`
        + `파일은 ${carrot.fontDir}에 "carrot-"을 붙인 이름으로 둡니다.\n설치한 뒤 Koharu를 껐다 켜야 새 글꼴을 씁니다.`)) return;
      cInstall.disabled = true; cInstall.textContent = '설치하는 중…';
      try {
        const r = await call('installCarrotFonts');
        carrot = { ...r, note: `${r.installed}개 설치했습니다. 켜 둔 Koharu는 껐다 켜야 새 글꼴을 씁니다.`
          + (r.errors.length ? ` 실패 ${r.errors.length}개: ${r.errors.join(' / ')}` : '') };
      } catch (e) { carrot = { ...carrot, note: '설치 실패: ' + e.message }; }
      keepScroll(() => {});
    };
    if (cJudge) cJudge.onclick = async () => {
      if (!confirm('이 프로젝트의 블록 글꼴을 당근 판단기로 모두 다시 고릅니다(쪽 수에 따라 1분 안팎).\n다음 [코하루에 반영]부터 새 판단을 씁니다.')) return;
      closeModal();
      try { const n = await run('글꼴 판단', 'judgeFonts'); if (n !== undefined) popup('글꼴 판단', `${n}블록 · 식자 글꼴이 "당근 판단"이면 다음 [코하루에 반영]부터 씁니다`); } catch { }
    };
    const spOn = $('spOn'), spAgain = $('spAgain');
    const spCall = async (args) => { try { spc = await call('spacing', args); setStatus(`장평·자간 맞추기 ${spc.on ? '켬' : '끔'} · 다음 번역본 보기·[코하루에 반영]부터 씁니다`); } catch (e) { spc = { ...(spc || {}), error: e.message }; } redraw(); };
    if (spOn) spOn.onchange = () => spCall({ on: spOn.checked });
    if (spAgain) spAgain.onclick = () => spCall({ remeasure: true });
    const dIndex = $('dIndex'), dJudge = $('dJudge');
    if (dIndex) dIndex.onclick = async () => {
      closeModal();
      try { const r = await run('FontDNA 후보 색인', 'fontDnaIndex'); if (r) popup('FontDNA 후보 색인', `한글 있는 설치 글꼴 ${r.faces}개 (가나 ${r.kana}, 한자 ${r.han})`); } catch { }
    };
    if (dJudge) dJudge.onclick = async () => {
      if (!confirm('이 프로젝트의 블록 글꼴을 FontDNA로 모두 다시 고릅니다(100쪽에 10초 안팎, 후보 색인이 없으면 먼저 만듭니다).\n다음 [코하루에 반영]부터 새 판단을 씁니다.')) return;
      closeModal();
      try { const n = await run('FontDNA 판단', 'judgeFontDna'); if (n !== undefined) popup('FontDNA 판단', `${n}블록 · 식자 글꼴이 "FontDNA 판단"이면 다음 [코하루에 반영]부터 씁니다`); } catch { }
    };
    $('kSave').onclick = async () => {
      try {
        if (pick.some((p) => p.missing)) { $('keyMsg').innerHTML = '<span class="err">파일이 없는 모델을 빼고 저장하세요.</span>'; return; }
        if (saveDir !== (st.cfg.saveDir || '')) st.cfg.saveDir = await call('saveDir', { dir: saveDir });
        st.cfg.models = await call('saveModels', { files: pick.map((p) => p.file) });
        await call('saveKeys', draft);
        Object.assign(st.cfg, draft); showKeyTips(); closeModal();
        setStatus(`설정 저장 · 번역 모델 ${st.cfg.models.length}개: ${st.cfg.models.join(', ')}`);
      } catch (e) { $('keyMsg').innerHTML = `<span class="err">${esc(e.message)}</span>`; }
    };
  };
  render();
  reCarrotFirst();
  function redraw() {
    const l = $('dlg').querySelector('.mlist'), y = l ? l.scrollTop : 0;
    if ($('dlg').querySelector('#dnaBox')) { render(); const n = $('dlg').querySelector('.mlist'); if (n) n.scrollTop = y; }
  }
  (async () => {
    try { dna = await call('fontDna'); } catch (e) { dna = { error: e.message }; }
    try { spc = await call('spacing'); } catch (e) { spc = { error: e.message }; }
    redraw();
  })();
  async function reCarrotFirst() {
    try { carrot = await call('carrotFonts'); } catch (e) { carrot = { error: e.message }; }
    const l = $('dlg').querySelector('.mlist'), y = l ? l.scrollTop : 0;
    if ($('dlg').querySelector('#carrotBox')) { render(); const n = $('dlg').querySelector('.mlist'); if (n) n.scrollTop = y; }
  }
}

/** 설정 창의 저장 폴더 칸(사용자 지시 2026-12-26). dir: 고른 폴더, 비면 코하루의 projects 폴더. */
function saveDirHtml(dir) {
  return `<div><b>저장 폴더</b> <span class="muted">[배치 실행]과 [파일 하나 번역]으로 새로 만드는 코하루 프로젝트(.khr)를 두는 곳입니다.</span></div>
    <div class="row"><span id="sdPath" class="grow path">${dir ? esc(dir) : `코하루의 projects 폴더 <span class="muted">${esc(st.cfg.projectsDir || '')}</span>`}</span>
      <button id="sdPick">폴더 고르기</button><button id="sdClear" ${dir ? '' : 'disabled'}>기본 폴더로</button></div>
    <div class="muted">폴더를 고르면 번들마다 그 안에 번들 이름으로 폴더를 만들어 저장합니다. 파일 하나만 번역한 것은 고른 폴더에 바로 저장합니다.</div>
    <div class="muted">이미 만든 프로젝트는 옮기지 않습니다. 여기에 저장한 프로젝트는 코하루 첫 화면의 목록에 나오지 않으니, 번들 창의 [열기]를 누르거나 .khr 파일을 두 번 눌러 여세요.</div>
    <div class="muted">옆에 생기는 .khr-wal 파일에도 번역이 들어 있습니다. 옮기거나 복사할 때는 코하루를 끄고 두 파일을 함께 옮기세요. 네트워크 드라이브(NAS)는 쓸 수 없습니다.</div>`;
}

/** 설정 창의 장평·자간 칸. c: spacing 명령의 답(없으면 읽는 중). */
function spacingHtml(c) {
  if (!c) return '<div class="muted">장평·자간 상태를 확인하는 중…</div>';
  const got = !c.open ? '프로젝트를 열면 잰 값이 보입니다.' : c.glyphs == null ? '아직 재지 않았습니다(다음 번역본 보기나 [코하루에 반영] 때 잽니다).'
    : c.glyphs === 0 ? '이 프로젝트는 잴 수 있는 글자가 모자라 글꼴 원래 값을 씁니다.'
    : `원문: 장평 ${Math.round(c.sx * 100)}%, 글자 사이 빈틈 ${Math.round(c.gap * 100)}% (글자 ${c.glyphs}개로 잼)`;
  return `<div id="spBox">${c.error ? `<div class="err">${esc(c.error)}</div>` : ''}
    <div class="row"><label><input type="checkbox" id="spOn" ${c.on ? 'checked' : ''}> 원문에 맞추기</label>${c.glyphs != null ? '<button id="spAgain">다시 재기</button>' : ''}<span class="grow"></span></div>
    <div>${got}</div></div>`;
}

/** 설정 창의 FontDNA 칸. c: fontDna 명령의 답(없으면 읽는 중). */
function dnaHtml(c) {
  if (!c) return '<div id="dnaBox" class="muted">FontDNA 상태를 확인하는 중…</div>';
  if (c.error) return `<div id="dnaBox" class="err">${esc(c.error)}</div>`;
  const model = c.model ? `모델: ${esc(c.modelPath)}` : `<span class="err">모델이 없습니다: ${esc(c.modelPath)}</span>`;
  const index = c.built ? `후보 색인: 한글 있는 설치 글꼴 ${c.faces}개 (가나 비교 ${c.kana}, 한자 비교 ${c.han}) · ${esc(c.built)} · ${esc(c.indexPath)}`
    : '후보 색인이 아직 없습니다(처음 판단할 때 만듭니다, 10초 안팎).';
  const judged = c.wanted == null ? '<div class="muted">프로젝트를 열면 판단 현황이 보입니다.</div>'
    : `<div>이 프로젝트: 판단할 블록 ${c.wanted}개 중 ${c.judged}개 판단됨${c.byFont.length ? ' · ' + c.byFont.slice(0, 6).map((x) => `${esc(x.label)} ${x.weight}: ${x.count}`).join(', ') : ''}</div>`;
  return `<div id="dnaBox">
    <div class="muted">${model}</div>
    <div class="muted">${index}</div>
    <div class="row"><button id="dIndex" ${c.model ? '' : 'disabled'}>후보 색인 다시 만들기</button>${c.wanted != null ? `<button id="dJudge" ${c.model ? '' : 'disabled'}>글꼴 다시 판단</button>` : ''}<span class="grow"></span></div>
    ${judged}
  </div>`;
}

/** 설정 창의 라이선스 고지(GPL 버전 3의 5조 d항: 저작권, 보증 없음, 재배포 허용, 라이선스 보는 방법). */
function legalHtml(version) {
  return `<b>라이선스</b>
  <div id="legalBox">
    <div>Koharu Manager ${esc(version || '')} · Copyright (C) 2026 yonggary-1</div>
    <div class="muted">이 프로그램은 자유 소프트웨어입니다. GNU 일반 공중 사용 허가서(GPL) 버전 3의 조건에 따라 다시 배포하거나 고칠 수 있습니다(GPL-3.0-only). 법이 허용하는 범위에서 어떤 보증도 하지 않습니다.</div>
    <div class="muted">소스 코드: https://github.com/yonggary-1/Koharu-Manager</div>
    <div class="muted">식자 계산은 당근망가번역기(CarrotMangaTranslator) 3.11.1(ucx0204, GPL-3.0-only)의 방식을 옮겨 2026년 12월 15일부터 고친 것입니다. 당근망가번역기, Koharu와 제휴 관계가 없습니다. https://github.com/ucx0204/CarrotMangaTranslator</div>
    <div class="row"><button data-what="license">라이선스 전문</button><button data-what="notices">다른 저작물 고지</button></div>
    <pre id="legalText" class="hide"></pre>
  </div>`;
}

/** 설정 창의 당근 글꼴 칸. c: carrotFonts 명령의 답(없으면 읽는 중). */
function carrotHtml(c) {
  if (!c) return '<div id="carrotBox" class="muted">글꼴 설치 상태를 확인하는 중…</div>';
  if (c.error) return `<div id="carrotBox" class="err">${esc(c.error)}</div>`;
  const rows = c.fonts.map((f) => `<div class="crow"><span class="cname">${esc(f.label)}</span>${f.faces.map((x) => {
    const mark = x.state === 'installed' ? '✓' : x.state === 'other' ? '△' : '✗';
    const tip = x.state === 'installed' ? `설치됨: ${x.file}${x.other ? `\n같은 이름·굵기의 다른 글꼴도 있음: ${x.other}` : ''}`
      : x.state === 'other' ? `같은 이름의 다른 판이 설치됨(Koharu는 이것을 씀): ${x.file}` : '설치 안 됨';
    return `<span class="cface ${x.state}" title="${esc(`Koharu 이름: ${x.family} 굵기 ${x.dwWeight} (${x.face})\n${tip}`)}">${mark} ${x.weight}</span>`;
  }).join('')}</div>`).join('');
  const judged = c.wanted == null ? '<div class="muted">프로젝트를 열면 글꼴 판단 현황이 보입니다.</div>'
    : `<div>이 프로젝트: 판단할 블록(가나·한자 원문) ${c.wanted}개 중 ${c.judged}개 판단됨${c.byFont.length
      ? ' · ' + c.byFont.slice(0, 6).map((x) => `${esc(x.label)} ${x.weight}: ${x.count}`).join(', ') : ''}</div>`;
  return `<div id="carrotBox">
    <div class="muted">당근 폴더(글꼴 파일과 판단기를 읽어 오는 곳, 여기에 설치하지 않음): ${c.dir ? esc(c.dir) : '<span class="err">못 찾음</span>'} <button id="cDir">폴더 고르기</button></div>
    <div class="muted">설치 위치: ${esc(c.fontDir)} (Windows 사용자 글꼴 폴더, Koharu가 글꼴을 찾는 곳)</div>
    <div class="clist">${rows}</div>
    <div class="muted">✓ 설치됨 · △ 같은 이름의 다른 판이 설치됨 · ✗ 설치 안 됨 · 숫자는 당근 굵기 (글자에 마우스를 올리면 Koharu에 넘길 이름)</div>
    <div class="row">${c.missing ? `<button id="cInstall" ${c.dir ? '' : 'disabled'}>없는 글꼴 ${c.missing}개 설치</button>` : '<span>당근 글꼴이 모두 설치돼 있습니다.</span>'}
      <button id="cRecheck">다시 검사</button>${c.wanted != null ? '<button id="cJudge">글꼴 다시 판단</button>' : ''}<span class="grow"></span></div>
    ${judged}
    ${c.note ? `<div class="cnote">${esc(c.note)}</div>` : ''}
  </div>`;
}

// ---------- 글자 블록 추가: Koharu가 찾지 못한 글자에 상자를 그려 블록으로 넣는다 ----------
function isSmall(id) { return !!(st.data && st.data.typesetSmall && st.data.typesetSmall[id] != null); }
// 반영·번역본 그리기 뒤 식자 결과(하한 아래로 줄인 블록)를 다시 받아 상자 색을 맞춘다
// Koharu에서 고쳤는데 아직 가져오지 않은 블록은 써 넣기가 덮지 않는다. 그 수를 알리는 글
function keptText(n) { return `Koharu에서 고친 블록 ${n}개는 덮지 않고 두었습니다. [코하루에서 읽어오기]를 누르면 가져옵니다`; }
async function refreshSmall() {
  try {
    const s = await call('typesetSmall');
    if (st.data) { st.data.typesetSmall = s.small || {}; st.data.typesetVertical = s.vertical || []; renderBoxes(); showDirBtns(); }
    return s.kept || 0;
  } catch { return 0; }
}
function isAdded(id) { return !!(st.data && st.data.added && st.data.added[id]); }
function setDrawMode(on) {
  st.drawing = on;
  const b = $('addBlock'); b.classList.toggle('pressed', on); b.setAttribute('aria-pressed', on ? 'true' : 'false');
  $('drawLayer').classList.toggle('hide', !on);
  $('drawLayer').innerHTML = '';
  setStatus(on ? '왼쪽 쪽 그림에서 찾지 못한 글자를 끌어서 상자로 감싸세요 (Esc: 그만두기)' : '', false, on);
}
function initDraw() {
  const layer = $('drawLayer');
  let start = null, rect = null;
  const pos = (e) => { const r = layer.getBoundingClientRect(); return { x: Math.max(0, Math.min(r.width, e.clientX - r.left)), y: Math.max(0, Math.min(r.height, e.clientY - r.top)) }; };
  layer.addEventListener('mousedown', (e) => {
    if (e.button !== 0) return;
    e.preventDefault();
    scheduleAutoTr();   // 상자를 그리는 동안은 모아 번역을 미룬다
    start = pos(e); layer.innerHTML = '';
    rect = document.createElement('div'); rect.className = 'rect'; layer.appendChild(rect);
    Object.assign(rect.style, { left: start.x + 'px', top: start.y + 'px', width: '0px', height: '0px' });
  });
  window.addEventListener('mousemove', (e) => {
    if (!start) return;
    const p = pos(e);
    Object.assign(rect.style, { left: Math.min(start.x, p.x) + 'px', top: Math.min(start.y, p.y) + 'px', width: Math.abs(p.x - start.x) + 'px', height: Math.abs(p.y - start.y) + 'px' });
  });
  window.addEventListener('mouseup', (e) => {
    if (!start) return;
    const p = pos(e), s = start; start = null;
    const w = Math.abs(p.x - s.x), h = Math.abs(p.y - s.y);
    if (w < 6 || h < 6) { layer.innerHTML = ''; return; }
    const k = st.data.pages[st.page].width / $('pageImg').clientWidth;   // 화면 픽셀 → 쪽 픽셀
    openAddBlock({ x: Math.min(s.x, p.x) * k, y: Math.min(s.y, p.y) * k, w: w * k, h: h * k });
  });
}
function wantTranslate() { return localStorage.getItem('addBlockTranslate') !== '0'; }
function openAddBlock(box) {
  const vertical = box.h >= box.w;
  openModal(`<h3>글자 블록 추가 (${st.page + 1}쪽)</h3>
    <div class="muted">그린 상자 ${Math.round(box.w)}×${Math.round(box.h)} 픽셀. 번역하거나 번역본을 볼 때 이 상자 자리의 글자를 지웁니다.</div>
    <div class="row"><b>원문 쓰기 방향</b>
      <label class="chk"><input type="radio" name="abDir" value="v" ${vertical ? 'checked' : ''}> 세로</label>
      <label class="chk"><input type="radio" name="abDir" value="h" ${vertical ? '' : 'checked'}> 가로</label></div>
    <b>원문</b> <span class="muted">비워 두면 OCR로 읽습니다. 틀리게 읽으면 목록의 [원문 고치기]로 고칩니다.</span>
    <textarea id="abText" rows="3" placeholder="(비우면 OCR)"></textarea>
    <label class="chk"><input id="abTr" type="checkbox" ${wantTranslate() ? 'checked' : ''}> 넣은 뒤 바로 번역 (번역 모델을 차례로 띄웁니다)</label>
    <div class="row"><span class="grow"></span><button id="abOk" class="primary">넣기</button><button onclick="closeModal()">취소</button></div>`);
  $('abOk').onclick = async () => {
    const text = $('abText').value.trim(), vert = document.querySelector('input[name="abDir"]:checked').value === 'v', tr = $('abTr').checked;
    localStorage.setItem('addBlockTranslate', tr ? '1' : '0');
    closeModal(); setDrawMode(false);
    await addBlock(box, vert, text, tr);
  };
}
// ---------- 다시 스캔: Koharu 감지기 임곗값을 바꿔 다시 찾고, 기존 블록과 겹치지 않는 것만 넣는다 ----------
async function openRescan() {
  let info = {};
  try { info = await call('rescanInfo'); } catch {}
  const cur = typeof info.threshold === 'number' ? info.threshold : null;
  const last = parseFloat(localStorage.getItem('rescanThreshold'));
  const def = !isNaN(last) ? last : cur != null ? Math.max(0.05, Math.round((cur - 0.2) * 100) / 100) : 0.4;
  openModal(`<h3>다시 스캔</h3>
    <div class="muted">Koharu 감지기 임곗값을 바꿔 글자를 다시 찾습니다. 지금 Koharu 설정: <b>${cur != null ? cur.toFixed(2) : '모름'}</b>.
      낮추면 더 많이 찾고(오인식도 늘 수 있음), 높이면 확실한 것만 찾습니다.</div>
    <div class="row"><b>임곗값</b> <input id="rsThr" type="number" min="0.05" max="0.95" step="0.05" value="${def}" style="width:6em"></div>
    <div class="row"><b>범위</b>
      <label class="chk"><input type="radio" name="rsScope" value="page" checked> 이 쪽(${st.page + 1}쪽)</label>
      <label class="chk"><input type="radio" name="rsScope" value="all"> 모든 쪽</label></div>
    <label class="chk"><input id="rsTr" type="checkbox" ${wantTranslate() ? 'checked' : ''}> 넣은 뒤 번역 (넣은 블록을 모아 한 번에)</label>
    <div class="muted">Koharu는 끄지 않습니다. Koharu Manager가 Koharu 설정 화면(파이프라인 → 감지기 → 고급)을 대신 눌러 임곗값을 바꾸고,
      고른 쪽의 원본 그림을 임시 쪽으로 넣어 글자를 찾은 뒤 임시 쪽을 지우고 임곗값을 원래대로 되돌립니다. 그동안 Koharu 화면이 설정으로 잠깐 바뀝니다. Koharu는 만지지 마세요.
      기존 블록과 겹치지 않는 새 글자만 넣은 블록(보라)으로 넣고, 기존 블록과 작업은 그대로 둡니다.
      높인 임곗값으로 스캔해도 기존 블록은 지우지 않고, 이번 스캔에서 안 잡힌 기존 블록 수만 알려 줍니다.</div>
    <div class="row"><span class="grow"></span><button id="rsOk" class="primary">스캔</button><button onclick="closeModal()">취소</button></div>`);
  $('rsOk').onclick = async () => {
    const thr = parseFloat($('rsThr').value), all = document.querySelector('input[name="rsScope"]:checked').value === 'all', tr = $('rsTr').checked;
    if (!(thr > 0 && thr < 1)) { setStatus('임곗값은 0과 1 사이로 넣으세요', true); return; }
    localStorage.setItem('rescanThreshold', String(thr));
    localStorage.setItem('addBlockTranslate', tr ? '1' : '0');
    closeModal();
    await flushTyping();
    let r;
    try { r = await run(`다시 스캔(임곗값 ${thr})`, 'rescan', { threshold: thr, pages: all ? null : [st.page] }); } catch { return; }
    await reloadPage(r.ids && r.ids[0]);
    const msg = `다시 스캔 끝(임곗값 ${thr}): 찾은 블록 ${r.found}, 새로 넣은 블록 ${r.added}, 기존 블록과 겹쳐 뺀 블록 ${r.overlap}`
      + (r.missed ? `, 이번 스캔에서 안 잡힌 기존 블록 ${r.missed}` : '');
    if (r.warning) { popup('다시 스캔', msg + ' · ' + r.warning, true); if (tr && r.added > 0) { st.trWant = true; scheduleAutoTr(); } return; }
    if (tr && r.added > 0) { st.trWant = true; setStatus(msg + ` · ${AUTO_TR_WAIT / 1000}초 뒤 넣은 블록을 모아 번역`); scheduleAutoTr(); }
    else popup('다시 스캔', msg);
  };
}
async function reloadPage(selId) {
  await loadData();
  goPage(st.page);
  if (selId && st.blockById.has(selId)) select(selId, true);
}
// 블록 넣기 줄(2026-12-17): 넣기는 차례로 바로 처리하고, 번역은 넣기가 멎은 뒤 넣은 블록을 모아 한 번에 한다.
// 전에는 블록마다 넣자마자 번역 모델 셋을 띄워(블록 하나에 약 35초) 그동안 다음 넣기가 "다른 작업이 진행 중"으로
// 거절되고, 그린 상자는 알림 없이 사라졌다. 이제 번역 중에 블록을 넣으면 번역을 멈추고 넣은 뒤 다시 모아 번역한다.
const AUTO_TR_WAIT = 5000;   // 마지막으로 넣은 뒤 이만큼 더 넣지 않으면 모아 번역
function scheduleAutoTr() {
  clearTimeout(st.trTimer); st.trTimer = null;
  if (st.trWant) st.trTimer = setTimeout(runAutoTr, AUTO_TR_WAIT);
}
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function waitIdle() { while (st.busy) await sleep(200); }
function addBlock(box, vertical, text, translate) {
  const q = { page: st.page, box };
  (st.pendAdds = st.pendAdds || []).push(q);
  renderBoxes();
  scheduleAutoTr();
  st.addChain = (st.addChain || Promise.resolve()).then(() => addOne(q, vertical, text, translate)).catch((e) => setStatus('글자 블록 추가: ' + e.message, true));
  return st.addChain;
}
async function addOne(q, vertical, text, translate) {
  try {
    await flushTyping();
    if (st.autoTr && st.busy) { setStatus('블록 넣기: 진행 중인 번역을 멈춥니다 (넣은 뒤 다시 모아 번역)…'); st.trStopped = true; try { await call('cancel'); } catch {} }
    else if (st.busy) setStatus('블록 넣기: 진행 중인 작업이 끝나기를 기다립니다…');
    let r;
    for (;;) {
      await waitIdle();
      try { r = await run('글자 블록 추가', 'addBlock', { page: q.page, box: q.box, vertical, text }); break; }
      catch (e) { if (!(e && e.busy)) return; }   // 기다리는 사이 다른 작업이 먼저 시작됨: 다시 기다린다
    }
    st.pendAdds = st.pendAdds.filter((x) => x !== q);
    await reloadPage(r.id);
    if (!r.source) { setStatus('OCR이 글자를 읽지 못했습니다. 원문을 직접 써 넣으세요', true); editSource(r.id); return; }
    if (translate) { st.trWant = true; setStatus(`블록을 넣었습니다: ${r.source} (블록을 더 넣지 않으면 ${AUTO_TR_WAIT / 1000}초 뒤 넣은 블록을 모아 번역)`); }
    else setStatus(`블록을 넣었습니다: ${r.source} (번역은 [코하루에서 읽어오기]로)`);
  } finally {
    st.pendAdds = (st.pendAdds || []).filter((x) => x !== q);
    renderBoxes();
    scheduleAutoTr();
  }
}
// 넣은 블록 모아 번역: 넣을 상자가 남았거나, 창이 열려 있거나, 다른 작업 중이면 미룬다
async function runAutoTr() {
  st.trTimer = null;
  if (!st.trWant || st.autoTr) return;
  if ((st.pendAdds && st.pendAdds.length) || st.busy || !$('modal').classList.contains('hide')) { scheduleAutoTr(); return; }
  let p;
  try { p = await call('pending'); } catch (e) { setStatus(e.message, true); return; }
  if (p.full) { st.trWant = false; setStatus('번역 모델 구성이 바뀌어 넣은 블록만 번역할 수 없습니다. [일괄 번역]으로 모두 다시 번역하세요', true); return; }
  if (!p.need) { st.trWant = false; return; }
  if (st.busy || (st.pendAdds && st.pendAdds.length)) { scheduleAutoTr(); return; }
  st.autoTr = true; st.trStopped = false;
  const sel = st.sel;
  try {
    await run(`넣은 블록 번역(${p.need}개, 블록을 더 넣으면 멈추고 다시 모아 번역)`, 'startAll', { all: false });
    st.trWant = false;
    await reloadPage(sel);
    setStatus(`넣은 블록 ${p.need}개를 번역했습니다`);
  } catch (e) {
    if (e && e.busy) { st.autoTr = false; scheduleAutoTr(); return; }   // 다른 작업이 먼저 시작됨: 끝난 뒤 다시
    if (!st.trStopped) st.trWant = false;   // 넣기 때문에 멈춘 것이면 넣은 뒤 다시 모아 번역
  } finally { st.autoTr = false; }
}
async function translateMissing(id, source) {
  let p;
  try { p = await call('pending'); } catch (e) { setStatus(e.message, true); return; }
  if (p.full) { setStatus('번역 모델 구성이 바뀌어 이 블록만 번역할 수 없습니다. [일괄 번역]으로 모두 다시 번역하세요', true); return; }
  try { await run('넣은 블록 번역', 'startAll', { all: false }); } catch { return; }
  await reloadPage(id);
  setStatus(`번역했습니다: ${source}` + (p.need > 1 ? ` (번역이 없던 다른 블록 ${p.need - 1}개도 함께)` : ''));
}
function editSource(id) {
  const b = st.blockById.get(id);
  openModal(`<h3>#${b.no} 원문 고치기</h3>
    <div class="muted">Koharu의 원문도 바뀝니다. 원문이 바뀌면 이 블록의 번역 후보와 고른 것은 지우고 다시 번역합니다.</div>
    <textarea id="esText" rows="3">${esc(b.source)}</textarea>
    <label class="chk"><input id="esTr" type="checkbox" ${wantTranslate() ? 'checked' : ''}> 고친 뒤 바로 번역</label>
    <div class="row"><span class="grow"></span><button id="esOk" class="primary">고치기</button><button onclick="closeModal()">취소</button></div>`);
  $('esText').focus();
  $('esOk').onclick = async () => {
    const text = $('esText').value.trim(), tr = $('esTr').checked;
    if (!text) { setStatus('원문이 비었습니다', true); return; }
    localStorage.setItem('addBlockTranslate', tr ? '1' : '0');
    closeModal();
    try { await run('원문 고치기', 'setSource', { block: id, text }); } catch { return; }
    await reloadPage(id);
    if (tr) { st.trWant = true; setStatus(`원문을 고쳤습니다. 블록을 더 넣지 않으면 ${AUTO_TR_WAIT / 1000}초 뒤 모아 번역합니다`); scheduleAutoTr(); }
    else setStatus('원문을 고쳤습니다. 번역은 [코하루에서 읽어오기]로');
  };
}
async function removeAdded(id) {
  const b = st.blockById.get(id);
  if (!confirm(`#${b.no} 넣은 블록(${b.source})을 지웁니다.\n\nKoharu에서도 이 블록(번역·글자 지운 자리)이 없어집니다. 진행할까요?`)) return;
  try { await run('넣은 블록 지우기', 'removeAdded', { block: id }); } catch { return; }
  await reloadPage(null);
  setStatus(`#${b.no} 넣은 블록을 지웠습니다`);
}

function openModal(html) { $('dlg').innerHTML = html; $('modal').classList.remove('hide'); }
const modalOpen = () => !$('modal').classList.contains('hide');
function closeModal() {
  // 번들 창: 치던 글을 저장하고 닫는다(칸을 벗어날 때 저장하므로)
  if (st.bundle && $('gItems') && $('dlg').contains(document.activeElement)) document.activeElement.blur();
  st.bundle = null;
  $('modal').classList.add('hide'); $('dlg').innerHTML = ''; }
window.closeModal = closeModal;

// ---------- 키보드 ----------
window.addEventListener('keydown', (e) => {
  if (!$('modal').classList.contains('hide')) { if (e.code === 'Escape') closeModal(); return; }
  if (st.drawing && e.code === 'Escape') { setDrawMode(false); return; }
  if (e.ctrlKey && e.code === 'KeyF' && st.data) { e.preventDefault(); openFind(false); return; }
  if (e.ctrlKey && e.code === 'KeyH' && st.data) { e.preventDefault(); openFind(true); return; }
  if (e.ctrlKey && e.code === 'KeyS') { e.preventDefault(); save(); return; }
  const t = e.target;
  const typing = t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.tagName === 'SELECT' || t.isContentEditable);
  if (typing) {
    if (e.code === 'Escape') t.blur();
    else if (e.code === 'Enter' && t.id === 'pageNo') { goPage((+t.value || 1) - 1); t.blur(); }
    else if (e.code === 'Enter' && t.id === 'fq') find();
    return;
  }
  if (e.code === 'Escape' && msgOpen()) { closeMsg(); return; }
  if (!st.data || $('pick').classList.contains('hide')) return;
  const k = keyName(e);
  if (!k) return;
  if (st.cfg.prevKeys.includes(k)) { e.preventDefault(); goPage(st.page - 1); }
  else if (st.cfg.nextKeys.includes(k)) { e.preventDefault(); goPage(st.page + 1); }
  else for (const id of ['pageSkip', 'rescan', 'addBlock']) {
    if (!(st.cfg[id + 'Keys'] || []).includes(k)) continue;
    e.preventDefault();
    if (!e.repeat) $(id).click();   // 누르고 있어도 한 번만
    return;
  }
});
window.addEventListener('resize', () => st.data && renderBoxes());

// ---------- 시작 ----------
(async () => {
  st.cfg = await call('init');
  $('btnConnect').onclick = connect;
  $('btnRefresh').onclick = refresh;
  $('btnClose').onclick = closeProject;
  $('btnTranslate').onclick = translateAll;
  $('btnNewBundle').onclick = newBundle;
  $('btnOne').onclick = translateOne;
  initDrop();
  $('btnToPick').onclick = openPick;
  $('btnCancel').onclick = () => call('cancel');
  $('btnPrev').onclick = () => goPage(st.page - 1);
  $('btnNext').onclick = () => goPage(st.page + 1);
  $('pageNo').onchange = () => goPage((+$('pageNo').value || 1) - 1);
  $('onlyDiff').onchange = () => { renderList(); renderBoxes(); };
  $('pageSkip').onclick = () => setPageSkip(!pageSkipped(st.page));
  $('allVert').onclick = () => setAllDir('vertical');
  $('allHorz').onclick = () => setAllDir('horizontal');
  $('addBlock').onclick = () => setDrawMode(!st.drawing);
  $('rescan').onclick = () => { if (st.busy) { popup('다시 스캔', '다른 작업이 진행 중입니다. 끝나거나 멈춘 뒤 다시 하세요', true); return; } openRescan(); };
  $('btnPages').onclick = () => setPagesOpen($('pages').classList.contains('hide'));
  initDraw();
  showKeyTips();
  $('typeset').onchange = () => setTypeset($('typeset').value);
  $('typesetFont').onchange = () => setTypesetFont($('typesetFont').value);
  $('viewOrig').onclick = () => setView('orig');
  $('viewTrans').onclick = () => setView('trans');
  $('btnFind').onclick = () => openFind(false);
  $('btnUndo').onclick = undo;
  $('btnMarks').onclick = toggleMarks;
  $('btnSettings').onclick = openSettings;
  $('btnWork').onclick = openWork;
  $('btnReset').onclick = reset;
  $('btnApply').onclick = apply;
  $('btnSave').onclick = save;
  window.flushBeforeClose = async () => { await flushTyping(); if (st.data) await call('save', { page: st.page, flush: true }); return true; };
  $('btnExport').onclick = exportJpg;
  initExportMode();
  $('fGo').onclick = find;
  $('fPrev').onclick = () => gotoHit(st.hitIdx - 1);
  $('fNext').onclick = () => gotoHit(st.hitIdx + 1);
  $('fOne').onclick = replaceOne;
  $('fAllPreview').onclick = bulkPreview;
  $('fBulkApply').onclick = bulkApply;
  $('fBulkCancel').onclick = () => $('fBulk').classList.add('hide');
  $('fBulkAll').onclick = () => $('fBulkList').querySelectorAll('input').forEach((x) => (x.checked = true));
  $('fBulkNone').onclick = () => $('fBulkList').querySelectorAll('input').forEach((x) => (x.checked = false));
  $('fClose').onclick = () => $('find').classList.add('hide');
  $('modal').onclick = (e) => { if (e.target.id === 'modal') closeModal(); };
  $('msgOk').onclick = closeMsg;
  if (!st.cfg.models.length) popup('번역 모델', '번역 모델을 고르지 않았습니다. 설정(⚙)에서 고르세요.', true);
  const mg = st.cfg.migrated;
  if (mg) log(`데이터 파일을 만들었습니다: ${st.cfg.dataFile}. 예전 설정 ${mg.settings ? '옮김' : '없음'}, 예전 작업 ${mg.projects}개 옮김`
    + (mg.missing.length ? `. 그중 ${mg.missing.length}개는 코하루 파일 위치를 아직 모릅니다: 코하루에서 그 프로젝트를 열고 [코하루 연결]을 누르면 연결되어 이어집니다` : ''));
  loadBundles();
  // 켤 때: Koharu Manager에서 한 작업 중 Koharu에서 지워진 것이 있으면 그 데이터를 지울지 묻는다
  const miss = st.cfg.missing || [];
  if (miss.length) {
    const last = miss.find((m) => m.last), rest = miss.filter((m) => !m.last);
    const line = (m) => `· ${m.name}` + (m.saved ? ` (마지막으로 연 때 ${m.saved.replace('T', ' ')})` : '');
    const text = (last ? `마지막으로 연 프로젝트가 코하루에서 삭제되었습니다.\n\n${line(last)}\n\n` : '')
      + (rest.length ? `${last ? '그 밖에 ' : ''}코하루에서 삭제된 프로젝트가 ${rest.length}개 있습니다.\n\n${rest.map(line).join('\n')}\n\n` : '');
    if (confirm(text + `삭제된 프로젝트의 Koharu Manager 데이터(번역 후보·고른 것 등)도 지울까요?\n[취소]를 누르면 남겨 두고, 다음에 켤 때 다시 묻습니다.`)) {
      try { const n = await call('dropProjects', { keys: miss.map((m) => m.key) }); setStatus(`지워진 프로젝트의 데이터 ${n}개를 지웠습니다`); } catch (e) { setStatus(e.message, true); }
    }
  }
})();
