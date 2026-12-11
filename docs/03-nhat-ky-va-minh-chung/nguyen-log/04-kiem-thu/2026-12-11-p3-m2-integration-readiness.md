# P3 M2 TLS integration readiness — independent review — 2026-12-11

## Baseline và boundary

- HEAD review: `8730068`; workspace dirty với rename/delete lớn `Nega` → `QuanLyPhongMay`, cùng các file M1 và regression untracked từ agent khác. Không stage, commit, reset hoặc sửa runtime/CertificateLoader trong lượt này.
- Review độc lập `RetryAckFailedOfflineRegressionTests`, `SecurityProfile` sau DNS-loopback fix, và mapping triển khai M2 từ runtime hiện hữu. Không chạy TLS runtime, OS, LAN, certificate store hay benchmark.
- `CertificateLoader` hiện đã có `CertificateIdentityKind`, typed SAN matching, `ValidateLocalIdentity` và `ValidatePeerCertificate` trong tree (`src/QuanLyPhongMay.Common/Security/CertificateLoader.cs:14-21,59-82,225-260`). Đây là trạng thái code quan sát được; targeted evidence của lượt trước chưa được gộp thành bằng chứng TLS handshake.

## Kết luận

AckFailed regression là đường test đúng và không thấy lỗi logic mới: test tạo retry attempt 1, ACK `success=false`, kiểm `AckFailed`, đóng peer, rồi retry offline nhận `200/CachedFinal` mà attempt, ledger và write count không đổi. Security profile hiện kiểm literal IPv4/IPv6 và chỉ chấp nhận `localhost` khi mọi kết quả DNS là loopback. Blocker chính vẫn là M1/M2 chưa được nối vào runtime; hiện HTTP/TCP production vẫn plaintext và không có startup gate.

## Evidence regression hiện có

`tests/QuanLyPhongMay.Tests/RetryAckFailedOfflineRegressionTests.cs:74-137` kiểm đủ:

1. unauthenticated `401`, Viewer `403`;
2. LOCK đầu tiên, expiry rồi retry `Reserved attempt:1`;
3. ACK hợp lệ theo command/client/attempt nhưng `success:false`, detail được lưu thành `AckFailed`;
4. disconnect peer;
5. retry offline trả `CachedFinal`, `kind:AckFailed`, attempt vẫn `1`, `ledger.Count == 0`, `WriteOverride` không chạy.

Theo report của implementer, targeted AckFailed đã pass **1/1**. Đây là evidence loopback HTTP/TCP của regression, không phải evidence TLS/LAN.

`SecurityProfile.cs:91-118` hiện resolve `localhost` và yêu cầu mọi địa chỉ là loopback; `::1` đi qua `IPAddress.IsLoopback`. Security targeted trước đó pass **5/5**; full suite cuối của luồng trước pass **229/229**, nhưng các con số này không tự chứng minh TLS integration.

## Blockers runtime hiện tại

### P1 — Không có startup gate hoặc security options trong runtime config

`QuanLyPhongMayRuntimeConfig` hiện chỉ có `ClusterKey`, bind/port và các cờ OS; không có profile, CA path, identity cert/key path hoặc expected peer identities. `Server/Program.cs:7-10,30-34` đọc config rồi mở `http://{BindHost}:{HttpPort}` và đăng ký `TcpControlServer` chỉ với `cfg.TcpPort`. Không có caller production của `SecurityProfileValidator`/`CertificateLoader`.

M2 phải load một immutable security options object trước `builder.Build()`/host start:

- `dev`: chỉ loopback, plaintext tùy policy demo;
- `lan`: cluster key khác rỗng, local identity load + `ValidateLocalIdentity`, CA load, expected Server/Agent identities hợp lệ; bất kỳ lỗi nào throw/log rõ ràng và không mở listener;
- không có profile hợp lệ thì không âm thầm rơi về `dev`.

### P1 — Server session đang khóa vào `NetworkStream`

`TcpControlServer.ExecuteAsync` tạo `TcpListener`, accept `TcpClient`, rồi tạo `ClientSession` (`src/QuanLyPhongMay.Server/TcpServer/TcpControlServer.cs:138-185`). `ClientSession.RunSessionAsync` lấy `_tcpClient.GetStream()` và chạy `ReceiveLoopAsync` + `PingLoopAsync` (`ClientSession.cs:154-173`); `SendPacketAsync` cũng giữ `NetworkStream?` (`ClientSession.cs:289-331`).

M2 cần đổi đúng ownership boundary sang `Stream`:

1. accept TCP và tạo base `NetworkStream`;
2. tạo `SslStream(baseStream, leaveInnerStreamOpen:false, validation callback)`;
3. `AuthenticateAsServerAsync` trước khi bắt đầu `ReceiveLoopAsync`/`PingLoopAsync`;
4. chỉ sau TLS thành công mới nhận application Handshake/HMAC và gọi `RegisterClientSessionAsync`;
5. mọi PacketFramer/lock/ACK/retry/JPEG tiếp tục dùng cùng `Stream`, không đổi framing.

TLS stream phải được dispose sau khi read/ping tasks đã dừng và trước khi session ownership hoàn tất. `Close()` vẫn cần abort socket để đánh thức I/O; `DisposeAsync()` hiện chỉ gọi `Close()` (`ClientSession.cs:645-649`), nên không đủ làm ownership cho `SslStream` nếu không bổ sung bước dispose sau `WhenAll`.

### P1 — Agent chưa có TLS handshake hoặc expected server identity

`TcpClientAgent.ConnectionLifecycleLoopAsync` connect TCP với timeout 4 giây (`TcpClientAgent.cs:254-276`), tạo `TcpConnection`; constructor lập tức lấy `NetworkStream` (`TcpClientAgent.cs:903-915`). `RunConnectionAsync` gửi application Handshake ngay (`TcpClientAgent.cs:377-405`) rồi mới JPEG và receiver/sender loops.

M2 cần:

- giữ connect timeout 4 giây và thêm TLS-auth timeout dùng linked token của `ct` + connection lifetime;
- `TcpConnection` nhận `Stream` (NetworkStream hoặc SslStream) sau khi `AuthenticateAsClientAsync` thành công;
- `targetEndpoint` phải đi kèm expected server `CertificateIdentity` (DNS/IP/URI), không dùng IP discovery làm certificate identity;
- không publish `_activeConnection`/`_isConnected`, không gửi application Handshake/JPEG, trước TLS + peer validation;
- TLS fail phải `Abort`, await sender/receiver nếu đã khởi động, dispose stream/CTS/lock rồi reconnect theo backoff hiện tại.

### P1 — mTLS identity không thể hoàn tất chỉ trong certificate callback

Server callback có thể kiểm chain/CA, validity, EKU và yêu cầu client certificate, nhưng chưa biết `ClientId` application payload trước TLS. Sau TLS, `ClientSession` cần giữ peer certificate identity và sau application Handshake kiểm mapping `ClientId ↔ certificate SAN/URI` trước `RegisterClientSessionAsync`. Không đăng ký registry, không tạo pending command và không ghi telemetry nghiệp vụ nếu mapping sai.

Client side dùng `ValidatePeerCertificate` với expected server identity và `IsTrustedBy`; server side dùng peer validation cho Agent certificate. `RemoteCertificateValidationCallback => true` không được dùng. `CertificateLoader` không tự làm callback/runtime gate; caller phải kết hợp validation result + chain result.

### P2 — Dispose hiện tại cố ý trì hoãn resource cleanup, cần chốt điểm an toàn

`TcpConnection.Abort` cancel `Lifetime` và đóng `TcpClient` nhưng không dispose CTS, stream hay `WriteLock` (`TcpClientAgent.cs:937-960`), vì callback cũ có thể còn giữ reference. Đây là lựa chọn hợp lý cho abort tức thời, nhưng M2 phải thêm một `Dispose`/`DisposeAsync` sau khi `RunConnectionAsync` đã await sender/receiver (`TcpClientAgent.cs:442-460`) và trước lần reconnect kế tiếp. Server cũng phải dispose `SslStream` sau `WhenAll` trong `ClientSession.RunSessionAsync`, không dispose token/lock khi callback còn chạy.

## Lát triển khai M2 tối thiểu, chạy được loopback

1. **Options/startup:** thêm options immutable từ env/fixture, validate profile trước host/listener; dev loopback giữ plain path cho test cũ, TLS opt-in được tạo bằng cert fixture.
2. **Server TCP:** inject server identity/trust options vào `TcpControlServer` → `ClientSession`; authenticate `SslStream` trong handshake deadline; giữ app HMAC/PacketFramer sau TLS; dispose sau task join.
3. **Agent TCP:** inject client identity + expected server identity vào `TcpClientAgent`; authenticate client `SslStream` sau TCP connect và trước app Handshake; không publish active trước TLS; cleanup sau task join.
4. **HTTP dashboard:** trong profile TLS, thay `UseUrls(http://...)` bằng Kestrel HTTPS listener có server cert; dev loopback test vẫn có explicit plain mode. Không để profile `lan` vô tình mở HTTP plaintext.
5. **Discovery:** UDP chỉ quảng bá endpoint/profile/capability; Agent vẫn phải xác thực server bằng TLS identity, không tin source IP/ServerName làm identity. Đây là additive protocol change sau khi loopback TCP TLS chạy.

## Acceptance tests M2 cần có

- valid CA + server SAN/EKU + client SAN/EKU: TLS loopback thành công, application Handshake/ACK/JPEG vẫn chạy;
- unknown CA, expired/not-yet-valid, wrong SAN kind/value, wrong EKU: fail trước registry/command side effect;
- mTLS missing client cert và ClientId không khớp peer SAN: fail, session không đăng ký;
- TLS handshake cancellation/timeout và server stop: socket/stream/tasks được dọn, agent reconnect không giữ handle cũ;
- retry/ledger/attempt và write-lock invariants giữ nguyên trên `SslStream`;
- profile `lan` thiếu key/cert/identity: startup fail-closed; profile `dev` bind non-loopback hoặc `localhost` resolve non-loopback: reject.

## Full-suite evidence sau handoff

Lượt full đầu tiên trên tree sau handoff lộ lỗi fixture của test `CertificateIdentityRegressionTests.UriIdentityUsesConservativeOrdinalComparison`: helper luôn phát ServerAuth nhưng test gọi `CertificateRole.Agent`. Đây là lỗi test, không phải production; fixture đã được sửa để nhận `CertificateRole` và targeted test riêng pass **1/1**.

Lượt full xác nhận cuối, sau fixture fix:

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false
Passed: 233/233, Failed: 0, Skipped: 0, khoảng 34 s
```

Không có thay đổi production/runtime trong quá trình xử lý lỗi này. Test file mới `tests/QuanLyPhongMay.Tests/CertificateIdentityRegressionTests.cs` hiện kiểm typed DNS/IP/URI, peer không yêu cầu private key, malformed SAN và invalid role.

Không cần thêm test TLS trong lượt này vì chưa có runtime M2 stream/config seam; test mới chỉ có giá trị sau khi M2 integration tồn tại.

## Limitations

- Chưa chạy TLS runtime, Kestrel HTTPS, mTLS, OS certificate store, LAN/UDP discovery hoặc Windows hooks.
- Full suite cuối pass trên dirty rename baseline, không phải clean commit; không có TLS runtime evidence.
- Không stage/commit/reset và không sửa retry/CertificateLoader/runtime trong review này.
