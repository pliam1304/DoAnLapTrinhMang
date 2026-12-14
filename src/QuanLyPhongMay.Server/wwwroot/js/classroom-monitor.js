const monitorPanel = document.getElementById('classroom-monitor');
const monitorClient = document.getElementById('monitor-workstation');
const monitorMode = document.getElementById('monitor-mode');
const monitorStart = document.getElementById('monitor-start');
const monitorStop = document.getElementById('monitor-stop');
const monitorDownload = document.getElementById('monitor-download');
const monitorDownloadGroup = document.getElementById('monitor-download-group');
const monitorStatus = document.getElementById('monitor-status');
const monitorRows = document.getElementById('monitor-events');
const monitorEmpty = document.getElementById('monitor-empty');
const monitorModeLabels = {
  off: 'Đã tắt', files: 'Thay đổi tệp lớp học', live: 'Hoạt động hiện tại', history: 'Lịch sử ứng dụng'
};
const monitorKindLabels = { status: 'Trạng thái', file: 'Tệp', foreground: 'Ứng dụng đang dùng', idle: 'Sử dụng máy', application: 'Ứng dụng' };
const monitorEventLabels = {
  'awaiting-consent': 'Chờ xác nhận tại máy trạm',
  active: 'Đang theo dõi',
  declined: 'Người dùng từ chối',
  stopped: 'Đã dừng',
  unavailable: 'Không khả dụng',
  'log-error': 'Không thể ghi nhật ký trên máy chủ'
};
const monitorChangeLabels = { created: 'Tạo', changed: 'Sửa', deleted: 'Xóa', renamed: 'Đổi tên' };
let monitorChoices = '';
let monitorPollTimer;
let monitorRead;
let monitorWriting = false;
let monitorWriteMessage = '';
let monitorCanControlClient = false;
let monitorHasLog = false;

function setClassroomMonitorAccess(canControl) {
  monitorPanel.hidden = !canControl;
  if (!canControl) {
    monitorPanel.open = false;
    monitorClient.value = '';
    resetClassroomMonitorPolling();
  }
}

function updateClassroomMonitorWorkstations(workstations) {
  const choices = workstations.filter((ws) => !ws.isSimulated && /windows/i.test(ws.osDescription || ''))
    .map((ws) => [ws.clientId, ws.hostname || ws.clientId, ws.isTcpConnected, ws.ipAddress])
    .sort((a, b) => Number(b[2]) - Number(a[2]) || a[1].localeCompare(b[1], 'vi'));
  const signature = JSON.stringify(choices);
  if (signature === monitorChoices) return;
  monitorChoices = signature;
  const selected = monitorClient.value;
  monitorClient.replaceChildren(new Option('Chọn máy', ''), ...choices.map(([id, hostname, online, ip]) => {
    const label = ip ? `${hostname} · ${ip}` : hostname;
    const option = new Option(online ? label : `${label} (ngoại tuyến)`, id);
    option.dataset.online = String(online);
    return option;
  }));
  monitorClient.value = choices.some(([id]) => id === selected) ? selected : '';
  if (monitorClient.value !== selected) resetClassroomMonitorPolling();
  updateClassroomMonitorControls();
}

function updateClassroomMonitorControls() {
  const online = monitorClient.selectedOptions[0]?.dataset.online === 'true';
  monitorClient.disabled = monitorWriting;
  monitorMode.disabled = monitorStart.disabled = monitorStop.disabled = monitorWriting || !online || !monitorCanControlClient;
  monitorDownloadGroup.hidden = monitorPanel.hidden || !monitorClient.value || !monitorHasLog;
  monitorDownload.href = monitorClient.value
    ? `/api/monitor/${encodeURIComponent(monitorClient.value)}/download`
    : '#';
}

function resetClassroomMonitorPolling() {
  clearTimeout(monitorPollTimer);
  monitorRead?.abort();
  monitorWriteMessage = '';
  monitorCanControlClient = false;
  monitorHasLog = false;
  monitorRows.replaceChildren();
  monitorStatus.textContent = '';
  monitorEmpty.textContent = monitorClient.value ? 'Đang tải nhật ký…' : 'Chọn máy để xem nhật ký.';
  updateClassroomMonitorControls();
  if (monitorPanel.open && !monitorPanel.hidden && monitorClient.value) pollClassroomMonitor();
}

function renderClassroomMonitorEvents(events, shareConfigured) {
  const seen = new Set();
  const rows = [];
  for (const entry of events) {
    const start = Date.parse(entry.start);
    const end = Date.parse(entry.end);
    const isInterval = ['foreground', 'idle', 'application'].includes(entry.kind);
    if (isInterval) {
      const key = JSON.stringify([entry.kind, entry.name, entry.start]);
      if (seen.has(key)) continue;
      seen.add(key);
    }
    const duration = isInterval && Number.isFinite(start) ? Math.max(0, Math.floor(
      ((Number.isFinite(end) ? end : Date.now()) - start) / 1000
    )) : null;
    const name = entry.kind === 'status' ? monitorEventLabels[entry.name]
      : entry.kind === 'idle' ? { idle: 'Không thao tác', active: 'Có thao tác' }[entry.name]
      : entry.name;
    const row = document.createElement('tr');
    for (const value of [
      monitorKindLabels[entry.kind] || entry.kind, name || entry.name,
      Number.isFinite(start) ? new Date(start).toLocaleString('vi-VN') : '—',
      Number.isFinite(end) ? new Date(end).toLocaleString('vi-VN') : '—',
      duration === null ? '—' : `${Math.floor(duration / 60)} phút ${duration % 60} giây`,
      (entry.kind === 'file' ? monitorChangeLabels[entry.detail] : null) || entry.detail || '—'
    ]) {
      row.insertCell().textContent = value;
    }
    if (shareConfigured && entry.kind === 'file' && entry.detail !== 'deleted') {
      const link = document.createElement('a');
      link.href = `/api/monitor/${encodeURIComponent(monitorClient.value)}/file?name=${encodeURIComponent(entry.name)}`;
      link.download = entry.name;
      link.textContent = 'Tải tệp';
      row.lastElementChild.append(' · ', link);
    }
    rows.push(row);
  }
  monitorRows.replaceChildren(...rows);
  monitorEmpty.textContent = rows.length ? '' : 'Chưa có sự kiện.';
}

async function pollClassroomMonitor() {
  const clientId = monitorClient.value;
  const request = new AbortController();
  monitorRead = request;
  try {
    const response = await fetch(`/api/monitor/${encodeURIComponent(clientId)}`, {
      cache: 'no-store', signal: request.signal
    });
    if (!response.ok) throw new Error('Monitoring status unavailable');
    const { mode, events, hasLog, canMonitor, shareConfigured } = await response.json();
    if (request.signal.aborted) return;
    monitorCanControlClient = canMonitor === true;
    monitorHasLog = hasLog === true;
    updateClassroomMonitorControls();
    const statusEvent = events.find((event) => event.kind === 'status');
    const state = statusEvent?.name;
    const detail = mode === 'off' && ['active', 'awaiting-consent'].includes(state)
      ? '' : monitorEventLabels[state];
    const online = monitorClient.selectedOptions[0]?.dataset.online === 'true';
    const availability = !online ? 'Máy ngoại tuyến' : !canMonitor ? 'Cần Agent Windows hỗ trợ giám sát qua mTLS' : '';
    const text = [monitorModeLabels[mode], detail, availability, monitorWriteMessage].filter(Boolean).join(' · ');
    if (monitorStatus.textContent !== text) monitorStatus.textContent = text;
    renderClassroomMonitorEvents(events, shareConfigured);
  } catch {
    if (!request.signal.aborted) {
      monitorCanControlClient = false;
      monitorHasLog = false;
      updateClassroomMonitorControls();
      monitorStatus.textContent = 'Không tải được nhật ký máy trạm.';
    }
  } finally {
    if (!request.signal.aborted && monitorPanel.open && !monitorPanel.hidden && monitorClient.value === clientId) {
      monitorPollTimer = setTimeout(pollClassroomMonitor, 2000);
    }
  }
}

async function setClassroomMonitorMode(mode) {
  const clientId = monitorClient.value;
  if (!clientId || monitorWriting || monitorPanel.hidden || !monitorCanControlClient
    || monitorClient.selectedOptions[0]?.dataset.online !== 'true') return;
  monitorWriting = true;
  clearTimeout(monitorPollTimer);
  monitorRead?.abort();
  updateClassroomMonitorControls();
  monitorStatus.textContent = 'Đang gửi yêu cầu tới máy trạm…';
  let message;
  try {
    const response = await fetch(`/api/monitor/${encodeURIComponent(clientId)}`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ mode })
    });
    const data = await response.json();
    message = data.message || (response.ok ? 'Đã gửi yêu cầu.' : 'Không gửi được yêu cầu.');
  } catch {
    message = 'Không gửi được yêu cầu.';
  } finally {
    monitorWriting = false;
    updateClassroomMonitorControls();
  }
  if (!monitorPanel.hidden && monitorPanel.open && monitorClient.value === clientId) {
    clearTimeout(monitorPollTimer);
    monitorRead?.abort();
    monitorWriteMessage = message;
    monitorStatus.textContent = message;
    pollClassroomMonitor();
  }
}

monitorPanel.addEventListener('toggle', resetClassroomMonitorPolling);
monitorClient.addEventListener('change', resetClassroomMonitorPolling);
monitorStart.addEventListener('click', () => setClassroomMonitorMode(monitorMode.value));
monitorStop.addEventListener('click', () => setClassroomMonitorMode('off'));
document.getElementById('monitor-submissions').addEventListener('click', () => {
  document.getElementById('classroom-submissions').open = true;
});
