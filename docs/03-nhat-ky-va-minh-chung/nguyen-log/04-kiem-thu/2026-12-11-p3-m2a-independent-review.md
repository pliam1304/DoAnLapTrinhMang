# P3 M2a — independent TCP TLS runtime review — 2026-12-11

## Kết luận ngắn

M2a hiện có một đường `SslStream` TCP control/JPEG **opt-in** chạy được trên loopback: mTLS hợp lệ đi qua application Handshake, JPEG và LOCK/ACK; certificate sai CA, sai server identity, thiếu client certificate, sai `ClientId`/URI và TLS handshake timeout không được publish vào registry. Full suite sau lifecycle fix pass 239/239.

Điều này chưa đủ để claim “production/LAN TLS đã bật”: `Server/Program.cs` vẫn tạo `TcpControlServer` chỉ với `cfg.TcpPort` (`Program.cs:29-34`), không truyền `TcpTlsServerOptions`. Vì vậy test hiện tại đi qua constructor fixture riêng, còn startup thật vẫn là plaintext mặc định.

## Baseline và phạm vi

- HEAD quan sát: `8730068` (`docs: save existing work log change`). Workspace có rename/delete và file untracked/staged của các agent khác; không stage, reset, amend hay sửa các file lifecycle Agent.
- Review tập trung `TcpTlsOptions`, `ClientSession`, `TcpControlServer`, caller startup và `TcpTlsLoopbackIntegrationTests`.
- Không chạy HTTPS, Windows/OS hooks, certificate store, LAN/UDP thật, capture thật, shutdown thật hay benchmark.

## Evidence đã chạy

TLS loopback:

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false --filter 'FullyQualifiedName~TcpTlsLoopbackIntegrationTests' --logger 'console;verbosity=minimal'
Passed: 4, Failed: 0, Skipped: 0, Total: 4
```

Các test đã chứng minh:

- mTLS hợp lệ chạy application Handshake, JPEG frame và LOCK/ACK;
- unknown CA và wrong server identity không làm Agent connected/registry publish;
- server đóng session thiếu client certificate trước application Handshake;
- `ClientId` không khớp URI SAN không được đăng ký;
- raw TCP không gửi TLS bị đóng theo handshake timeout.

`dotnet test ... --list-tests` cũng liệt kê đủ 4 test `TcpTlsLoopbackIntegrationTests`, nên nhóm TLS không bị bỏ khỏi discovery.

Full suite sau khi lifecycle owner sửa `TcpConnection`:

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false
Passed: 239, Failed: 0, Skipped: 0, Total: 239, Duration: 35 s
```

Con số 235/2 lỗi ở lượt trước là baseline trước lifecycle fix; không dùng nó làm kết quả hiện tại.

## Findings

### P1 — startup production chưa bật TLS và chưa có profile fail-closed

`TcpControlServer` nhận `TcpTlsServerOptions?` và validate ở constructor (`TcpControlServer.cs:67-131`), nhưng `Server/Program.cs` không tạo/truyền options. Mọi evidence TLS hiện gọi constructor trực tiếp trong test (`TcpTlsLoopbackIntegrationTests.cs:217-249`). Đây là khác biệt giữa “opt-in API có hoạt động” và “server demo/production thực sự bắt buộc TLS”.

Ngoài ra `ClientSession` vẫn xác thực HMAC bằng `QuanLyPhongMayRuntimeConfig.Current.ClusterKey`; empty key là dev mode được phép bởi policy hiện hữu. Không có startup gate nối `SecurityProfile`/cluster-key/certificate vào listener. Nếu báo cáo yêu cầu LAN profile fail-closed, phần này vẫn **chưa đạt**, dù TLS fixture pass.

Next action hữu hạn: map config/profile → load cert/key/CA → construct cả server và Agent TLS options trước khi mở listener; LAN profile phải reject empty key và missing/invalid identity material. Giữ plain loopback dev path explicit.

### P2 — `ExpectedServerIdentity` chưa được validate hình dạng ở startup

`TcpTlsOptionsValidator.ValidateClient` kiểm timeout, `TargetHost`, client certificate và trust anchor (`TcpTlsOptions.cs:37-52`), nhưng không validate `ExpectedServerIdentity` trước khi Agent chạy. Identity sai enum/rỗng sẽ chỉ bị từ chối trong callback `ValidateServerCertificate`, tức fail closed khi connect nhưng không fail fast ở startup. Đây không phải registry/auth bypass, nhưng options-invalid contract chưa hoàn chỉnh và lỗi cấu hình khó chẩn đoán.

Next action: validate kind/value shape cho expected peer identity ở options boundary; thêm test với certificate fixture hợp lệ và expected identity invalid. Không cần mở rộng PKI/revocation.

### P2 — certificate role/EKU của client được kiểm sau TLS callback, chưa có negative integration riêng

Server callback hiện chỉ yêu cầu certificate là `X509Certificate2` và `IsTrustedBy` (`ClientSession.cs:250-259`). Role/EKU, validity và URI mapping được kiểm sau application HMAC, trước `ClientId` assignment và trước `_onHandshake` (`ClientSession.cs:544-579`). Do đó không có side effect registry trong đường sai, và test hiện tại pass; tuy nhiên một peer có chain đúng nhưng EKU Agent sai có thể hoàn tất TLS rồi mới bị đóng. Đây là thứ tự an toàn về auth/side effect nhưng chưa phải fail-fast ở TLS layer.

Next action: thêm integration negative cho wrong client EKU/expired client cert và assert không có registry/telemetry nghiệp vụ. Không coi callback trust-only hiện tại là bằng chứng role enforcement của TLS handshake.

## Demo-safe verified paths

Có thể trình bày trên máy developer bằng test loopback ở trên, với ephemeral CA/server/client cert trong memory và capture simulated. Có thể nói chính xác: “TLS opt-in loopback đã chạy xuyên suốt Handshake → JPEG → LOCK/ACK và các negative auth không publish registry.”

Không nên nói: TLS đã được bật trong `Program`, LAN profile đã fail-closed, UDP discovery đã quảng bá TLS capability, certificate store/rotation/revocation đã kiểm chứng, hoặc Windows/OS command/capture thật đã chạy.

## Handoff

Không có production mutation, test mutation hay commit trong lượt này. Report này là independent review; full-suite evidence là workspace dirty baseline và chỉ chứng minh build/test local, không thay thế kiểm thử Windows/LAN trước báo cáo.
