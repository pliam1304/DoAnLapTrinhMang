// Keep selections by id when a later snapshot arrives.
const lessonElement = id => document.getElementById('classroom-' + id);
let classroomLesson, classroomAssignment, classroomRead;
const lessonTime = value => new Date(value).toLocaleString('vi-VN');
function lessonNode(tag, text, cls = '') {
  const node = document.createElement(tag);
  node.className = cls;
  node.textContent = text;
  return node;
}
function lessonButton(text, action, cls = 'btn btn-secondary btn-sm') {
  const button = lessonNode('button', text, cls);
  button.type = 'button';
  button.onclick = action;
  return button;
}
function lessonLink(text, path) {
  const link = lessonNode('a', text, 'btn btn-secondary btn-sm');
  link.href = '/api/lessons/' + path;
  return link;
}
function classroomForm(title, fields) {
  const dialog = lessonNode('dialog', '', 'lesson-dialog');
  const form = lessonNode('form', '');
  form.method = 'dialog';
  form.append(lessonNode('h3', title));
  for (const [name, label, type = 'text'] of fields) {
    const wrapper = lessonNode('label', label);
    const input = document.createElement('input');
    input.name = name;
    input.type = type;
    input.required = type !== 'file';
    if (type === 'datetime-local') {
      const due = new Date(Date.now() + 45 * 60000);
      input.value = new Date(due.getTime() - due.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
    }
    if (type === 'text') input.maxLength = 160;
    if (type === 'number') { input.min = 1; input.max = 10080; input.value = 10; }
    wrapper.append(input);
    form.append(wrapper);
  }
  const save = lessonNode('button', 'Xác nhận', 'btn btn-primary');
  save.value = 'ok';
  form.append(save, lessonButton('Hủy', () => dialog.close()));
  dialog.append(form);
  document.body.append(dialog);
  return new Promise(resolve => {
    dialog.onclose = () => {
      resolve(dialog.returnValue === 'ok' ? Object.fromEntries(new FormData(form)) : null);
      dialog.remove();
    };
    dialog.showModal();
  });
}
async function classroomAction(action, body) {
  if (!currentUser.canControl) return;
  try {
    const response = await fetch('/api/lessons/' + action, {
      method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body)
    });
    const result = await response.json().catch(() => ({}));
    if (!response.ok) throw new Error(result.message || 'Không thể cập nhật lớp học.');
    if (action === 'create' || action === 'delete') classroomLesson = null;
    if (action === 'assign') classroomAssignment = null;
    await classroomRefresh();
    showToast(result.message);
  } catch (error) { showToast(error.message); }
}
async function classroomOpenLesson() {
  const values = await classroomForm('Tạo buổi học', [['title', 'Tên buổi học']]);
  if (values) await classroomAction('create', values);
}
function classroomCloseLesson() {
  if (classroomLesson && confirm('Đóng buổi học “' + classroomLesson.title + '” và dừng nhận bài?'))
    classroomAction('close', { lessonId: classroomLesson.id });
}
function classroomDeleteLesson() {
  if (!classroomLesson) return;
  const count = classroomLesson.assignments.reduce((n, a) => n + a.progress.filter(p => p.fileName).length, 0);
  if (confirm('Xóa vĩnh viễn buổi “' + classroomLesson.title + '”, toàn bộ đề và ' + count + ' tệp bài nộp?'))
    classroomAction('delete', { lessonId: classroomLesson.id });
}
async function classroomOpenAssignment() {
  const lessonId = classroomLesson.id;
  const v = await classroomForm('Thêm bài tập', [
    ['title', 'Tên bài tập'], ['deadline', 'Hạn nộp theo giờ trên máy này', 'datetime-local'],
    ['prompt', 'Tệp đề (tùy chọn, tối đa 5 MiB)', 'file']
  ]);
  if (!v) return;
  const body = { lessonId, title: v.title, deadline: new Date(v.deadline).toISOString() };
  if (v.prompt.name) {
    if (v.prompt.size > 5 * 1024 * 1024) return showToast('Tệp đề vượt 5 MiB.');
    body.name = v.prompt.name;
    const reader = new FileReader();
    reader.onerror = () => showToast('Không đọc được tệp đề.');
    reader.onload = () => classroomAction('assign', { ...body, data: reader.result.split(',')[1] });
    reader.readAsDataURL(v.prompt);
  } else await classroomAction('assign', body);
}
async function extendLesson(assignmentId, clientId) {
  const v = await classroomForm('Gia hạn · ' + (clientId || 'Cả lớp'), [['minutes', 'Số phút thêm', 'number']]);
  if (v) await classroomAction('extend', { assignmentId, clientId, minutes: Number(v.minutes) });
}
function clearLessonView() {
  classroomRead?.abort();
  classroomLesson = classroomAssignment = null;
  renderClassroom({ lessons: [], machines: [] });
  if (currentView === 'classroom') switchView('grid');
}
async function classroomRefresh() {
  if (currentView !== 'classroom' || !isAuthenticated) return;
  classroomRead?.abort();
  const read = classroomRead = new AbortController();
  try {
    const response = await fetch('/api/lessons', { cache: 'no-store', signal: read.signal });
    if (!response.ok) throw Error();
    const state = await response.json();
    if (!read.signal.aborted) renderClassroom(state);
  } catch {
    if (!read.signal.aborted) lessonElement('session-label').textContent = 'Không tải được lớp học. Đang thử lại…';
  }
}
function renderClassroom(state) {
  const teacher = currentUser.canControl;
  const selectLesson = l => { classroomLesson = l; classroomAssignment = null; renderClassroom(state); };
  const l = classroomLesson = state.lessons.find(x => x.id === classroomLesson?.id) || state.lessons[0];
  const open = l && !l.closed;
  const assignments = l?.assignments || [];
  const a = classroomAssignment = assignments.find(x => x.id === classroomAssignment?.id) || assignments[0];
  const help = teacher ? l?.help || [] : [];
  const machines = new Map(state.machines.map(m => [m.clientId.toLowerCase(), m]));
  for (const p of [...(a?.progress || []), ...help]) {
    if (!machines.has(p.clientId.toLowerCase())) machines.set(p.clientId.toLowerCase(), { clientId: p.clientId });
  }
  document.querySelectorAll('[data-classroom-control]').forEach(x => x.hidden = !teacher);
  const controls = document.querySelectorAll('.classroom-actions button');
  controls[0].disabled = state.lessons.some(x => !x.closed);
  controls[1].disabled = !open;
  controls[2].disabled = !l;
  document.querySelector('#view-classroom button[data-classroom-control]').disabled = !open;
  lessonElement('session-label').textContent = l ? l.title + (open ? ' · Đang mở' : ' · Đã đóng') : 'Chưa có buổi học';
  document.getElementById('badge-classroom-count').textContent = help.length;
  const stats = [[state.machines.filter(m => m.online).length, 'Máy trực tuyến'],
    [assignments.length, 'Bài tập'], [a?.progress.filter(p => p.submittedAt).length || 0, 'Máy đã nộp bài đang chọn']];
  lessonElement('stats').replaceChildren(...stats.map(([n, label]) => {
    const box = lessonNode('div', '');
    box.append(lessonNode('b', n), lessonNode('span', label));
    return box;
  }));
  lessonElement('history').replaceChildren(...state.lessons.map(item => lessonButton(
    item.title + (item.closed ? ' · Đã đóng' : ' · Đang mở'), () => selectLesson(item))));
  const list = lessonElement('assignments');
  list.replaceChildren();
  if (!assignments.length) list.textContent = 'Chưa có bài tập.';
  for (const item of assignments) {
    const button = lessonButton('', () => { classroomAssignment = item; renderClassroom(state); },
      'assignment-row' + (a === item ? ' selected' : ''));
    button.append(lessonNode('b', item.title), lessonNode('span', lessonTime(item.deadline)));
    list.append(button);
  }
  const queue = lessonElement('help-queue');
  queue.replaceChildren();
  lessonElement('queue-count').textContent = teacher ? help.length : '—';
  if (!help.length) queue.textContent = teacher ? 'Chưa có yêu cầu.' : 'Chỉ dành cho giảng viên.';
  for (const h of help) {
    const row = lessonNode('div', '', 'help-row');
    row.append(lessonNode('b', h.clientId), lessonNode('span', lessonTime(h.raisedAt) +
      (machines.get(h.clientId.toLowerCase())?.online ? '' : ' · Ngoại tuyến')),
      lessonButton(h.accepted ? 'Hoàn tất' : 'Tiếp nhận', () =>
        classroomAction(h.accepted ? 'complete' : 'accept', { lessonId: l.id, clientId: h.clientId })));
    queue.append(row);
  }
  const caption = lessonElement('progress-caption');
  caption.textContent = a ? a.title + ' · ' + lessonTime(a.deadline) : 'Chưa chọn bài tập';
  const tools = lessonElement('tools');
  tools.replaceChildren();
  if (teacher && a) {
    if (open) tools.append(lessonButton('Gia hạn cả lớp', () => extendLesson(a.id)));
    if (a.promptName) tools.append(lessonLink('Tải đề', a.id + '/file'));
    if (a.progress.some(p => p.fileName)) tools.append(lessonLink('Tải ZIP', a.id + '/zip'));
  }
  const tbody = lessonElement('progress-body');
  tbody.replaceChildren();
  if (!machines.size) {
    const cell = tbody.insertRow().insertCell();
    cell.colSpan = 7;
    cell.textContent = 'Chưa có máy trạm kết nối.';
  }
  for (const [key, m] of machines) {
    const clientId = m.clientId;
    const p = a?.progress.find(p => p.clientId.toLowerCase() === key);
    const row = tbody.insertRow();
    const station = row.insertCell();
    station.append(lessonNode('b', m.hostname || clientId), lessonNode('small', clientId));
    const progress = row.insertCell();
    const deadline = p?.deadline || a?.deadline;
    progress.textContent = !a ? '—' : p?.reopened ? 'Đã mở lại' : p?.submittedAt ? (teacher && !p.fileName ? 'Đã xóa tệp' : 'Đã nộp') :
      !open || Date.parse(deadline) <= Date.now() ? 'Đã đóng' : 'Chưa nộp';
    if (deadline) progress.append(lessonNode('small', lessonTime(deadline)));
    row.insertCell().textContent = p?.received ? 'Đã nhận' : a?.promptName ? 'Chưa nhận' : '—';
    const submission = row.insertCell();
    submission.textContent = p?.submittedAt ? lessonTime(p.submittedAt) : '—';
    if (teacher && p?.fileName) submission.append(lessonLink('Tải bài', a.id + '/file?clientId=' + encodeURIComponent(clientId)));
    row.insertCell().textContent = m.online ? 'Trực tuyến' : 'Ngoại tuyến';
    const d = m.diagnostics;
    row.insertCell().textContent = teacher && d ? [
      'v' + d.version, d.admin ? 'Admin' : 'Quyền thường', d.interactive ? 'Có desktop' : 'Thiếu desktop',
      d.folderReady ? 'Z sẵn sàng' : 'Kiểm tra Z', d.viewerReady ? 'Có trình chiếu' : 'Kiểm tra trình chiếu'
    ].join(' · ') : '—';
    const actions = row.insertCell();
    if (!teacher || !a) continue;
    const target = { assignmentId: a.id, clientId };
    if (open) {
      actions.append(lessonButton('Gia hạn', () => extendLesson(a.id, clientId)));
      if (p?.submittedAt && !p.reopened) actions.append(lessonButton('Mở lại', () => classroomAction('reopen', target)));
    }
    if (p?.fileName) actions.append(lessonButton('Xóa bài', () => {
      if (confirm('Xóa tệp ' + p.fileName + ' của ' + clientId + ' trong bài ' + a.title + '?'))
        classroomAction('remove', target);
    }));
  }
}
setInterval(() => { if (currentView === 'classroom' && !document.hidden) classroomRefresh(); }, 3000);
