---
id: p3a-thiet-ke-trust-tls-fail-closed
title: P3a — Thiết kế trust, TLS và fail-closed
---

# P3a — Thiết kế trust, TLS và fail-closed

Ngày: 11/12/2026
Trạng thái: **DESIGN_DRAFT** — chưa sửa production, chưa cài dependency, chưa chạy OS/LAN/benchmark.

## 0. Phạm vi và kết luận ngắn

P3a là kế hoạch hardening nội bộ cho triển khai LAN khoảng 30 máy. Đây không phải yêu cầu bắt buộc mới của giảng viên và không biến test loopback thành bằng chứng LAN.

Hiện trạng đã đọc từ code:

- `PacketAuthHelper.VerifyTag` trả `true` khi `PHONGMAY_CLUSTER_KEY` rỗng; đây là **fail-open** để chạy sau khi clone, không phù hợp LAN thật.
- UDP `DISCOVER`/`ANNOUNCE` dùng HMAC trên một số trường và timestamp ±120 giây, nhưng không mã hóa, không chứng minh nguồn bằng certificate và Agent lấy địa chỉ UDP gửi đến làm gợi ý Server.
- TCP control/JPEG là `TcpClient`/`TcpListener` + `NetworkStream` plaintext. HMAC handshake xác thực biết shared key nhưng không cung cấp server certificate identity hay confidentiality.
- Server dùng `http://{BindHost}:{HttpPort}`; `BindHost` mặc định `0.0.0.0`. Localhost có thể tự thành Host khi `RequirePinOnLocalhost=false`; cookie/session và tài khoản hiện ở RAM, `UserAccount.Password` đang plaintext, chưa có rate limit login.

Mục tiêu P3a là: ngoài profile dev loopback được khai báo rõ, mọi listener LAN phải fail-closed khi thiếu trust/certificate/key; TLS xác thực peer theo trust anchor + identity, không coi fingerprint pinning tự nó là danh tính.

## 1. Threat model và trust boundary

### Tài sản cần bảo vệ

| Tài sản | Hậu quả khi lộ/sai | Boundary chính |
|---|---|---|
| Lệnh LOCK/ALERT/SHUTDOWN và ACK | Chiếm quyền điều khiển hoặc báo thành công giả | TCP Server–Agent, ledger/attempt |
| JPEG màn hình và metadata máy | Lộ hình ảnh, hostname, địa chỉ | TCP stream |
| `PHONGMAY_CLUSTER_KEY`, CA private key, server/agent private key | Giả mạo peer toàn phòng | Secret store/provisioning |
| Admin PIN, cookie/session, tài khoản | Chiếm Dashboard/RBAC | HTTPS/API |
| `ClientId` và trạng thái workstation | Gán nhầm máy, sai quyết định vận hành | Discovery/handshake/registry |

### Kẻ tấn công trong phạm vi P3a

1. Máy cùng broadcast domain phát UDP giả hoặc TCP giả.
2. Người có thể đọc/chèn traffic LAN nhưng không có private key/CA trust.
3. Agent bị thay binary hoặc mất private key — cần quy trình thu hồi/thay cert, không thể giải quyết chỉ bằng pinning.
4. Người dùng gửi request HTTP không được mã hóa hoặc thử PIN nhiều lần.

Không giả định P3a chống được host OS đã bị chiếm quyền, CA private key bị lộ, hoặc DoS vật lý. DoS phải được đo/ghi nhận riêng, không gọi là đạt vì TLS.

## 2. Boundary mục tiêu

### B0 — Security profile và cấu hình

Thêm profile rõ ràng (tên đề xuất `PHONGMAY_SECURITY_PROFILE`):

- `dev`: chỉ cho bind loopback hoặc manual loopback; có thể dùng transport hiện tại để test; log cảnh báo dễ thấy.
- `lan`: bắt buộc `PHONGMAY_CLUSTER_KEY` không rỗng, HTTPS certificate, TCP TLS certificate/trust và cấu hình identity hợp lệ; thiếu/sai một thành phần thì không start listener LAN.
- Không có profile hợp lệ hoặc profile `lan` nhưng thiếu secret/cert: **fail closed**, không tự rơi về `dev`.

`PHONGMAY_ALLOW_INSECURE_TRANSPORT` (nếu cần trong migration) chỉ hợp lệ khi mọi bind/endpoint đều loopback; không dùng cờ này để tắt validation trên LAN. Config được đọc một lần khi khởi động; thay đổi phải restart có log profile/evidence.

### B1 — UDP discovery là hint, không phải identity cuối

- Bắt buộc HMAC với key không rỗng trong profile `lan`; reject timestamp ngoài cửa sổ và message type/port không hợp lệ.
- Ký `ServerId`, profile, TCP TLS port, HTTPS port, timestamp và nonce discovery. Không ký mỗi display name rồi coi đó là identity.
- Agent không tin UDP source IP hoặc `ServerName` là server identity. Sau discovery, Agent chỉ kết nối nếu TCP TLS chứng thực đúng CA + expected ServerId/SAN; UDP giả vì vậy không đủ để điều hướng Agent vào Server giả.
- ANNOUNCE cũng phải xác thực key; `ClientId` trong handshake phải khớp identity certificate khi mTLS được bật.

### B2 — TCP control và JPEG

- Bọc `NetworkStream` bằng `SslStream` ở cả Server (`ClientSession`) và Agent (`TcpClientAgent`) trước khi đọc/writing packet framing.
- Server certificate có SAN/DNS identity ổn định (ví dụ `phongmay-server.<room>` hoặc URI SAN `phongmay:server:<ServerId>`), EKU Server Authentication.
- Agent validate chain tới CA được provision, validity period, EKU và expected ServerId/SAN. Không dùng `RemoteCertificateValidationCallback => true`.
- Khuyến nghị mTLS cho profile `lan`: Agent certificate EKU Client Authentication, identity `agent:<ClientId>`; Server kiểm ClientId handshake khớp certificate identity. Nếu giai đoạn đầu chưa provision được client cert, giữ HMAC handshake như lớp bổ sung nhưng ghi rõ đó là shared-secret auth, không phải device identity mạnh.
- Giữ `PacketFramer`, `CommandId`, `Attempt`, ledger, retry và backpressure semantics; TLS chỉ là transport boundary, không biến `Sent` thành `Applied` và không hứa exactly-once.

### B3 — Dashboard/API

- Kestrel chỉ expose HTTPS trong profile `lan`; HTTP plaintext chỉ được dùng cho loopback/dev hoặc redirect có chủ ý không mang credential.
- Cookie session phải có `Secure`, `HttpOnly`, `SameSite=Strict`; mọi non-loopback request cần login/PIN, không auto-Host.
- Header `X-QuanLyPhongMay-Admin-Pin` chỉ nhận trên HTTPS, có audit, rate limit và kế hoạch deprecate; không gửi PIN qua HTTP.
- Tách P3a transport khỏi credential migration: thay plaintext `UserAccount.Password` bằng password hash (ASP.NET `PasswordHasher`/PBKDF2), không trả password/invite secret trong response; giới hạn thử sai theo IP/tài khoản và backoff.

## 3. Certificate provisioning và rotation

### Hồ sơ cấp phát đề xuất

- Một private CA cho từng phòng/lab; CA private key chỉ nằm ở máy cấp phát/offline, không commit và không copy vào Agent.
- Mỗi Server có key + certificate riêng; mỗi Agent có key + certificate riêng nếu mTLS. File permissions chỉ owner/service account đọc private key.
- Tên file/config chỉ là ví dụ: `PHONGMAY_CA_CERT`, `PHONGMAY_SERVER_CERT`, `PHONGMAY_SERVER_KEY`, `PHONGMAY_AGENT_CERT`, `PHONGMAY_AGENT_KEY`, `PHONGMAY_EXPECTED_SERVER_ID`. Secret path có thể là OS certificate store; không hard-code PEM vào source.
- Server cert: SAN đúng DNS/IP hoặc URI ServerId, EKU ServerAuth. Agent cert: URI/SAN ClientId, EKU ClientAuth. Certificate fingerprint chỉ là pin/allow-list phụ; fingerprint không thay thế CA chain, SAN/EKU hay mapping ClientId.

### Rotation không làm mất cả phòng

1. Tạo cert mới với CA hiện tại hoặc CA mới đã được provision trước.
2. Trong cửa sổ overlap, trust store chấp nhận CA cũ + mới; không nới hostname/identity validation.
3. Restart từng Server/Agent theo batch nhỏ, kiểm handshake/cert identity và audit; không rotate toàn bộ 30 máy cùng lúc.
4. Sau khi manifest xác nhận toàn bộ peer đã đổi, bỏ CA/cert cũ và restart để kiểm fail-closed.
5. Mất private key hoặc cert bị thu hồi: remove khỏi allow-list/trust store, cấp lại identity mới; không chỉ đổi `ClientId` bằng tay.

Mặc định không dùng certificate tự ký không có CA distribution. Nếu lab buộc dùng self-signed, phải pin/allow-list có identity mapping và quy trình rotation; vẫn không được bypass validation toàn cục.

## 4. Migration/compatibility plan

| Bước | Hành vi | Compatibility/evidence |
|---|---|---|
| M0 — hiện tại | Plain HTTP/TCP + HMAC tùy chọn; chỉ coi là dev/loopback evidence | Giữ nguyên để không phá test cũ; không gọi LAN ready |
| M1 — config + diagnostics | Thêm profile, load cert/trust, validate config trước start; chưa đổi production path | Unit test thiếu/sai config; không fallback âm thầm |
| M2 — TLS opt-in loopback | Bật TLS trên port/profile thử nghiệm; UDP advertise profile + TLS port; old Agent chỉ được dùng dev loopback | Loopback old/new matrix, cert SAN/EKU/rotation |
| M3 — LAN enforcement | `lan` yêu cầu TLS/mTLS + nonempty HMAC key; plaintext TCP/HTTP không bind LAN; legacy peer bị từ chối có log | 1/10/30 peer manifest, rogue discovery, missing cert, reconnect |
| M4 — retire legacy | Sau khi tất cả peer có cert và evidence, bỏ listener plaintext/optional insecure flag | Migration report, rollback window, không rollback bằng cách tắt validation |

Protocol JSON có thể thêm `SecurityProfile`/capability additive trong handshake; không đổi packet type/framing ở phase đầu. Agent cũ chỉ được chạy trong profile dev/loopback; không giả vờ tương thích LAN khi không hiểu TLS/capability.

## 5. Files/callers bị ảnh hưởng khi triển khai

| Khu vực | File/caller | Thay đổi dự kiến |
|---|---|---|
| Config/common | `src/QuanLyPhongMay.Common/Security/QuanLyPhongMayRuntimeConfig.cs`, `PacketAuthHelper.cs` | Profile, required-key policy, cert/trust paths, fail-closed validation; không để `VerifyTag` rỗng key thành LAN success |
| Discovery | `src/QuanLyPhongMay.Server/Discovery/UdpDiscoveryService.cs`, `src/QuanLyPhongMay.Agent/Discovery/UdpDiscoveryAgent.cs`, `DiscoveryModels.cs` | Signed ServerId/profile/ports/nonce; discovery chỉ là hint trước TLS |
| TCP Server | `TcpControlServer.cs`, `ClientSession.cs`, `Program.cs` | TLS listener/`SslStream`, server cert, client cert policy, handshake identity mapping; giữ close/ledger semantics |
| TCP Agent | `TcpClientAgent.cs`, `WorkstationAgentInstance.cs`, `Program.cs` | TLS client validation, expected ServerId, client cert, reconnect/rotation handling |
| HTTP/RBAC | `src/QuanLyPhongMay.Server/Program.cs`, `ServerApiEndpoints.cs`, `AccountManager.cs` | HTTPS Kestrel, Secure cookie, no implicit LAN Host, password hash/rate limit/audit |
| Tests | `tests/QuanLyPhongMay.Tests/*Auth*`, `Tcp*`, new P3a TLS/config suites | Cert fixtures, malformed/expired/mismatch, migration, rotation, fail-closed; không dùng `DangerousAcceptAnyServerCertificate` |

## 6. Test matrix và acceptance

| Case | Expected | Evidence class |
|---|---|---|
| Empty cluster key + LAN profile | Server/Agent refuse start or refuse discovery; explicit error | Unit/config |
| Empty key + dev loopback | Allowed only with warning and loopback assertion | Compatibility |
| Valid CA + valid SAN/EKU | TLS succeeds; handshake identity maps đúng Server/Agent | Integration loopback |
| Unknown CA, expired, not-yet-valid, wrong SAN, wrong EKU | Connection rejected before application side effects | QuanLyPhongMaytive integration |
| Missing client cert / wrong ClientId certificate | mTLS reject; no registry/telemetry command side effect | QuanLyPhongMaytive integration |
| Forged/old UDP DISCOVER or ANNOUNCE | Drop by HMAC/time/profile; never trust source IP alone | UDP harness |
| Plain TCP/HTTP to LAN listener | No plaintext listener or explicit refusal; no credential sent | Socket/API |
| TLS reconnect + old cert during overlap | Old/new policy follows configured overlap; post-retirement old cert fails | Rotation |
| JPEG slow reader + control ACK under TLS | Existing framing/backpressure/timeout invariants remain | TCP integration |
| Retry stale ACK under TLS | `WrongAttempt`/`WrongSession`; registry unchanged | Ledger/integration |
| HTTP cookie/PIN brute attempts | Secure cookie, rate limit/backoff, audit; no password in response/log | API/security |

Acceptance is evidence per case, not a percentage. P3a is complete only when config, cert manifest, phongmaytive tests and rollback/rotation evidence exist for the declared environment. It does not certify Windows OS hooks, LAN throughput or 30-agent performance.

## 7. Professor requirements vs enhancement

TLS/mTLS, certificate rotation, password hashing and fail-closed LAN enforcement are **quality/security enhancements** proposed by the team. The course-required networking functions (UDP discovery, TCP framing/JPEG, control/ACK, dashboard/RBAC) must still be demonstrated separately; do not claim P3a design as proof those functions are production-ready.
