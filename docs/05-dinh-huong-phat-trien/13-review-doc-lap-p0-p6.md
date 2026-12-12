---
id: review-doc-lap-p0-p6
title: Review độc lập P0–P6 sau commit 50ada5d
---

# Review độc lập P0–P6

Ngày review: **11/12/2026**
Baseline đọc: HEAD `50ada5d` (`feat: harden LAN security and complete network roadmap`).
Phạm vi: đối chiếu claim trong tracker/handoff/report với source, test và evidence hiện có. Review này không coi tiêu đề commit hoặc báo cáo của executor là nghiệm thu. Không chạy thao tác Windows, shutdown thật, LAN hai host, benchmark hay GitHub Actions.

## Kết luận điều hành

Commit `50ada5d` có thay đổi thực chất: typed certificate identity, startup profile `dev|lan`, TCP mTLS loopback, HTTPS wiring, password hashing/backoff, UDP metadata/HMAC và test cohort loopback. Tuy nhiên **P0–P6 chưa hoàn tất** nếu “hoàn tất” nghĩa là các chức năng mạng/OS phải được chứng minh trên môi trường đích.

| Phase | Kết luận độc lập | Nhãn phù hợp | Không được suy ra |
|---|---|---|---|
| P0 | Hồ sơ, baseline và quy ước review đã có | `VERIFIED` (documentation scope) | Không phải runtime acceptance |
| P1 | Vòng đời/identity TCP có regression và review local trước đó | `VERIFIED_LOCAL` | Không phải LAN/Windows |
| P2 | Retry/ACK/heartbeat/reconnect và T5 có evidence loopback; HEAD mới có thêm regression offline | `VERIFIED_LOCAL` | Không exactly-once, throughput hay production |
| P3 | Runtime TLS/HTTPS đã nối và negative tests loopback; provisioning/rotation/revocation và LAN chưa có | `IMPLEMENTED_REVIEWED_LOCAL` | Không phải LAN production-ready |
| P4 | Source chưa đủ Windows input hook/native alert/capture; validation máy đích cũng chưa có | `IMPLEMENTATION_INCOMPLETE` + `ENV_VALIDATION_PENDING` | JPEG mô phỏng/ACK state không chứng minh OS effect |
| P5 | 1/10/30 Agent cùng host loopback pass | `VERIFIED_LOCAL` | Không phải 1/10/30 máy LAN, UDP two-host hay benchmark |
| P6 | Có README/CI draft/docs; chưa có hosted run, Release pass hoặc docs audit đóng | `IMPLEMENTED_UNREVIEWED` | Không tuyên bố CI/build bàn giao hoàn tất |

## Findings theo phase

### P0 — hồ sơ và baseline

Đã có tracker/handoff phân biệt `VERIFIED`, `VERIFIED_LOCAL`, `IMPLEMENTED_UNREVIEWED` và `BLOCKED_ENV` tại [06-trang-thai-ban-giao-hien-tai.md](06-trang-thai-ban-giao-hien-tai.md). Báo cáo readiness cũng ghi rõ simulator có thể preseed loopback và không thay thế UDP discovery hai host.

Khoảng trống còn lại là tính nhất quán: commit message nói “complete network roadmap”, trong khi tracker vẫn ghi P4/P5/P6 chưa đạt và báo cáo P3/P4/P5 nêu giới hạn. Cần đổi wording ở nơi nào dùng “complete” thành “implemented/local evidence”, hoặc bổ sung acceptance thật trước khi dùng claim hoàn tất.

**Acceptance P0:** mọi báo cáo cấp cao phải trỏ cùng một snapshot commit/evidence; mỗi phase có nhãn và giới hạn; không có câu biến test loopback thành LAN/Windows acceptance.

### P1 — TCP session/identity

Các regression lifecycle, handshake gate, ClientId/session và cleanup được ghi trong tracker; `ClientSession` hiện có TLS gate khi options được truyền (`src/QuanLyPhongMay.Server/TcpServer/ClientSession.cs:168-190`). Đây là nền tốt cho P1/P2 local.

Không có evidence độc lập trong review này cho NIC/firewall/Windows socket behavior. Vì vậy giữ `VERIFIED_LOCAL`, không nâng thành “đã nghiệm thu phòng máy”.

**Acceptance còn thiếu:** một runbook loopback sạch trên HEAD hiện tại, sau đó một smoke test hai host khi P3 material đã provision; lưu OS/SDK/port/exit code.

### P2 — lệnh chịu lỗi/retry

T5/T6/T7 và reservation primitive có evidence loopback trong tracker; report mới có cached retry offline. Đây là phần đã được review kỹ nhất, nhưng scope vẫn là local. Pending ledger/ACK là protocol state, không phải bằng chứng agent đã áp dụng lệnh trên OS thật.

**Gaps:** chưa chứng minh exactly-once qua crash/restart; chưa chứng minh mọi interleaving/socket transaction; chưa có WAN/LAN loss/slow-reader soak. Không đặt thêm claim từ số `222/222`, `265/265` hoặc cohort test.

**Acceptance:** giữ test regression hiện có; bổ sung evidence crash/restart hoặc ghi rõ ngoài scope; khi chạy LAN, kiểm ACK theo từng ClientId, reconnect và slow reader bằng log raw.

### P3 — trust, TLS, credential và discovery

Đã có cơ sở runtime thật:

- `SecurityStartupLoader.LoadServer` validate profile trước host; LAN load CA/server identity và tạo mTLS options (`src/QuanLyPhongMay.Common/Security/SecurityStartupLoader.cs:40-64`).
- Server LAN bind HTTPS, còn dev bind URL loopback (`src/QuanLyPhongMay.Server/Program.cs:7-21`); TCP server nhận TLS options (`src/QuanLyPhongMay.Server/Program.cs:41-48`).
- Agent LAN load certificate/expected identity trước start; simulator bị từ chối trong profile LAN (`src/QuanLyPhongMay.Agent/Program.cs:42-52,66-80`).
- Discovery LAN có `TlsPort`/profile trong HMAC-covered fields (`src/QuanLyPhongMay.Server/Discovery/UdpDiscoveryService.cs:162-182`) và Agent reject profile/port sai (`src/QuanLyPhongMay.Agent/Discovery/UdpDiscoveryAgent.cs:153-174`).
- Password được lưu dưới `PasswordHash`, PBKDF2/hash verify và backoff theo username+source (`src/QuanLyPhongMay.Server/State/AccountManager.cs:7-15,33-39,102-150`). Cookie LAN có `Secure`, `HttpOnly`, `SameSite=Strict` (`src/QuanLyPhongMay.Server/Bridge/ServerApiEndpoints.cs:152-159`).

Evidence P3 là test certificate ephemeral/loopback, không phải certificate provisioning production. Các gap cụ thể:

1. Không có rotation, overlap, revocation, OS certificate store/ACL hoặc rollback. Certificate objects sống theo process; đổi material cần restart.
2. Custom Agent identity có thể được cấu hình ở Agent nhưng Server mặc định map `urn:phongmay:agent:{ClientId}`; report M2b đã ghi đây là contract gap. Cần reject sớm hoặc manifest mapping rõ ràng, không để fail muộn như một “cấu hình hợp lệ”.
3. UDP HMAC là discovery hint; identity cuối vẫn là TLS/application handshake. Chưa có dedicated two-host broadcast evidence.
4. Endpoint `/api/accounts` trả `InviteToken` và `inviteUrl` cho Host (`ServerApiEndpoints.cs:471-483`); đây là chức năng chia sẻ có chủ ý nhưng phải được ghi là bearer secret, `no-store`/redaction và threat model cần kiểm lại. Không gọi password hash là đã giải quyết toàn bộ credential lifecycle.

**Acceptance P3:** profile LAN thiếu key/CA/cert/identity phải fail trước listener; valid mTLS phải register đúng ClientId; wrong CA/EKU/identity/missing cert phải không register; HTTPS cookie/auth matrix pass; hai host cùng LAN phải discover và connect; có manifest provisioning/rotation/rollback và quyết định rõ invite-token exposure.

### P4 — chức năng Windows/OS thật

P4 **chưa triển khai đủ và chưa nghiệm thu**. Capture source chỉ gọi `/usr/sbin/screencapture` trên macOS khi cờ cho phép; nền tảng khác trả `null` rồi rơi xuống desktop JPEG mô phỏng (`src/QuanLyPhongMay.Agent/Capture/ScreenCaptureService.cs:41-65,68-73`). Điều này không chứng minh capture Windows.

`RemoteControlExecutor` giữ lock/alert/shutdown state trong process và có dry-run guard (`src/QuanLyPhongMay.Agent/Control/RemoteControlExecutor.cs:490-525`), nhưng alert chỉ chờ delay rồi ACK (`:363-407`), không tạo native Windows popup. Lock state không phải input hook; shutdown gọi `shutdown.exe` và nuốt lỗi/quyền (`:521-525,601-604,881-896`). Vì vậy ACK TCP không được trình bày như tác động OS thành công.

**Acceptance P4:** Windows 10/11 test machine riêng, interactive session/quyền rõ; capture frame phải là ảnh thật; lock/unlock phải chặn và mở input, có local unlock/watchdog; alert ACK chỉ sau native UI hiển thị; shutdown dry-run trước, sau đó schedule/cancel trên máy disposable; mọi kết quả ghi `Applied`/`Failed`, kể cả lỗi quyền.

### P5 — LAN/cohort/benchmark

Report `2026-12-11-p5-loopback-cohort.md` chỉ chứng minh test 1/10/30 Agent tới cùng TCP server trên macOS loopback, 3/3 pass và full suite 265/265. Đây là regression/cohort test hữu ích nhưng **không phải benchmark**: không CPU/RSS/NIC, không UDP broadcast NIC, không máy vật lý, không soak.

**Acceptance P5:** server và Agent ở host/VM riêng cùng broadcast domain; chạy 1→10→30; xác minh UDP DISCOVER/ANNOUNCE, TLS, JPEG freshness/grid, lock/ACK từng client, reconnect và slow reader; ghi p50/p95/max, CPU/RSS/NIC, OS/SDK/NIC/resolution/FPS, hash build, duration và raw logs đã loại secret. Chỉ sau đó mới gọi P5 `VERIFIED_LAN`.

### P6 — CI, Release và bàn giao

CI workflow đã tạo tại `.github/workflows/ci.yml:1-23`, dùng SDK `10.0.x`, restore/build/test Release. Đây là cấu hình hợp lý trên giấy; chưa có hosted run evidence trong repo/review. README cũng chỉ nói LAN/Windows/30 máy chưa được test local (`README.md:28`).

P6 còn thiếu: Release build/test xanh toàn bộ trên HEAD sạch, GitHub Actions run ID/log, docs/link audit sau rename, kiểm `.env`/firewall/local-vs-LAN, và chứng minh workflow không phụ thuộc artifact `bin/obj` cũ. Sau P4-A review, full Release local đạt **270/270 pass, 0 fail, 0 skip, 42 s**; xem [report 21](21-review-p4a-release-final.md). Đây vẫn là local evidence trên assets đã có, không phải restore sạch/hosted CI pass. Không ghi Debug/full test lịch sử thành CI pass.

**Acceptance P6:** chạy từng lệnh Release một tiến trình, lưu exit code/test count/elapsed; workflow hosted xanh trên push/PR; `git diff --check` sạch; link/docs audit không còn số liệu cũ không gắn nhãn; bàn giao chốt phase và limitation theo bảng này.

## Thứ tự việc ưu tiên

1. **P6-A — xác minh Release/CI**: chạy local Release có timeout/log, kiểm workflow trên hosted runner; nếu không có quyền push thì ghi manual action và để `IMPLEMENTED_UNREVIEWED`.
2. **P3-A — chốt contract identity/provisioning**: reject custom identity không có mapping hoặc thêm manifest; viết rotation/rollback và invite-token policy.
3. **P4-A — adapter Windows an toàn**: capability/error seam + mock tests trước; chỉ integration trên máy test riêng, không P/Invoke tác động OS trên máy phát triển.
4. **P5-A — runbook LAN hai host**: chuẩn bị manifest, port/firewall, metrics và raw-log schema; chỉ chạy khi người dùng cung cấp máy/quyền/thời gian.
5. **P6-B — docs consistency**: rà các con số test/port/profile và sửa claim “complete”; cập nhật tracker sau từng acceptance, không gộp evidence lịch sử.

## Blocker môi trường người dùng

Để đóng P4/P5 cần người dùng cung cấp hoặc xác nhận: máy/VM Windows disposable, quyền Agent/session tương tác, hai host cùng LAN/broadcast domain, NIC/topology/firewall và cổng UDP/TCP/HTTPS, số Agent 1→10→30, resolution/FPS/quality, dữ liệu tài khoản/certificate manifest, thời lượng soak và cách dừng an toàn. Thiếu các điều kiện này phải giữ `BLOCKED_ENV`, không đổi thành pass vì code đã compile.

## Nguồn đối chiếu

- [Tracker triển khai](04-theo-doi-trien-khai.md)
- [Trạng thái bàn giao](06-trang-thai-ban-giao-hien-tai.md)
- [Hướng dẫn bảo mật local/LAN](10-huong-dan-cau-hinh-bao-mat-local-lan.md)
- [P4 OS readiness review](../03-nhat-ky-va-minh-chung/nguyen-log/04-kiem-thu/2026-12-11-p4-os-readiness-review.md)
- [P5 loopback cohort](../03-nhat-ky-va-minh-chung/nguyen-log/04-kiem-thu/2026-12-11-p5-loopback-cohort.md)
