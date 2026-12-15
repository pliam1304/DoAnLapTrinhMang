// Logic điều khiển giao diện QuanLyPhongMay Server Dashboard (Hỗ trợ Phân quyền Host / CoAdmin / Viewer + Chia sẻ Link & QR Code)

let currentView = 'grid';
let statusFilter = 'ALL';
let searchQuery = '';
let workstationsCache = [];
let zoomedClientId = null;
let isAuthenticated = false;
let currentUser = { username: 'host', role: 'Host', canControl: true, isHost: true };
let accountsCache = [];
let lanBaseUrl = window.location.origin;
let pollTimer = null;
let allowRealShutdown = false;

function escapeHtml(str) {
  return String(str ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;');
}

function showToast(message) {
  const container = document.getElementById('toast-container');
  const el = document.createElement('div');
  el.className = 'toast';
  el.textContent = message;
  container.appendChild(el);
  setTimeout(() => {
    el.remove();
  }, 3200);
}

function toggleTheme() {
  const html = document.documentElement;
  const isDark = html.classList.toggle('dark');
  localStorage.setItem('phongmay-theme', isDark ? 'dark' : 'light');
  showToast(isDark ? 'Đã chuyển sang Chế độ Tối (Dark Mode)' : 'Đã chuyển sang Chế độ Sáng (Light Mode)');
}

function initTheme() {
  const saved = localStorage.getItem('phongmay-theme');
  if (saved !== 'dark') {
    document.documentElement.classList.remove('dark');
  } else {
    document.documentElement.classList.add('dark');
  }
}

function applyRolePermissionsToUi(user) {
  currentUser = user || { username: 'viewer', role: 'Viewer', canControl: false, isHost: false };
  setScreenBroadcastAccess(currentUser.isHost);
  const roleLabel =
    currentUser.role === 'Host'
      ? 'Host Admin'
      : currentUser.role === 'CoAdmin'
      ? 'Đồng Quản trị'
      : 'Chỉ theo dõi';

  const pill = document.getElementById('current-user-pill');
  if (pill) {
    pill.textContent = `@${currentUser.username} • ${roleLabel}`;
  }

  const ctrlGroup = document.getElementById('navbar-control-group');
  if (ctrlGroup) {
    ctrlGroup.style.display = currentUser.canControl ? 'flex' : 'none';
  }

  const zoomCtrl = document.getElementById('zoom-control-btns');
  if (zoomCtrl) {
    zoomCtrl.style.display = currentUser.canControl ? 'flex' : 'none';
  }

  const simNav = document.getElementById('nav-simulator');
  if (simNav) {
    simNav.style.display = currentUser.canControl ? 'flex' : 'none';
  }
  for (const id of ['nav-files', 'nav-system']) {
    document.getElementById(id).hidden = !currentUser.canControl;
    document.getElementById(id).style.display = currentUser.canControl ? 'flex' : 'none';
  }
  if (!currentUser.canControl && currentView === 'files') switchView('grid');
  networkAccess(currentUser.canControl);
  setFileTransferAccess(currentUser.canControl);
  setClassroomMonitorAccess(currentUser.canControl);

  const shareBtn = document.getElementById('btn-share-access');
  if (shareBtn) {
    shareBtn.style.display = currentUser.isHost ? 'inline-flex' : 'none';
  }

  const logoutBtn = document.getElementById('btn-logout');
  if (logoutBtn) {
    logoutBtn.style.display = currentUser.username !== 'host' ? 'inline-flex' : 'none';
  }
}

function switchView(viewName) {
  currentView = viewName;
  const stations = viewName === 'grid' || viewName === 'table';
  document.querySelector('.station-heading').hidden = !stations;
  document.querySelector('.station-filters').hidden = !stations;
  document.getElementById('station-title').textContent = viewName === 'grid' ? 'Giám sát máy trạm' : 'Danh sách máy trạm';
  document.getElementById('size-control').hidden = viewName !== 'grid';
  document.querySelector('.phongmay-shell').dataset.view = viewName;
  window.scrollTo(0, 0);
  document.querySelector('.phongmay-shell').classList.toggle('network-layout', viewName === 'network');
  networkOpen(viewName === 'network');
  document.querySelector('.phongmay-shell').classList.toggle('lesson-layout', viewName === 'classroom');
  if (viewName === 'classroom') classroomRefresh();
  ['grid', 'table', 'alerts', 'simulator', 'classroom', 'network', 'files'].forEach((v) => {
    const sec = document.getElementById('view-' + v);
    const nav = document.getElementById('nav-' + v);
    if (sec) sec.style.display = v === viewName ? (v === 'classroom' ? 'flex' : 'block') : 'none';
    if (nav) nav.classList.toggle('active', v === viewName);
  });
}

function setStatusFilter(filter) {
  statusFilter = filter;
  ['ALL', 'Online', 'Locked', 'Offline'].forEach((f) => {
    const btn = document.getElementById('filter-' + f);
    if (btn) {
      btn.className = f === filter ? 'btn btn-sm btn-primary' : 'btn btn-sm btn-secondary';
    }
  });
  renderWorkstations(workstationsCache);
}

function onSearchInput(val) {
  searchQuery = (val || '').trim().toLowerCase();
  renderWorkstations(workstationsCache);
}

function matchesFilter(ws) {
  if (statusFilter !== 'ALL' && ws.status !== statusFilter) {
    return false;
  }
  if (searchQuery) {
    const hay = `${ws.hostname} ${ws.ipAddress} ${ws.osDescription} ${ws.clientId}`.toLowerCase();
    if (!hay.includes(searchQuery)) return false;
  }
  return true;
}

async function fetchOverview() {
  if (!isAuthenticated) return;
  try {
    const res = await fetch('/api/overview', { cache: 'no-store' });
    if (res.status === 401) {
      isAuthenticated = false;
      networkAccess(false);
      clearLessonView();
      setScreenBroadcastAccess(false);
      setFileTransferAccess(false);
      setClassroomMonitorAccess(false);
      closeZoomModal();
      document.getElementById('auth-modal').classList.add('open');
      return;
    }
    if (!res.ok) return;
    const data = await res.json();

    allowRealShutdown = data.security?.allowRealShutdown === true;

    if (data.currentUser) {
      applyRolePermissionsToUi(data.currentUser);
    }

    document.getElementById('server-host-badge').textContent =
      `${data.serverName} (${data.serverIp}:${data.httpPort || 5050}) • UDP :${data.udpPort} • TCP :${data.tcpPort}`;

    document.getElementById('badge-online-count').textContent = data.metrics.onlineCount;
    document.getElementById('badge-total-count').textContent = data.metrics.totalWorkstations;
    document.getElementById('badge-alert-count').textContent = (data.alerts || []).length;
    document.getElementById('badge-sim-count').textContent = data.simulatedCount;

    document.getElementById('metric-bw').textContent = `${data.metrics.totalBandwidthKbps} KB/s`;
    document.getElementById('metric-fps').textContent = `${data.metrics.totalFps} FPS`;
    document.getElementById('metric-udp').textContent = data.metrics.udpPackets;
    document.getElementById('metric-tcp').textContent = data.metrics.tcpFrames;
    document.getElementById('metric-cmd-count').textContent = `${data.metrics.commandsSent} lệnh`;

    workstationsCache = data.workstations || [];
    updateClassroomMonitorWorkstations(workstationsCache);
    renderWorkstations(workstationsCache);
    renderTable(workstationsCache);
    renderAlertsHistory(data.alerts || []);
    renderActivityLogs(data.logs || []);
    updateZoomModalIfOpen();
  } catch {
    // Ignore transient network poll error
  }
}

function renderWorkstations(list) {
  const container = document.getElementById('workstation-grid-container');
  const filtered = list.filter(matchesFilter);
  const empty = document.getElementById('grid-empty');
  empty.hidden = filtered.length !== 0;
  empty.textContent = list.length ? 'Không có máy trạm khớp với bộ lọc.' : 'Chưa có máy trạm. Mở Agent trên Windows để kết nối.';
  const online = list.filter(w => w.isTcpConnected).length;
  const locked = list.filter(w => w.isLocked).length;
  const summary = online + ' / ' + list.length + ' máy kết nối · ' + locked + ' máy đã khóa';
  const label = document.getElementById('station-summary');
  if (label.textContent !== summary) label.textContent = summary;
  container.classList.toggle('single', filtered.length === 1);
  if (!container.classList.contains('sized'))
    document.getElementById('tile-size').value = filtered.length === 1 ? 900 : 320;
  const validIds = new Set(filtered.map((w) => w.clientId));

  Array.from(container.children).forEach((child) => {
    if (!validIds.has(child.dataset.clientId)) {
      child.remove();
    }
  });

  filtered.forEach((ws) => {
    let card = document.getElementById(`ws-card-${ws.clientId}`);
    if (!card) {
      card = document.createElement('div');
      card.id = `ws-card-${ws.clientId}`;
      card.dataset.clientId = ws.clientId;
      card.className = 'phongmay-card ws-card';
      card.innerHTML = `
        <div class="ws-card-header">
          <div class="ws-title-group">
            <div class="ws-hostname">
              <span class="ws-name-text"></span>
              <span class="ws-sim-tag" style="font-size:0.65rem;padding:0.1rem 0.4rem;border-radius:999px;background:hsl(var(--secondary));color:hsl(var(--muted-foreground));"></span>
            </div>
            <div class="ws-ip"></div>
          </div>
          <span class="status-pill"></span>
        </div>
        <button type="button" class="ws-screen-box">
          <img class="ws-img" alt="" />
          <span class="ws-overlay-meta"></span>
        </button>
        <div class="ws-card-footer">
          <div style="font-size:0.71rem;color:hsl(var(--muted-foreground));overflow:hidden;text-overflow:ellipsis;white-space:nowrap;" class="ws-ack-text"></div>
          <div class="ws-action-btns" style="display:flex;gap:0.35rem;flex-shrink:0;">
            <button class="btn btn-secondary btn-sm ws-lock-btn"></button>
            <button class="btn btn-secondary btn-sm ws-alert-btn" title="Gửi thông báo khẩn tới máy này">Thông báo</button>
            <button class="btn btn-destructive btn-sm ws-shutdown-btn" title="Tắt máy hoặc hủy tắt máy">Tắt</button>
          </div>
        </div>
      `;
      card.querySelector('.ws-screen-box').onclick = () => openZoomModal(ws.clientId);
      card.querySelector('.ws-alert-btn').onclick = () => openAlertModal(ws.clientId);
      card.querySelector('.ws-shutdown-btn').onclick = () => openShutdownModal(ws.clientId);
      container.appendChild(card);
    }

    card.classList.toggle('locked', ws.isLocked);
    card.querySelector('.ws-name-text').textContent = ws.hostname;
    card.querySelector('.ws-sim-tag').textContent = ws.isSimulated ? 'Giả lập' : '';
    card.querySelector('.ws-ip').textContent = `${ws.ipAddress} • ${ws.osDescription}`;

    const pill = card.querySelector('.status-pill');
    if (ws.status === 'Locked') {
      pill.className = 'status-pill status-locked';
      pill.textContent = 'Đã khóa';
    } else if (ws.status === 'Online') {
      pill.className = 'status-pill status-online';
      pill.textContent = 'Trực tuyến';
    } else {
      pill.className = 'status-pill status-offline';
      pill.textContent = 'Ngoại tuyến';
    }

    const screenButton = card.querySelector('.ws-screen-box');
    screenButton.disabled = !ws.isTcpConnected;
    screenButton.setAttribute('aria-label', `Theo dõi màn hình ${ws.hostname}`);
    card.querySelector('.ws-overlay-meta').textContent =
      `${ws.streamMode === 'paused' ? 'Đã tạm dừng' : ws.streamMode === 'zoom' ? 'HD' : 'Ảnh tổng quan'} • ${ws.currentFps} FPS • ${ws.bandwidthKbps} KB/s • ${ws.pingMs}ms`;

    card.querySelector('.ws-ack-text').textContent = ws.lastAckDetail || 'Sẵn sàng';

    const actionBtns = card.querySelector('.ws-action-btns');
    if (actionBtns) {
      actionBtns.style.display = currentUser.canControl ? 'flex' : 'none';
    }

    const lockBtn = card.querySelector('.ws-lock-btn');
    lockBtn.textContent = ws.isLocked ? 'Mở khóa' : 'Khóa';
    lockBtn.onclick = () => sendLockCommand(ws.clientId, !ws.isLocked);

    if (currentView === 'grid' && !zoomedClientId && ws.hasFrame && ws.streamMode !== 'paused') {
      const img = card.querySelector('.ws-img');
      const frameUrl = `/api/frame/${encodeURIComponent(ws.clientId)}?v=${ws.totalFramesReceived}`;
      if (img.getAttribute('src') !== frameUrl) img.src = frameUrl;
    }
  });
}

function renderTable(list) {
  const tbody = document.getElementById('workstation-table-body');
  if (!tbody) return;
  const filtered = list.filter(matchesFilter);
  tbody.innerHTML = filtered
    .map(
      (ws) => `
    <tr>
      <td><b>${escapeHtml(ws.hostname)}</b><div style="font-size:0.7rem;color:hsl(var(--muted-foreground));">${escapeHtml(ws.clientId)}</div></td>
      <td>${escapeHtml(ws.ipAddress)}</td>
      <td>${escapeHtml(ws.osDescription)}</td>
      <td><span class="status-pill ${ws.status === 'Locked' ? 'status-locked' : ws.status === 'Online' ? 'status-online' : 'status-offline'}">${ws.status === 'Locked' ? 'Đã khóa' : ws.status === 'Online' ? 'Trực tuyến' : 'Ngoại tuyến'}</span></td>
      <td>${escapeHtml(ws.streamMode).toUpperCase()}</td>
      <td>${Number(ws.currentFps)} FPS • ${Number(ws.bandwidthKbps)} KB/s</td>
      <td>${Number(ws.pingMs)} ms</td>
      <td>
        <div style="display:flex;gap:0.35rem;">
          <button class="btn btn-secondary btn-sm" onclick="openZoomModal('${escapeHtml(ws.clientId)}')">Xem HD</button>
          ${
            currentUser.canControl
              ? `<button class="btn btn-secondary btn-sm" onclick="sendLockCommand('${escapeHtml(ws.clientId)}', ${!ws.isLocked})">${ws.isLocked ? 'Mở khóa' : 'Khóa'}</button>
                 <button class="btn btn-secondary btn-sm" onclick="openAlertModal('${escapeHtml(ws.clientId)}')">Thông báo</button>
                 <button class="btn btn-destructive btn-sm" onclick="openShutdownModal('${escapeHtml(ws.clientId)}')">Tắt máy</button>`
              : `<span style="font-size:0.72rem;color:hsl(var(--muted-foreground));align-self:center;">Chỉ xem</span>`
          }
        </div>
      </td>
    </tr>
  `
    )
    .join('') || '<tr><td colspan="8">Không có máy trạm phù hợp.</td></tr>';
}

function renderAlertsHistory(alerts) {
  const el = document.getElementById('alerts-history-list');
  if (!el) return;
  if (!alerts.length) {
    el.innerHTML = `<div style="padding:1rem;border-radius:0.75rem;background:hsl(var(--secondary));font-size:0.8rem;color:hsl(var(--muted-foreground));">Chưa có thông báo khẩn nào được phát trong phiên này.</div>`;
    return;
  }

  el.innerHTML = alerts
    .map(
      (a) => `
    <div style="padding:0.9rem 1rem;border-radius:0.85rem;background:hsl(var(--secondary));border:1px solid hsl(var(--border));display:flex;flex-direction:column;gap:0.4rem;">
      <div style="display:flex;justify-content:space-between;align-items:center;">
        <span style="font-weight:700;font-size:0.88rem;">${escapeHtml(a.title)} <span style="font-size:0.72rem;color:hsl(var(--muted-foreground));">(${escapeHtml(a.sentAtText)})</span></span>
        <span class="status-pill ${a.ackCount >= a.targetCount ? 'status-online' : 'status-locked'}">
          Đã xác nhận đọc (ACK): ${Number(a.ackCount)} / ${Number(a.targetCount)} máy
        </span>
      </div>
      <div style="font-size:0.8rem;">${escapeHtml(a.message)}</div>
      <div style="font-size:0.73rem;color:hsl(var(--muted-foreground));">
        Máy đã bấm xác nhận: ${a.ackHostnames && a.ackHostnames.length ? a.ackHostnames.map(escapeHtml).join(', ') : 'Đang chờ máy trạm phản hồi gói 0x07 ACK...'}
      </div>
    </div>
  `
    )
    .join('');
}

function renderActivityLogs(logs) {
  const feed = document.getElementById('activity-log-feed');
  if (!feed) return;
  feed.innerHTML = logs
    .map(
      (l) => `
    <div class="log-item">
      <div style="display:flex;justify-content:space-between;font-weight:700;font-size:0.7rem;color:hsl(var(--muted-foreground));">
        <span>[${escapeHtml(l.category)}]</span>
        <span>${escapeHtml(l.timestampText)}</span>
      </div>
      <div style="margin-top:0.15rem;">${escapeHtml(l.message)}</div>
    </div>
  `
    )
    .join('');
}

async function triggerUdpScan() {
  const res = await fetch('/api/discover', { method: 'POST' });
  const data = await res.json();
  showToast(data.message || 'Đã phát gói UDP Broadcast DISCOVER');
  fetchOverview();
}

async function sendLockCommand(targetClientId, locked) {
  const res = await fetch('/api/control/lock', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ targetClientId, locked })
  });
  const data = await res.json();
  showToast(data.message || 'Đã gửi lệnh điều khiển khóa');
  fetchOverview();
}

// --- ZOOM MODAL ---
function openZoomModal(clientId) {
  if (zoomedClientId) return;
  zoomedClientId = clientId;
  document.getElementById('zoom-modal').classList.add('open');
  const img = document.getElementById('zoom-stream-img');
  img.onerror = () => {
    closeZoomModal();
    showToast('Không mở được luồng. Kiểm tra kết nối hoặc xem phòng đang theo dõi máy khác.');
  };
  img.src = `/api/frame/${encodeURIComponent(clientId)}/live`;
  updateZoomModalIfOpen();
}

function closeZoomModal() {
  zoomedClientId = null;
  const img = document.getElementById('zoom-stream-img');
  img.onerror = null;
  img.removeAttribute('src');
  document.getElementById('zoom-modal').classList.remove('open');
}

document.addEventListener('keydown', (event) => {
  if (event.key === 'Escape' && zoomedClientId &&
      !document.querySelector('.modal-backdrop.open:not(#zoom-modal)')) {
    closeZoomModal();
  }
});

function updateZoomModalIfOpen() {
  if (!zoomedClientId) return;
  const ws = workstationsCache.find((w) => w.clientId === zoomedClientId);
  if (!ws) return;

  document.getElementById('zoom-title').textContent =
    `Giám sát trực tiếp: ${ws.hostname} (${ws.ipAddress})`;
  document.getElementById('zoom-subtitle').textContent =
    `Chế độ ${ws.streamMode.toUpperCase()} • ${ws.currentFps} FPS • ${ws.bandwidthKbps} KB/s • Ping ${ws.pingMs} ms`;
  document.getElementById('zoom-ack-status').textContent = ws.lastAckDetail;
}

function zoomToggleLock(locked) {
  if (zoomedClientId) sendLockCommand(zoomedClientId, locked);
}
function zoomOpenAlert() {
  if (zoomedClientId) openAlertModal(zoomedClientId);
}
function zoomOpenShutdown() {
  if (zoomedClientId) openShutdownModal(zoomedClientId);
}

// --- EMERGENCY ALERT MODAL ---
function openAlertModal(targetClientId) {
  document.getElementById('alert-target').value = targetClientId || 'ALL';
  document.getElementById('alert-modal').classList.add('open');
}
function closeAlertModal() {
  document.getElementById('alert-modal').classList.remove('open');
}
function fillAlertPreset(text) {
  document.getElementById('alert-message').value = text;
}
async function submitAlertCommand() {
  const targetClientId = document.getElementById('alert-target').value;
  const severity = document.getElementById('alert-severity').value;
  const title = document.getElementById('alert-title').value;
  const message = document.getElementById('alert-message').value;

  const res = await fetch('/api/control/alert', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ targetClientId, title, message, severity })
  });
  const data = await res.json();
  closeAlertModal();
  showToast(data.message || 'Đã phát thông báo khẩn cấp');
  fetchOverview();
}

// --- SHUTDOWN MODAL ---
function openShutdownModal(targetClientId) {
  document.getElementById('shutdown-target').value = targetClientId || 'ALL';
  const dryRun = document.getElementById('shutdown-dryrun');
  dryRun.checked = true;
  dryRun.disabled = !allowRealShutdown;
  document.getElementById('shutdown-config-note').hidden = allowRealShutdown;
  document.getElementById('shutdown-modal').classList.add('open');
}
function closeShutdownModal() {
  document.getElementById('shutdown-modal').classList.remove('open');
}
async function submitShutdownCommand(action) {
  const targetClientId = document.getElementById('shutdown-target').value;
  const delaySeconds = parseInt(document.getElementById('shutdown-delay').value, 10) || 15;
  const reason = document.getElementById('shutdown-reason').value;
  const dryRun = document.getElementById('shutdown-dryrun').checked;

  const res = await fetch('/api/control/shutdown', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ targetClientId, action, delaySeconds, dryRun, reason })
  });
  const data = await res.json();
  if (res.ok) closeShutdownModal();
  showToast(data.message || (res.ok ? 'Đã gửi lệnh tắt máy' : 'Gửi lệnh tắt máy thất bại'));
  fetchOverview();
}

// --- SIMULATOR ---
async function setSimulatedCount(count) {
  const res = await fetch('/api/simulator', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ count })
  });
  const data = await res.json();
  showToast(data.message || `Đã đặt ${count} máy trạm giả lập`);
  fetchOverview();
}

// --- SHARE LINK, QR CODE & ACCOUNT MANAGEMENT (HOST) ---
async function openShareModal() {
  document.getElementById('share-modal').classList.add('open');
  await loadAccountsForHost();
}

function closeShareModal() {
  document.getElementById('share-modal').classList.remove('open');
}

async function loadAccountsForHost() {
  try {
    const res = await fetch('/api/accounts', { cache: 'no-store' });
    if (!res.ok) return;
    const data = await res.json();
    lanBaseUrl = data.lanBaseUrl || window.location.origin;
    accountsCache = data.accounts || [];

    document.getElementById('share-lan-url').value = lanBaseUrl;
    const defaultInviteAcc = accountsCache.find((a) => a.username === 'viewer') || accountsCache[0];
    if (defaultInviteAcc) {
      selectAccountForQr(defaultInviteAcc.username);
    }

    const tbody = document.getElementById('accounts-table-body');
    tbody.innerHTML = accountsCache
      .map((a) => {
        const roleBadge =
          a.role === 'Host'
            ? '<span class="status-pill status-locked">Host (Toàn quyền)</span>'
            : a.role === 'CoAdmin'
            ? '<span class="status-pill status-online">Co-Admin (Điều khiển)</span>'
            : '<span class="status-pill status-offline">Viewer (Chỉ theo dõi)</span>';

        return `
        <tr>
          <td><b>@${escapeHtml(a.username)}</b></td>
          <td><code style="padding:0.15rem 0.45rem;border-radius:0.4rem;background:hsl(var(--secondary));font-weight:700;">${escapeHtml(a.password)}</code></td>
          <td>${roleBadge}</td>
          <td>
            <div style="display:flex;gap:0.35rem;flex-wrap:wrap;">
              <button class="btn btn-secondary btn-sm" onclick="copyAccountCredentials('${escapeHtml(a.username)}', '${escapeHtml(a.password)}', '${escapeHtml(a.role)}')">Copy TK &amp; MK</button>
              <button class="btn btn-secondary btn-sm" onclick="selectAccountForQr('${escapeHtml(a.username)}')">Hiện QR &amp; Link 1 chạm</button>
              ${
                a.username !== 'admin'
                  ? `<button class="btn btn-destructive btn-sm" onclick="deleteAccount('${escapeHtml(a.username)}')">Xóa</button>`
                  : ''
              }
            </div>
          </td>
        </tr>
      `;
      })
      .join('');
  } catch {
    // Ignore error
  }
}

function selectAccountForQr(username) {
  const acc = accountsCache.find((a) => a.username === username);
  if (!acc) return;
  document.getElementById('share-invite-url').value = acc.inviteUrl;
  document.getElementById('share-qr-img').src = `/api/qr?text=${encodeURIComponent(acc.inviteUrl)}`;
  document.getElementById('share-qr-caption').textContent = `QR Đăng nhập nhanh: @${acc.username} (${acc.role})`;
}

async function createNewAccount() {
  const username = (document.getElementById('new-acc-user').value || '').trim();
  const password = (document.getElementById('new-acc-pass').value || '').trim();
  const role = document.getElementById('new-acc-role').value;

  if (!username || !password) {
    showToast('Vui lòng nhập đầy đủ Tài khoản và Mật khẩu cần cấp.');
    return;
  }

  const res = await fetch('/api/accounts', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ username, password, role })
  });
  const data = await res.json();
  if (!res.ok) {
    showToast(data.message || 'Lỗi khi tạo tài khoản.');
    return;
  }

  document.getElementById('new-acc-user').value = '';
  document.getElementById('new-acc-pass').value = '';
  showToast(data.message || `Đã cấp tài khoản @${username}`);
  await loadAccountsForHost();
}

async function deleteAccount(username) {
  const res = await fetch(`/api/accounts/${encodeURIComponent(username)}`, { method: 'DELETE' });
  const data = await res.json();
  showToast(data.message || `Đã xóa tài khoản @${username}`);
  await loadAccountsForHost();
}

function copyShareUrl() {
  const url = document.getElementById('share-lan-url').value;
  navigator.clipboard?.writeText(url);
  showToast(`Đã copy link phòng máy: ${url}`);
}

function copyInviteUrl() {
  const url = document.getElementById('share-invite-url').value;
  navigator.clipboard?.writeText(url);
  showToast('Đã copy Link Mời đăng nhập 1 chạm!');
}

function copyAccountCredentials(username, password, role) {
  const text = `Link Phòng máy: ${lanBaseUrl}\nTài khoản: ${username}\nMật khẩu: ${password}\nQuyền hạn: ${role}`;
  navigator.clipboard?.writeText(text);
  showToast(`Đã copy thông tin đăng nhập của @${username} để gửi cho bạn bè!`);
}

// --- LOGIN / LOGOUT ---
async function bootstrapDashboard() {
  initTheme();
  const slider = document.getElementById('tile-size');
  const grid = document.getElementById('workstation-grid-container');
  const auto = document.getElementById('auto-size');
  auto.onclick = () => {
    localStorage.removeItem('phongmay-tile');
    auto.setAttribute('aria-pressed', 'true');
    grid.classList.remove('sized');
    grid.style.removeProperty('--tile-size');
    slider.value = grid.classList.contains('single') ? 900 : 320;
  };
  function applySize() {
    auto.setAttribute('aria-pressed', 'false');
    grid.style.setProperty('--tile-size', slider.value + 'px');
    grid.classList.add('sized');
  }
  const savedSize = localStorage.getItem('phongmay-tile');
  if (savedSize) { slider.value = savedSize; applySize(); }
  slider.oninput = applySize;
  slider.onchange = () => localStorage.setItem('phongmay-tile', slider.value);

  // Kiểm tra nếu mở bằng Link Mời 1 chạm (?invite=...)
  const params = new URLSearchParams(window.location.search);
  const inviteToken = params.get('invite');
  if (inviteToken) {
    try {
      const invRes = await fetch('/api/auth/login', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ inviteToken })
      });
      if (invRes.ok) {
        const invData = await invRes.json();
        window.history.replaceState({}, document.title, window.location.pathname);
        isAuthenticated = true;
        applyRolePermissionsToUi(invData);
        showToast(`Đã đăng nhập tự động: @${invData.username} (${invData.role})`);
        startPolling();
        return;
      }
    } catch {
      // Fall through to status check
    }
  }

  try {
    const res = await fetch('/api/auth/status', { cache: 'no-store' });
    const status = await res.json();
    if (status.authenticated) {
      isAuthenticated = true;
      applyRolePermissionsToUi(status);
      startPolling();
    } else {
      document.getElementById('auth-modal').classList.add('open');
      setTimeout(() => document.getElementById('auth-username-input')?.focus(), 80);
    }
  } catch {
    isAuthenticated = true;
    startPolling();
  }
}

function startPolling() {
  fetchOverview();
  if (!pollTimer) {
    pollTimer = setInterval(fetchOverview, 450);
  }
}

async function submitAdminPin() {
  const userEl = document.getElementById('auth-username-input');
  const passEl = document.getElementById('auth-pin-input');
  const errEl = document.getElementById('auth-error-msg');
  const username = (userEl?.value || '').trim() || 'admin';
  const password = (passEl?.value || '').trim();
  errEl.textContent = '';

  if (!password) {
    errEl.textContent = 'Vui lòng nhập mật khẩu được cấp.';
    return;
  }

  try {
    const res = await fetch('/api/auth/login', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ username, password, pin: password })
    });
    const data = await res.json();
    if (!res.ok || !data.ok) {
      errEl.textContent = data.message || 'Tài khoản hoặc mật khẩu không đúng.';
      return;
    }

    isAuthenticated = true;
    if (passEl) passEl.value = '';
    applyRolePermissionsToUi(data);
    document.getElementById('auth-modal').classList.remove('open');
    showToast(data.message || 'Đăng nhập thành công!');
    startPolling();
  } catch {
    errEl.textContent = 'Không thể kết nối tới Server.';
  }
}

async function logoutSession() {
  clearLessonView();
  setScreenBroadcastAccess(false);
  setFileTransferAccess(false);
  setClassroomMonitorAccess(false);
  closeZoomModal();
  await fetch('/api/auth/logout', { method: 'POST' });
  isAuthenticated = false;
  document.getElementById('auth-modal').classList.add('open');
  showToast('Đã đăng xuất khỏi phiên hiện tại.');
}

bootstrapDashboard();
