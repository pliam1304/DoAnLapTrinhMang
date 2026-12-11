# P3 M2b — startup security wiring

Ngày: 11/12/2026
Trạng thái: **IMPLEMENTED_UNREVIEWED**

## Đã nối vào startup

- `QuanLyPhongMayRuntimeConfig` đọc profile/certificate paths/typed identities/TLS timeout từ environment hoặc `.env`:
  - `PHONGMAY_SECURITY_PROFILE=dev|lan`
  - `PHONGMAY_BIND_HOST`
  - `PHONGMAY_CLUSTER_KEY`
  - `PHONGMAY_CA_CERTIFICATE_PATH`
  - `PHONGMAY_SERVER_CERTIFICATE_PATH`, `PHONGMAY_SERVER_PRIVATE_KEY_PATH`
  - `PHONGMAY_SERVER_IDENTITY_TYPE`, `PHONGMAY_SERVER_IDENTITY`
  - `PHONGMAY_AGENT_CERTIFICATE_PATH`, `PHONGMAY_AGENT_PRIVATE_KEY_PATH`
  - `PHONGMAY_AGENT_IDENTITY_TYPE`, `PHONGMAY_AGENT_IDENTITY`
  - `PHONGMAY_EXPECTED_SERVER_IDENTITY_TYPE`, `PHONGMAY_EXPECTED_SERVER_IDENTITY`
  - `PHONGMAY_TLS_HANDSHAKE_TIMEOUT_MS`
- `SecurityStartupLoader` validate profile, bind address, paths, PEM identity, CA chain, typed identity và timeout trước host/listener.
- `dev` mặc định bind `127.0.0.1`, plaintext compatibility, simulator được phép.
- `lan` thiếu/sai key, cert, key, CA hoặc identity sẽ throw trước listener; không fallback `dev` và không log secret/certificate content.
- Server Program:
  - TCP bind đúng `security.BindAddress`, truyền `TcpTlsServerOptions`.
  - LAN dùng Kestrel HTTPS với server certificate; không gọi `UseUrls(http://...)`.
  - LAN disable simulator có chủ đích vì simulator không được share Agent identity.
- Agent Program/`WorkstationAgentInstance`:
  - load client cert + expected server identity từ config, không lấy identity từ UDP source hint;
  - simulator bị từ chối khi profile LAN, yêu cầu mỗi Agent có identity provision riêng.

## Evidence

Startup loader + HTTPS host:

```text
--filter FullyQualifiedName~SecurityStartupLoaderTests
Passed: 7/7, Failed: 0, Skipped: 0
```

Đã kiểm dev loopback, profile/bind invalid, LAN thiếu key/cert/identity, path không đọc được và Kestrel HTTPS loopback thật bằng cert ephemeral + CA custom validation.

M2a TLS/compatibility sau wiring:

```text
--filter "FullyQualifiedName~TcpTlsLoopbackIntegrationTests|FullyQualifiedName~TcpClientAgentServerIntegrationTests"
Passed: 9/9, Failed: 0, Skipped: 0
```

Các test chỉ dùng loopback/temporary certificate, không OS trust store, không cert/private key thật, không LAN/benchmark.

## Còn lại / migration

- Không sửa `.env.example` trong working tree dirty. Khi triển khai thật, provision CA/server/agent PEM ngoài repo, cấp quyền file theo service account và đặt các biến trên trước start.
- Profile `lan` hiện yêu cầu server cert + agent cert riêng và mTLS TCP; simulator bị tắt để không vi phạm identity mapping.
- UDP discovery vẫn là hint và chưa quảng bá profile/TLS port/capability; Agent TLS expected identity mới là trust boundary cuối.
- Chưa đổi password hashing/rate limit/session cookie policy ngoài phạm vi M2b; dashboard HTTPS transport đã có, nhưng credential hardening còn P3.
- Chưa chứng minh Windows OS hooks, LAN30, rotation/revocation hay production readiness.

Full suite do reviewer chạy cuối sau handoff; chưa chạy full trong lượt này. Không stage/commit/reset và không đụng unrelated rename/index changes.
