---
title: Kế Hoạch & Kết Quả Kiểm Thử
---

# Kế Hoạch & Kết Quả Kiểm Thử (Testing Log)

Không gian theo dõi quá trình kiểm thử của cá nhân, bao gồm:
1. **Kiểm thử tự động (`Unit Test / Integration Test`)** với `dotnet test tests/Nega.Tests/Nega.Tests.csproj`.
2. **Kiểm thử chức năng & mạng thực tế (`Manual LAN / Multi-Machine / UI Test`)** đối chiếu các chức năng `F01`–`F08`.

> Với mỗi đợt test lớn (như test đa máy trên LAN thật hoặc regression test trước khi nộp bài), có thể tách thành tệp riêng theo mẫu [`_templates/mau-phien-test.md`](../_templates/mau-phien-test.md).

---

## 1. Lịch Sử Các Đợt Kiểm Thử

> **Kết quả:** `Pass` · `Fail` · `Partial`

| Mã Đợt Test | Ngày | Loại Test | Phạm Vi Kiểm Tra | Tổng / Đạt / Lỗi | Kết Quả | Môi Trường / Commit | Ghi Chú |
|---|---|---|---|---|---|---|---|
| `TEST-01` | | Unit / LAN / UI | | | | | |

---

## 2. Checklist Kịch Bản Kiểm Thử Theo Phân Hệ Nega

### 2.1. Mạng & Giao Thức (`UDP Discovery` & `TCP Streaming`)
- [ ] `F01` — Server phát `DISCOVER` qua UDP `:9999`, Agent tự động nhận diện được IP Server qua Subnet Broadcast và kết nối TCP `:8888`.
- [ ] `F01` — Khi Agent mất kết nối TCP (rút mạng / tắt Server rồi bật lại), Agent tự động retry và kết nối lại thành công.
- [ ] `F02` — Chuyển đổi chế độ `grid` (`480x270`, `45%`, `3 FPS`) và `zoom` (`960x540`, `75%`, `10 FPS`) hoạt động mượt, không lỗi `HTTP 404` frame đầu.
- [ ] `F07` — Chạy cụm giả lập nhiều Agent đồng thời không gây nghẽn, không văng ngoại lệ `NetworkStream` khi ghi song song.

### 2.2. Điều Khiển, Phân Quyền & An Toàn
- [ ] `F03` — Gửi lệnh `LOCK` / `UNLOCK` nhận đủ `ACK`; kiểm tra cơ chế Fail-Safe tự mở khóa sau 30 giây mất kết nối.
- [ ] `F04` — Gửi thông báo khẩn (`ALERT`) hiển thị đúng và ghi nhận `ALERT_READ`, không làm treo vòng lặp `PingPong`.
- [ ] `F05` — Kiểm tra chế độ `DryRun` (`NEGA_ALLOW_REAL_SHUTDOWN=false`) đếm ngược và hủy tắt máy (`CANCEL_SHUTDOWN`) an toàn.
- [ ] `F06` — Đăng nhập theo 3 vai trò (`Host` / `CoAdmin` / `Viewer`), tạo tài khoản/Invite Token, sinh QR SVG và thu hồi phiên.

### 2.3. Kiểm Thử Tự Động & Build
- [ ] `dotnet build` không có lỗi biên dịch.
- [ ] `dotnet test tests/Nega.Tests/Nega.Tests.csproj --verbosity normal` đạt `100%` pass.
- [ ] Kiểm tra build tài liệu Docusaurus (`cd website && npm run build`) nếu có sửa file trong `docs/`.
