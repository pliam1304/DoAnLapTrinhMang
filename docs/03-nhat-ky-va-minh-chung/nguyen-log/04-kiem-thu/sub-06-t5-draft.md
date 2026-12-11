# SUB-06 / P2d2 T5 retry endpoint draft

> **Historical executor draft.** Trạng thái `IMPLEMENTED_UNREVIEWED` phản ánh thời điểm 10/12/2026; không phải trạng thái hiện tại. Review/acceptance local sau đó nằm ở [2026-12-11-review-p2d2-final.md](2026-12-11-review-p2d2-final.md).

Ngày: 10/12/2026
Executor: Codex subagent GPT-5.6 Luna
Trạng thái: **IMPLEMENTED_UNREVIEWED**

## Phạm vi

Draft thêm `POST /api/control/retry` nhận duy nhất `{ clientId, commandId }`; không nhận payload tùy ý.
Endpoint dùng auth group hiện có và `CanControl` (Host/CoAdmin), Viewer nhận 403, thiếu ID nhận 400.
`TcpControlServer.RetryCommandAsync` resolve current session, lấy descriptor immutable, reconstruct payload
JSON với attempt kế tiếp, rồi gọi `RetryReservationCoordinator` đúng một lần. SHUTDOWN/CANCEL không có
descriptor retry; fingerprint/actor/payload gốc lấy từ descriptor, horizon/max attempts do F2 policy giữ.

Outcome được trả rõ trong JSON: Reserved (khi frame ghi thành công), CoalescedPending, CachedFinal,
DeniedKind/Horizon/Attempts, MissingDescriptor, SessionUnavailable, CapacityFull hoặc WriteFailed.
Denied không ghi socket. Write/cancellation false finalize registration bằng `WriteFailed`; không rollback
hay tuyên bố exactly-once sau khi socket có thể đã nhận byte. Actor + command/attempt/outcome được ghi
telemetry `RETRY`/`ACK-WRITE`.

## Kiểm tra

- `dotnet build src/Nega.Server/Nega.Server.csproj --no-restore`: 0 warning, 0 error.
- `RetryEndpointTests`: **2/2 pass** qua `TcpControlServer` + Agent loopback seam; LOCK retry gửi lại
  đúng command ID với attempt 1, missing session không tạo frame.

## Giới hạn / cần review

HTTP host/auth matrix chưa chạy trong draft này; chưa full suite để tránh chạy đồng thời với parent.
Chưa benchmark/Windows/OS thật/LAN/capture. Endpoint chưa được bật production rollout độc lập và cần
review tổng T4/T6/T7/F2 trước khi nghiệm thu.
