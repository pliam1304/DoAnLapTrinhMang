---
id: review-p4a-release-final
title: Review P4-A input lock và Release cuối
---

# Review P4-A input lock và Release cuối

Ngày: **11/12/2026**
Phạm vi: review độc lập report20/diff adapter–executor–ACK, targeted P4/watchdog và một full Release cuối. Không chạy OS/LAN thật, không commit.

## Findings

`InputLockAdapter` là capability seam, không phải Windows implementation:

- `SimulatedInputLockAdapter` trả `Applied` nhưng không chạm host input.
- `UnsupportedInputLockAdapter` trả `unsupported-real-input-lock`; real Agent không được báo success giả.
- `RemoteControlExecutor.ExecuteLockCommandAsync` gọi adapter trước callback/state commit; adapter fail hoàn tất dedup record, gửi failed ACK và giữ state (`RemoteControlExecutor.cs:234-266`).
- ACK thành công chỉ được dựng sau adapter `Applied`; dedup duplicate không gọi adapter lần hai (test `InputLockDuplicateDoesNotInvokeAdapterTwice`).
- Fail-safe unlock chỉ hạ snapshot khi `TriggerFailSafeUnlockIfDisconnected().Applied`; lỗi/unsupported không tự biến state thành unlocked (`TcpClientAgent.cs:236-245,897-907`).

Không thấy bypass trong ACK/state ordering. Test-only lifecycle collection/seams của report17 không làm mất coverage replacement-wait hoặc stale-clock/session-age; chúng chỉ loại scheduler/socket timing nondeterminism.

Giới hạn: chưa có Windows native adapter, permission/session error mapping, native alert/capture/shutdown. P4 vẫn chưa là OS acceptance.

## Evidence

Independent focused command:

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-build --no-restore --configuration Release --nologo -m:1 -p:UseSharedCompilation=false --filter 'FullyQualifiedName~RemoteControlExecutorTests|FullyQualifiedName~TcpClientAgentWatchdogTests' --logger 'console;verbosity=minimal'
```

Kết quả: **52/52 pass, 0 fail, 0 skip, 37 s**.

Final full Release (một lượt sau focused review):

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-build --no-restore --configuration Release --nologo -m:1 -p:UseSharedCompilation=false
```

Kết quả: **270/270 pass, 0 fail, 0 skip, exit 0, 42 s**.

## Trạng thái bàn giao

- P4-A input-lock seam: `VERIFIED_LOCAL` trong scope simulated/unsupported adapter + executor/ACK tests.
- P4 Windows thật: `IMPLEMENTATION_INCOMPLETE` + `ENV_VALIDATION_PENDING`; chưa có native hook/interactive-session evidence.
- P6 local Release: **270/270** trên workspace hiện tại, nhưng dùng `--no-restore`; restore sạch và hosted CI chưa verified.
- Không quy các thay đổi production/security khác trong workspace thành “test-only”; report17 chỉ mô tả lifecycle test changes của lượt trước.
