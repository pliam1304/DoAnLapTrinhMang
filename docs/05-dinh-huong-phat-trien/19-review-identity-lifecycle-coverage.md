---
id: review-identity-lifecycle-coverage
title: Review độc lập guard identity và lifecycle test coverage
---

# Review độc lập guard identity và lifecycle test coverage

Ngày: **11/12/2026**
Phạm vi: đọc diff guard identity của P3-A, diff test-only lifecycle fix và evidence Release. Không sửa production executor, không chạy OS/LAN và không chạy lại full suite trong lượt này.

## Guard identity — kết luận

Guard trong `SecurityStartupLoader.LoadAgent` là thay đổi đúng scope và fail-closed:

- Server hiện dựng expected peer identity canonical `urn:phongmay:agent:{ClientId}` (`SecurityStartupLoader.cs:54-60`).
- Agent từ chối `AgentIdentityType` khác `uri` hoặc custom identity khác canonical trước khi load CA/certificate (`SecurityStartupLoader.cs:86-107`).
- Test dùng certificate paths không tồn tại để chứng minh custom/wrong-kind bị từ chối vì contract identity, không rơi muộn sang lỗi CA; default empty identity vẫn đi tiếp tới CA load (`SecurityStartupLoaderTests.cs:97-166`).
- Guard không mở rộng mapping tùy ý và giữ đường future rõ ràng: nếu cần custom identity phải thêm manifest được provision/kiểm thử riêng.

Không thấy lỗi logic trong diff hiện tại. `AgentIdentityType` có default non-null trong runtime config (`QuanLyPhongMayRuntimeConfig.cs:31`); không có bằng chứng cần thêm null branch trong scope này.

## Lifecycle test-only fix — coverage review

Diff lifecycle chỉ chạm test synchronization/fixtures và thêm collection definition; không chạm `TcpControlServer`, `ClientSession` hoặc `TcpClientAgent` production.

### Replacement wait

`ServerStop_DuringReplacementWait_CompletesWithoutHanging` giữ nguyên barrier `entered`, callback replacement wait bất tận và assertion `StopServerAsync` đóng phiên. Collection serialization chỉ loại scheduler contention giữa hai lớp network lifecycle; không tăng timeout và không bỏ assertion. Coverage vẫn bắt lỗi nếu server stop không cancel/chờ replacement task.

### Stale clock vs session age

`StaleAgentClock_NewSessionStillGetsItsOwnInboundGrace` vẫn tạo Agent trước, chờ clock cũ, rồi chạy phiên mới. Fixture chuyển thành stale 8s/liveness 5s (session grace 10s) để có headroom full-suite; old global-clock implementation vẫn đã quá hạn trước phiên mới. `WatchdogBeforeDecisionForTest` giữ decision đầu tiên sau handshake để setup deterministic; `ReconnectDelayForTest` chặn retry socket và `ConnectionAttemptsForTest == 1` bắt abort/reconnect. Vì vậy test không mất phân biệt giữa global stale clock và active-session age; chỉ bỏ assertion volatile `IsConnected` không ổn định trong cleanup.

### Evidence

Report 17 ghi:

- targeted pair: **2/2 pass**;
- full Release sau fix: **268/268 pass, 0 fail, 0 skip, 43 s**;
- baseline trước fix: **264/266**, hai lỗi lifecycle/watchdog.

Đây là local Release evidence dùng `--no-restore`; restore hơn 90s trước đó đã treo/cancel và hosted CI chưa chạy. Không nâng thành CI/production/LAN acceptance.

## Trạng thái và khuyến nghị

- P3 identity guard: `VERIFIED_LOCAL` trong startup-contract/test scope; certificate/LAN provisioning vẫn ngoài scope.
- Lifecycle test fix: `VERIFIED_LOCAL` với 268/268 Release local; production runtime chưa được sửa trong lượt này.
- Workspace còn production/security changes của agent khác (`SecurityStartupLoader.cs` và test tương ứng); report này không gọi toàn repo là test-only.
