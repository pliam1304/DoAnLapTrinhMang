const teacherScreenLabel = document.getElementById('cast-label');
const teacherScreenButton = document.getElementById('btn-teacher-screen');
const teacherScreenStatus = document.getElementById('teacher-screen-status');
let teacherScreen = null;

function setScreenBroadcastAccess(isHost) {
  teacherScreenButton.style.display = isHost ? 'inline-flex' : 'none';
  if (!isHost) stopTeacherScreen();
}

function stopTeacherScreen(message = '') {
  const broadcast = teacherScreen;
  if (!broadcast) return;
  teacherScreen = null;
  clearTimeout(broadcast.timer);
  broadcast.socket?.close();
  broadcast.stream?.getTracks().forEach((track) => track.stop());
  broadcast.video.srcObject = null;
  teacherScreenLabel.textContent = 'Chiếu màn hình';
  teacherScreenStatus.textContent = message;
  if (message) showToast(message);
}

async function toggleTeacherScreen() {
  if (teacherScreen) {
    stopTeacherScreen('Đã dừng chiếu màn hình.');
    return;
  }
  if (!navigator.mediaDevices?.getDisplayMedia) {
    showToast('Mở bảng điều khiển qua HTTPS hoặc localhost bằng trình duyệt hỗ trợ chia sẻ màn hình.');
    return;
  }

  const broadcast = { video: document.createElement('video') };
  teacherScreen = broadcast;
  teacherScreenLabel.textContent = 'Dừng chiếu màn hình';
  try {
    const stream = await navigator.mediaDevices.getDisplayMedia({
      video: { frameRate: { ideal: 4, max: 4 } },
      audio: false
    });
    if (teacherScreen !== broadcast) {
      stream.getTracks().forEach((track) => track.stop());
      return;
    }

    broadcast.stream = stream;
    const track = stream.getVideoTracks()[0];
    track.addEventListener('ended', () => {
      if (teacherScreen === broadcast) stopTeacherScreen('Đã dừng chiếu màn hình.');
    }, { once: true });
    broadcast.video.muted = true;
    broadcast.video.srcObject = stream;
    await broadcast.video.play();
    if (teacherScreen !== broadcast) return;

    const socket = new WebSocket(`${location.protocol === 'https:' ? 'wss' : 'ws'}://${location.host}/api/teacher-screen`);
    broadcast.socket = socket;
    const canvas = document.createElement('canvas');
    const painter = canvas.getContext('2d');
    const sendFrame = () => {
      if (teacherScreen !== broadcast || socket.readyState !== WebSocket.OPEN) return;
      const { videoWidth, videoHeight } = broadcast.video;
      if (!videoWidth || !videoHeight) {
        broadcast.timer = setTimeout(sendFrame, 250);
        return;
      }
      const scale = Math.min(1, 960 / videoWidth, 540 / videoHeight);
      canvas.width = Math.max(1, Math.round(videoWidth * scale));
      canvas.height = Math.max(1, Math.round(videoHeight * scale));
      painter.drawImage(broadcast.video, 0, 0, canvas.width, canvas.height);
      canvas.toBlob((jpeg) => {
        if (teacherScreen !== broadcast || socket.readyState !== WebSocket.OPEN) return;
        if (!jpeg || jpeg.size > 512 * 1024) {
          stopTeacherScreen('Không thể mã hóa khung hình trình chiếu.');
          return;
        }
        socket.send(jpeg);
      }, 'image/jpeg', 0.65);
    };
    socket.addEventListener('open', sendFrame);
    socket.addEventListener('message', (event) => {
      if (teacherScreen !== broadcast) return;
      const status = `Dừng chiếu (${event.data} máy Windows)`;
      if (teacherScreenLabel.textContent !== status) {
        teacherScreenLabel.textContent = status;
        teacherScreenStatus.textContent = `Đang chiếu tới ${event.data} máy Windows.`;
      }
      broadcast.timer = setTimeout(sendFrame, 250);
    });
    socket.addEventListener('close', () => {
      if (teacherScreen === broadcast) stopTeacherScreen('Phiên chiếu đã ngắt. Kiểm tra kết nối hoặc phiên chiếu đang chạy.');
    });
  } catch {
    if (teacherScreen === broadcast) stopTeacherScreen('Không thể bắt đầu chiếu màn hình. Kiểm tra quyền chia sẻ của trình duyệt.');
  }
}

window.addEventListener('pagehide', () => stopTeacherScreen());
