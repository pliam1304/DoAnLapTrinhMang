---
id: de-xuat-p4-a-capability-os-adapters
title: Đề xuất P4-A — capability và adapter OS
---

# Đề xuất P4-A — capability và adapter OS

Ngày: **11/12/2026**. Đây là đề xuất thiết kế/acceptance; không triển khai hook Windows hay thao tác OS thật.

## Hiện trạng cần giữ rõ

- Capture hiện có capability flag `PHONGMAY_ALLOW_OS_CAPTURE`; `ScreenCaptureService.CaptureJpegFrameAsync` chỉ thử OS capture khi Agent thật, flag bật, không lock/alert/countdown (`src/QuanLyPhongMay.Agent/Capture/ScreenCaptureService.cs:28-60`). Implementation hiện tại chỉ gọi `/usr/sbin/screencapture` trên macOS (`:68-112`); lỗi hoặc nền tảng khác rơi về JPEG desktop mô phỏng.
- Lock/alert/shutdown hiện được điều phối bởi `RemoteControlExecutor` (`src/QuanLyPhongMay.Agent/Control/RemoteControlExecutor.cs:189-217,306-420,428-607`). `CommandDisposition.Applied` nghĩa là state/popup/countdown đã được chấp nhận trong executor, không phải native OS effect đã được quan sát.
- Shutdown mặc định là Safe/Dry-Run; `StartShutdownAsync` chỉ cho phép hiệu ứng thật khi `PHONGMAY_ALLOW_REAL_SHUTDOWN=true` (`RemoteControlExecutor.cs:490-556`, runtime config `QuanLyPhongMayRuntimeConfig.cs:44-45,112-113`).
- Fail-safe unlock là policy state trong Agent (`TcpClientAgent.cs:841-901`), chưa phải bằng chứng Windows input hook đã unlock.

## P4-A đề xuất nhỏ

Tách capability adapter khỏi policy/executor:

1. `ICaptureAdapter`: `Supported`, `TryCaptureAsync`, trả `Applied`/`Failed` cùng mã lỗi an toàn; mock adapter cho unit tests, Windows adapter chỉ được tạo khi OS/capability/session đủ điều kiện.
2. `IInputLockAdapter`: `TryLock`/`TryUnlock`, trả `Applied` chỉ khi API native trả thành công; `Failed` phải giữ lý do phân loại (unsupported, permission, interactive-session, native-error), không ACK thành công giả.
3. `IAlertAdapter`: `Show`/`Dismiss` và event `Displayed`/`Failed`; ACK `ALERT_READ` chỉ sau policy “đã hiển thị” theo contract được chọn, không suy ra từ việc set biến `_activeAlertTitle`.
4. `IShutdownAdapter`: `Schedule`/`Cancel`, luôn nhận `dryRun`; production default giữ dry-run, test adapter không gọi shutdown thật.

`RemoteControlExecutor` vẫn giữ dedup, attempt, fail-safe và ACK sequencing; adapter chỉ báo kết quả side effect. `CommandDisposition.Applied` nên được hiểu là **policy accepted + adapter result Applied**; `Failed` phải là một ACK thất bại có detail đã sanitize. `Duplicate` không gọi adapter lần hai.

## Acceptance và giới hạn

- **Mock/local:** test capability matrix, Applied/Failed mapping, permission/unsupported/error paths, duplicate không lặp side effect, ACK chỉ sau kết quả adapter, và fail-safe unlock policy độc lập với adapter.
- **Windows thật (P4):** máy Windows 10/11 disposable, interactive session rõ, quyền Agent rõ; capture phải là ảnh thật; lock/unlock phải xác minh input bị chặn/mở; alert phải xác minh native UI; shutdown chạy dry-run trước rồi schedule/cancel trên máy có thể khôi phục. Ghi OS/build/session/user/exit code/error class và raw evidence đã loại secret.
- Không gọi `Applied` chỉ vì đã cập nhật snapshot, render overlay JPEG, tạo countdown hay gửi ACK. Không gọi P4 `VERIFIED` từ test loopback/macOS simulator.

## Source/evidence cần nối khi triển khai

`TcpClientAgent.CommandReceiverLoopAsync` (`src/QuanLyPhongMay.Agent/TcpClient/TcpClientAgent.cs:678-757`) là nơi giữ thứ tự nhận lệnh → executor → liveness/ACK; `RemoteControlExecutor` là policy boundary; `ScreenCaptureService` là capture boundary; `docs/05-dinh-huong-phat-trien/11-viec-can-nguoi-dung-ho-tro.md` là môi trường P4/P5. Chỉ thay adapter sau khi có mock evidence; integration Windows là acceptance riêng, không gộp vào unit/full suite.
