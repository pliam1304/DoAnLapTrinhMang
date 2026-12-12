function setFileTransferAccess(canControl) {
  const panel = document.getElementById('classroom-files');
  panel.hidden = !canControl;
  if (!canControl) {
    document.getElementById('classroom-file-form').reset();
    document.getElementById('classroom-file-status').textContent = '';
    document.getElementById('classroom-submissions').open = false;
    document.getElementById('classroom-submission-list').replaceChildren();
  }
}

document.getElementById('classroom-file-form').addEventListener('submit', async (event) => {
  event.preventDefault();
  const form = event.currentTarget;
  const file = document.getElementById('classroom-file-input').files[0];
  const status = document.getElementById('classroom-file-status');
  const button = form.querySelector('button[type=submit]');
  if (!file || file.size > 5 * 1024 * 1024) {
    status.textContent = 'Hãy chọn tệp tối đa 5 MiB.';
    return;
  }

  button.disabled = true;
  status.textContent = 'Đang gửi tệp…';
  try {
    const response = await fetch('/api/files/broadcast', {
      method: 'POST',
      headers: {
        'Content-Type': 'application/octet-stream',
        'X-Classroom-Filename': encodeURIComponent(file.name)
      },
      body: file
    });
    const data = await response.json();
    status.textContent = data.message || 'Không thể gửi tệp.';
    if (response.ok && data.sent > 0) {
      form.reset();
    }
  } catch {
    status.textContent = 'Không thể gửi tệp.';
  } finally {
    button.disabled = false;
  }
});

async function loadClassroomSubmissions() {
  const list = document.getElementById('classroom-submission-list');
  list.replaceChildren();
  try {
    const response = await fetch('/api/files/submissions', { cache: 'no-store' });
    if (!response.ok) {
      throw new Error('Submission list unavailable');
    }

    const files = await response.json();
    if (document.getElementById('classroom-files').hidden) return;
    if (files.length === 0) {
      list.textContent = 'Chưa có bài nộp.';
      return;
    }

    list.replaceChildren(...files.map((file) => {
      const item = document.createElement('li');
      const link = document.createElement('a');
      link.href = '/api/files/submissions/' + encodeURIComponent(file.id);
      link.textContent = file.name;
      item.append(link, ' · ' + new Date(file.receivedAtUtc).toLocaleString('vi-VN'));
      return item;
    }));
  } catch {
    list.textContent = 'Không tải được danh sách bài nộp.';
  }
}

document.getElementById('refresh-classroom-submissions').addEventListener('click', loadClassroomSubmissions);
document.getElementById('classroom-submissions').addEventListener('toggle', (event) => {
  if (event.currentTarget.open) loadClassroomSubmissions();
});
