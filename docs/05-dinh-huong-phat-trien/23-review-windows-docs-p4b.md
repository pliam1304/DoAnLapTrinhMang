---
id: review-windows-docs-p4b
title: Review độc lập tài liệu Windows/demo và P4-B
---

# Review độc lập tài liệu Windows/demo và P4-B

Ngày: **11/12/2026**
Phạm vi: đối chiếu `docs/04-ban-giao/06-huong-dan-chay-va-test-windows.md`, `07-kich-ban-demo-thuyet-trinh.md` với source hiện tại/P4-A. Không sửa hai tài liệu, không chạy Windows/OS action.

## Kết luận docs 06/07

Không thấy claim nghiêm trọng hoặc lệnh sai cần sửa ngay. Hai tài liệu giữ đúng boundary:

- local `dev` bind `127.0.0.1`, simulator in-process và `--server 127.0.0.1` được gọi rõ là loopback/direct target, không phải UDP discovery;
- `PHONGMAY_DEFAULT_SIMULATED_COUNT`, `PHONGMAY_ALLOW_REAL_SHUTDOWN`, `PHONGMAY_ALLOW_OS_CAPTURE` khớp runtime config (`QuanLyPhongMayRuntimeConfig.cs:45-47,113-115`);
- lệnh solution/project dùng tên `QuanLyPhongMay` hiện hành và CI/.NET SDK 10 tương thích `.slnx`;
- LOCK/UNLOCK/ALERT được mô tả là policy/process state hoặc overlay; tài liệu không gọi chúng là Windows hook/native popup;
- Safe Mode giữ shutdown thật tắt; LAN runbook yêu cầu cert/CA/identity/firewall và không dùng simulator LAN;
- phần Windows thật yêu cầu disposable machine, interactive session, recovery và minh chứng riêng; không biến ACK thành `Applied` OS.

Một điểm cần giữ khi cập nhật sau này: P4-A hiện có `UnsupportedInputLockAdapter`, nên real Agent sẽ failed ACK/không đổi state, còn simulator mới trả `Applied`; docs 06/07 đang nói đúng theo hướng “chưa chứng minh input hook”, không được rút gọn thành “LOCK thành công trên Windows”.

## P4-B review findings

P4-B targeted report22 đã xuất hiện, nhưng review độc lập phát hiện hai contract gap cần implementer xử lý trước khi chấp nhận P4-B:

1. **P1 — failed adapter có thể replay success.** Nhánh adapter failure gọi `Complete(key, record)` mà không lưu terminal failure. Duplicate cùng AlertId sau đó vào `DuplicateCompleted` và `BuildAlertAck(...)` với `Success=true` khi `RequireAck=true` (`RemoteControlExecutor.cs:354-385`). Real Agent unsupported lần đầu trả failed `ALERT_READ`, nhưng retry/duplicate kế tiếp có thể trả successful `ALERT_READ` dù native UI chưa từng hiển thị. Cần giữ terminal failure hoặc từ chối duplicate theo failure; thêm regression first-fail → duplicate.
2. **P2 — no-ACK không nhất quán.** Nhánh unsupported đã kiểm `RequireAck`, nhưng `Conflict` và `CapacityFull` luôn gọi `SendRejectionAsync` (`:387-401`) dù `RequireAck=false`. Nếu `RequireAck` là wire contract cho việc không gửi `ALERT_READ`, cần gate hai nhánh này và thêm test no-ACK cho conflict/capacity. Nếu protocol cố ý luôn báo lỗi, phải sửa report22/docs để không gọi đây là “no-ack path”.

Ngoài hai finding trên, adapter gate vẫn đúng hướng: không native Windows API hiện diện; source dùng state/overlay JPEG và delayed ACK (`RemoteControlExecutor.cs:408-464`), nên chưa claim native alert. P4 vẫn `IMPLEMENTATION_INCOMPLETE + ENV_VALIDATION_PENDING`.

Sau khi implementer cung cấp targeted P4-B result, cần review focused:

1. ACK `ALERT_READ` chỉ sau adapter báo displayed/applied; adapter failure phải failed ACK và không xóa state sai.
2. Duplicate/running/completed và attempt/session ownership không tạo popup/task đọc lần hai.
3. Unsupported/non-interactive Windows capability trả lỗi phân loại, không fallback overlay thành native success.
4. Demo/docs tiếp tục nói rõ simulator/local nếu chưa có Windows native evidence.

## Cập nhật sau P4-B fix và kiểm độc lập

Implementer đã xử lý cả hai finding: adapter failure lưu `FailureDetail` trong terminal dedup record để duplicate vẫn trả failed `ALERT_READ`; các nhánh `Conflict` và `CapacityFull` chỉ gửi rejection khi `RequireAck=true`. Review source/tests xác nhận không có fallback overlay thành native success và không làm mất coverage duplicate/no-ACK.

- Focused Release (executor/watchdog): **55/55 pass, 0 fail, 0 skip**, exit 0.
- Full Release suite: **273/273 pass, 0 fail, 0 skip**, exit 0, khoảng 44 giây.
- P4-B: `VERIFIED_LOCAL` cho contract/adapter evidence; Windows native UI vẫn `IMPLEMENTATION_INCOMPLETE + ENV_VALIDATION_PENDING`.
- Restore và hosted CI chưa verified; các lượt test dùng assets hiện có với `--no-restore`.

## Trạng thái

- Docs 06/07: `REVIEWED — no critical mismatch found`.
- P4-A input lock: giữ `VERIFIED_LOCAL` theo report21, không nâng Windows acceptance.
- P4-B ALERT: `VERIFIED_LOCAL` sau khi xử lý hai finding; report22 `32/32` được bổ sung bằng focused `55/55` và full `273/273` ở trên.
- Không nâng trạng thái thành Windows/LAN/hosted acceptance; native validation, restore và hosted CI vẫn pending.
