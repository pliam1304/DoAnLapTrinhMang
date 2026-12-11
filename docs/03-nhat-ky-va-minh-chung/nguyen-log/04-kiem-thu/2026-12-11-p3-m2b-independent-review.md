# P3 M2b — independent startup runtime review — 2026-12-11

## Kết luận

M2b startup wiring hiện compile và targeted/full suite pass trên loopback. Loader không silent-fallback profile lạ/LAN thiếu material; Server `Program` load security trước khi tạo host, dev bind loopback/plaintext, LAN bind TLS TCP + HTTPS và tắt simulator; Agent nạp TLS options trước khi start instance. Tôi bổ sung guard để profile `dev` không nhận `--server` non-loopback bằng plaintext.

Full suite sau thay đổi:

```text
Passed: 254, Failed: 0, Skipped: 0, Total: 254, Duration: 35 s
```

Đây là evidence local/loopback, không phải nghiệm thu Windows/LAN thật.

## Phạm vi và baseline

- HEAD quan sát: `8730068`; workspace có rename/delete và dirty files ngoài phạm vi, không stage/commit/reset.
- Review `SecurityStartupLoader.cs`, `QuanLyPhongMayRuntimeConfig.cs`, Server/Agent `Program`, `WorkstationAgentInstance`, `LabSimulatorService`, startup tests và caller TLS.
- Không chạy OS/LAN thật, UDP broadcast qua NIC, Windows hooks, certificate store, capture thật, shutdown thật hay benchmark.

## Thay đổi nhỏ trong lượt

`SecurityStartupLoader.ValidateManualAgentTarget` được thêm và gọi từ Agent `Program`:

- profile `dev` + manual target non-loopback bị reject trước khi Agent start;
- profile `dev` + loopback vẫn giữ plaintext compatibility;
- profile `lan` vẫn cho phép manual IP fallback, nhưng Agent LAN vẫn phải load cert/expected identity.

Đây là guard cho manual fallback, không thay đổi UDP discovery hay TCP client lifecycle.

## Evidence

Targeted sau wiring và guard:

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false --filter 'FullyQualifiedName~SecurityStartupLoaderTests|FullyQualifiedName~TcpTlsLoopbackIntegrationTests|FullyQualifiedName~TcpTlsNegativeCertificateTests|FullyQualifiedName~TcpTlsOptionsNegativeTests' --logger 'console;verbosity=minimal'
Passed: 19, Failed: 0, Skipped: 0, Total: 19, Duration: 3 s
```

Full suite:

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false
Passed: 254, Failed: 0, Skipped: 0, Total: 254, Duration: 35 s
```

Các startup checks hiện có bao phủ dev loopback, profile/bind invalid, LAN thiếu key/cert/identity, missing paths, HTTPS loopback host riêng và simulator disabled. TLS loopback/negative cert tests vẫn pass sau wiring.

## Findings

### P2 — custom Agent identity chưa có server-side mapping config

`SecurityStartupLoader.LoadAgent` cho phép `PHONGMAY_AGENT_IDENTITY` khác URI mặc định. Nhưng server `LoadServer` tạo `ExpectedClientIdentity` cố định theo `urn:phongmay:agent:{ClientId}`. Vì vậy custom Agent identity hợp lệ ở loader vẫn bị từ chối ở application handshake nếu không trùng quy ước server; không có file/map per-agent để làm mapping. Đây là config-contract gap, không phải bypass (đường sai bị fail closed trước registry).

Next action hữu hạn: hoặc reject custom Agent identity không khớp quy ước ngay lúc load, hoặc bổ sung mapping per-agent được provision rõ ràng ở server. Không nên giữ option “custom” nhưng chỉ fail muộn sau connect.

### P2 — HTTPS production wiring chỉ được static-reviewed

`Server/Program.cs` gọi `SecurityStartupLoader.LoadServer` trước `WebApplication.CreateBuilder`; LAN dùng `ConfigureKestrel(... Listen(...UseHttps(...)))`, dev dùng `UseUrls(http://loopback:...)`, nên code path không có nhánh HTTP plaintext cho LAN. Test HTTPS hiện dựng một WebApplication riêng với cùng `security.HttpsCertificate`, vì chạy `Program.Main` thật sẽ mở UDP/TCP và simulator. Do đó test chứng minh loader/certificate/Kestrel HTTPS seam, chưa chứng minh toàn bộ production `Program` với `ASPNETCORE_URLS` override, firewall hoặc process startup thật.

Không thấy source path nào thêm endpoint từ `ASPNETCORE_URLS` sau LAN `ConfigureKestrel.Listen`; dev URL được đặt explicit từ validated loopback address. Đây là static conclusion, không claim runtime environment override đã được chạy.

### P2 — certificate ownership là process-lifetime, chưa có explicit disposal API

Loader trả `X509Certificate2` trong startup options và giữ chúng trong hosted process; server dùng cùng server certificate cho TCP TLS và HTTPS. Với startup một lần, lifetime này phù hợp; loader không có `Dispose` cho reload/reconfigure, và exception sau khi đã load CA/certificate có thể chờ GC. Không phải leak chứng minh được trong demo hiện tại, nhưng nếu thêm hot reload phải bổ sung owner/disposal rõ ràng.

## Đã xác minh / chưa xác minh

Đã xác minh local: profile unknown/missing fail trước host, dev loopback bind/plaintext, LAN TLS options/HTTPS material, simulator không chạy trong LAN, mTLS ClientId mặc định và negative certificate paths, full suite 254/254.

Chưa xác minh: hai host/LAN/UDP self-discovery, Windows certificate store/private-key ACL, actual `Program.Main` dưới `ASPNETCORE_URLS`, rotation/revocation, 30 Agent, OS capture/lock/shutdown và benchmark.

Không stage/commit/reset trong lượt này. Report không biến loopback/full-suite pass thành claim production/LAN readiness.
