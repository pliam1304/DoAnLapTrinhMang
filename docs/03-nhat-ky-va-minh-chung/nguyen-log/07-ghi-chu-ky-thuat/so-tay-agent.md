---
title: Sổ tay bàn giao và kinh nghiệm cho agent
---

# Sổ tay agent — Nega / Cao Khôi Nguyên

Đây là điểm đọc đầu mỗi lượt làm việc, lưu kiến thức đã kiểm chứng và trạng thái tiếp nối; không thay thế code hoặc log test. Cập nhật ngắn gọn sau mỗi task, không chép toàn bộ hội thoại, không lưu credentials.

## Quy trình

1. Đọc `git status`, branch/HEAD, hướng dẫn AGENTS nếu có và task hiện hành trong `docs/05-dinh-huong-phat-trien/04-theo-doi-trien-khai.md`.
2. Đọc tài liệu hiện có liên quan, tìm caller trước sửa; dùng skill ponytail khi có: thay đổi nhỏ nhất giải quyết đủ vấn đề, có test cho lỗi thật.
3. Không đụng thay đổi người khác; stage rõ file/hunk. Build/test và kiểm diff trước commit. Giữ Git identity máy local.
4. Ghi task, lý do, file/symbol, test thực chạy, commit và việc còn lại. Khi bất đồng với tài liệu cũ, ghi hiệu chỉnh có căn cứ, không nhận định quá mức.

## Kiến thức đã kiểm chứng ngày 06/12/2026

- `TcpClientAgent.UpdateDiscoveredServer` chỉ đổi đích lần kết nối sau, không ngắt phiên hiện tại.
- JPEG và ACK/PONG cùng chiều Agent → Server dùng chung write lock. Lệnh Server → Agent thuộc chiều TCP khác.
- CLI `--simulate 30` chạy các Agent dùng socket thật; không tương đương 30 máy thật.
- `ClientSession` có callback ngắt chỉ ClientId; phiên cũ có thể xóa phiên mới. P1a phải xử lý cả registry và dictionary session, không chỉ dispose.
- Task `WhenAny` cần thu hồi task còn lại, đóng socket khi kết thúc; kiểm tra cả phiên chưa handshake.
- ACK hiện không chứng minh OS đã thực hiện. Capture Windows, input lock và alert thật chưa hoàn thiện.
- Báo cáo WB-01 có hiệu chỉnh trong `02-danh-gia-va-ke-hoach-phat-trien.md`; đọc cùng nhau.
- Dùng KiB/Mbps nhất quán, không biến estimate thành benchmark. Máy local đang chạy nhiều ứng dụng.

### Sau P1a (WB-02, commit `2b2fdf8`)

- `ClientSession.Close()` là điểm đóng socket duy nhất, idempotent bằng `Interlocked`; `Shutdown(Both)` trước `TcpClient.Close()` để đánh thức read đang chờ.
- `RunSessionAsync` cancel token liên kết rồi `await Task.WhenAll(readTask, pingTask)` — exception của hai vòng lặp được quan sát, không còn task bỏ rơi.
- Danh tính phiên = **instance** `ClientSession`, không phải `ClientId`. `TcpControlServer._sessionGate` bọc đồng thời đổi `_sessions` và `UpsertFromTcpHandshake`; `OnSessionClosed` chỉ xóa/đánh dấu ngắt khi `ReferenceEquals` với phiên hiện hành.
- `_runningSessions` theo dõi cả kết nối chưa handshake, cần cho đường dừng server.
- Dừng server đóng phiên theo **hai** đường: cancel `stoppingToken` (mọi phiên) và `Close()` tường minh. Vì vậy test dừng server không phân biệt được hai đường này.
- Test loopback phải bind `IPAddress.Loopback`; `TcpControlServer` có tham số `bindAddress` (mặc định `Any`) để không mở cổng ra LAN khi test. Fixture dùng `tcpPort: 0` + `BoundPort`, không probe-rồi-đóng.
- **Danh tính phiên bất biến:** `ClientSession` từ chối và đóng phiên khi có handshake thứ hai (cùng hoặc khác `ClientId`). Không được gán lại `ClientId`, vì `OnSessionClosed` chỉ gỡ được một ID.
- Quan sát chưa rõ nguyên nhân: sau khi `cp` hoàn nguyên file, `dotnet test` có lần báo fail đúng như mutation vừa gỡ; build `--no-incremental` rồi chạy lại thì hết. **Giả thuyết** là MSBuild dùng lại binary cũ, chưa có log compiler/timestamp chứng minh — cứ build lại không tăng dần trước khi kết luận.
- Handshake gate, ACK theo phiên và deadline handshake **chưa** làm (P1b).
- Chưa chạy build website Docusaurus/MDX (`website/` đọc `../docs`).


## Trạng thái bàn giao

- WB-01: khảo sát xong, Codex kiểm chứng những điểm chính và viết kế hoạch.
- WB-02 / P0 + P1a: đã qua review vòng 1 (Codex kết luận **chưa đóng**, nêu R1/R2/R3) và đã sửa trong WB-02R; hiện **chờ review vòng 2**. Branch `codex/nguyen-network-hardening`; commit `2b2fdf8` (code + test vòng 1), `0aba3c5` (docs vòng 1), `9da59bd` (sửa R1/R2 + test). Test 41/41 pass trên loopback macOS; chưa chạy Windows, chưa chạy 30 phiên, chưa build website.
- Việc tiếp theo (chưa làm): P1b — handshake gate, ACK ràng buộc phiên, deadline handshake, giới hạn phiên chưa xác thực. Chỉ bắt đầu sau khi P1a được duyệt.
- Thay đổi có sẵn cần giữ: nhật ký `01-tien-trinh/nhat-ky-lam-viec.md`, `docs/index.md`, thư mục tài liệu hướng phát triển và `.workbuddy-ai/memory/2026-12-06.md`. Kiểm tra lại status vì danh sách có thể đổi.

## Mẫu ghi sau mỗi lượt

`Task / ngày / branch + base SHA → vấn đề → thay đổi → lệnh test + kết quả → commit → bài học đã chứng minh → việc tiếp theo hoặc điều chưa kiểm chứng`.

## Review WB-02 — cần nhớ

Codex đã tái hiện handshake lần hai đổi ClientId để lại identity TCP-connected sau khi socket đóng (38 pass, 1 regression mới fail). Danh tính phiên phải bất biến; callback theo instance chưa đủ nếu ClientId có thể đổi. Xem báo cáo `04-kiem-thu/2026-12-06-review-wb-02.md`; test đỏ đang chờ WB-02R sửa. Chưa đóng P1a.

**Đã xử lý trong WB-02R:** handshake lặp (cùng/khác ID) bị từ chối và đóng phiên; test đỏ của Codex nay xanh; thêm 2 regression; fixture chuyển sang `tcpPort: 0` + `BoundPort`. Toàn bộ 41/41 pass. P1a **vẫn chờ review**, không tự đóng.

## WB-02R đã review

Codex chạy độc lập tại `b1a73d5`: 41/41 pass, exit 0. Chấp nhận P0/P1a trong phạm vi loopback macOS. Danh tính không đổi sau handshake; fixture bind port 0 trực tiếp. WB-03 sẽ xử lý handshake gate/ACK đúng ClientId, chưa có command ledger hoặc deadline handshake. Không dùng kết quả này để tuyên bố sẵn sàng 30 máy thật.
