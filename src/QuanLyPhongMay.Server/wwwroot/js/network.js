const net = id => document.getElementById('net-' + id);
let netAllowed = false, netActive = false, netPaused = false, netTimer, netRequest;
let netEvents = [];

function networkAccess(allowed) {
  netAllowed = allowed;
  document.getElementById('nav-network').style.display = allowed ? 'flex' : 'none';
  if (!allowed) {
    networkOpen(false);
    netEvents = [];
    net('rows').replaceChildren();
    if (currentView === 'network') switchView('grid');
  }
}

function networkOpen(active) {
  netActive = active && netAllowed;
  clearTimeout(netTimer);
  netRequest?.abort();
  if (netActive && !netPaused) readNetwork();
}

async function readNetwork() {
  const request = netRequest = new AbortController();
  try {
    const response = await fetch('/api/network-events', { cache:'no-store', signal:request.signal });
    if ([401,403].includes(response.status)) return networkAccess(false);
    if (!response.ok) throw Error();
    const events = await response.json();
    if (request.signal.aborted) return;
    netEvents = events;
    net('state').textContent = '● Trực tiếp · cập nhật mỗi giây';
    drawNetwork();
  } catch {
    if (!request.signal.aborted) net('state').textContent = 'Không cập nhật được · đang thử lại';
  } finally {
    if (!request.signal.aborted && netActive && !netPaused) netTimer = setTimeout(readNetwork, 1000);
  }
}

function drawNetwork() {
  const mode = net('mode').value, query = net('search').value.trim().toLowerCase();
  const lockKey = e => [e.peer, e.commandId, e.detail.split(' · ').at(-1)].join('|');
  const locks = new Map(netEvents.filter(e => e.kind === 'CmdLockInput' && e.commandId)
    .map(e => [lockKey(e), e]));
  const rows = document.createDocumentFragment();
  let count = 0;
  for (const e of netEvents) {
    const sent = e.kind === 'Ack' && e.commandId ? locks.get(lockKey(e)) : null;
    if (mode === 'main' ? e.background : mode === 'lock' ? e.kind !== 'CmdLockInput' &&
      !sent : mode !== 'all' && mode !== e.protocol) continue;
    if (query && ![e.kind,e.peer,e.commandId,e.detail,e.direction].join(' ').toLowerCase().includes(query)) continue;
    const row = document.createElement('tr');
    function cell(value) { const td = row.insertCell(); td.textContent = value; return td; }
    const time = new Date(e.at);
    cell(time.toTimeString().slice(0,8) + '.' + String(time.getMilliseconds()).padStart(3,'0'));
    cell(e.protocol + ' ' + e.direction).className = e.direction;
    cell(e.peer);
    cell(e.kind + (e.code == null ? '' : ' · 0x' + e.code.toString(16).toUpperCase().padStart(2,'0')));
    const size = cell(e.direction === 'ERR' ? '—' : e.bits.toLocaleString('vi-VN') + ' bit');
    if (e.direction !== 'ERR') {
      const sub = document.createElement('small');
      sub.textContent = e.code == null ? e.bytes + ' B' : e.payloadBytes + ' + 7 = ' + e.bytes + ' B';
      size.append(sub);
    }
    const detail = cell(e.detail || (e.direction === 'TX' ? 'Đã ghi khung' : 'Đã đọc khung'));
    if (sent && sent.id < e.id) {
      const elapsed = time.getTime() - Date.parse(sent.at);
      if (elapsed >= 0) {
        const label = document.createElement('small');
        label.textContent = 'TX → ACK · ' + elapsed + ' ms';
        detail.append(label);
      }
    }
    if (e.commandId) {
      const button = document.createElement('button');
      button.textContent = '#' + e.commandId;
      button.onclick = () => { net('search').value = e.commandId; drawNetwork(); };
      detail.append(button);
    }
    rows.append(row);
    count++;
  }
  net('count').textContent = count + ' dòng';
  if (!count) {
    const td = document.createElement('tr').insertCell();
    td.colSpan = 6;
    td.textContent = 'Chưa có sự kiện phù hợp.';
    rows.append(td.parentNode);
  }
  net('rows').replaceChildren(rows);
}
net('search').oninput = net('mode').onchange = drawNetwork;
net('pause').onclick = () => {
  netPaused = !netPaused;
  net('pause').textContent = netPaused ? 'Tiếp tục' : 'Tạm dừng';
  net('state').textContent = netPaused ? 'Đã dừng hiển thị · Server vẫn ghi' : 'Đang cập nhật…';
  networkOpen(true);
};
