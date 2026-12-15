const fileDestination = document.getElementById('file-destination');
const deliveryResults = document.getElementById('delivery-results');
function showDestination() {
  document.getElementById('destination-hint').textContent = {
    inbox: 'Windows · %LOCALAPPDATA%\\QuanLyPhongMay\\ReceivedFiles',
    z: 'Mỗi máy lưu một bản ở Z:\\. Nếu cả lớp dùng chung một ổ, mọi máy có thể thấy nhiều bản.',
    classroom: 'Dùng thư mục mạng đã cấu hình trên Agent, ví dụ Z:\\host-pc01. Thư mục phải tồn tại và cho phép ghi.'
  }[fileDestination.value];
}
fileDestination.onchange = showDestination;
showDestination();

function setFileTransferAccess(canControl) {
  const panel = document.getElementById('classroom-files');
  panel.hidden = !canControl;
  if (!canControl) {
    document.getElementById('classroom-file-form').reset();
    deliveryResults.replaceChildren();
    showDestination();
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
  const destination = fileDestination.value;
  const label = fileDestination.selectedOptions[0].textContent;
  const input = document.getElementById('classroom-file-input');
  input.disabled = fileDestination.disabled = true;
  deliveryResults.replaceChildren();
  status.textContent = 'Đang gửi và chờ máy trạm xác nhận lưu…';
  try {
    const response = await fetch('/api/files/broadcast' + (destination === 'inbox' ? '' : '/' + destination), {
      method: 'POST',
      headers: {
        'Content-Type': 'application/octet-stream',
        'X-Classroom-Filename': encodeURIComponent(file.name)
      },
      body: file
    });
    if (response.status === 404 || response.status === 405) {
      status.textContent = 'Cần khởi động lại Server phiên bản mới để chọn nơi lưu.';
      return;
    }
    const data = await response.json();
    if (document.getElementById('classroom-files').hidden) return;
    status.textContent = file.name + ' → ' + label + ' · ' + (data.message || 'Không thể gửi tệp.');
    for (const result of data.results || []) {
      const row = document.createElement('li');
      row.textContent = result.client + ' · ' + result.message;
      deliveryResults.append(row);
    }
    if (response.ok && data.sent > 0 && (!data.results || data.sent === data.results.length)) input.value = '';
  } catch {
    status.textContent = 'Không thể gửi tệp.';
  } finally {
    input.disabled = fileDestination.disabled = button.disabled = false;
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
