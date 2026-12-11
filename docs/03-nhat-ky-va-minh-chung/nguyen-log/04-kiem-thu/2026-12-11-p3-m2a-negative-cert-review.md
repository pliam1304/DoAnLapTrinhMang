# P3 M2a — negative TLS certificate/options review — 2026-12-11

## Kết luận

Đã đóng finding options-invalid của review M2a: `TcpTlsOptionsValidator.ValidateClient` giờ fail-fast khi `ExpectedServerIdentity` có value null/rỗng, enum không hợp lệ, IP malformed hoặc URI không absolute. Timeout phải dương như trước; timeout hữu hạn hợp lệ vẫn đi qua bước kiểm options trước khi certificate validation.

Đã thêm negative integration dùng raw TLS peer:

- client certificate cùng CA nhưng sai EKU (`serverAuth`) bị server đóng trước registry;
- client certificate hết hạn bị TLS boundary từ chối, không publish registry;
- wrong-EKU được gửi application Handshake khi TLS transport vẫn hoàn tất, chứng minh role/EKU mapping vẫn được kiểm trước `_onHandshake`.

Chưa claim M2b startup/config integration đã review; phần đó thuộc implementer đang nối API.

## Phạm vi và baseline

- HEAD quan sát trước lượt: `8730068`; workspace vẫn có rename/delete, staged/untracked changes ngoài phạm vi.
- Chỉ sửa `src/QuanLyPhongMay.Common/Security/TcpTlsOptions.cs`, test TLS/options riêng và report này. Không sửa `Program`, `TcpControlServer`, Agent hoặc lifecycle tests.
- Không chạy OS/LAN thật, certificate store, HTTPS, capture thật, shutdown thật hay benchmark.

## Thay đổi nhỏ

`TcpTlsOptionsValidator` thêm kiểm tra shape dùng chung cho identity local và expected peer:

- `CertificateIdentityKind` phải được định nghĩa;
- value phải non-empty;
- IP phải parse được bằng `IPAddress.TryParse`;
- URI phải là absolute URI.

`ExpectedServerIdentity` được kiểm trước `ValidateCertificate`, nên cấu hình peer malformed không chờ đến lần connect mới thất bại. Không thêm PKI/revocation policy mới.

## Evidence

Command chạy tuần tự:

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false --filter 'FullyQualifiedName~TcpTlsOptionsNegativeTests|FullyQualifiedName~TcpTlsNegativeCertificateTests|FullyQualifiedName~TcpTlsLoopbackIntegrationTests' --logger 'console;verbosity=minimal'
Passed: 11, Failed: 0, Skipped: 0, Total: 11, Duration: 2 s
```

Coverage của lượt này:

- 4 malformed `ExpectedServerIdentity`: null value, invalid enum, invalid IP và non-absolute URI;
- zero handshake timeout;
- wrong client EKU qua raw `SslStream` + application Handshake;
- expired client certificate qua raw `SslStream`;
- 4 test M2a loopback cũ vẫn pass: valid mTLS Handshake/JPEG/LOCK/ACK, unknown CA/wrong server identity, missing client certificate/ClientId mismatch và handshake timeout.

Sau khi M2b caller đã nối startup, đã chạy đúng full-suite command một lần. Test chưa khởi động vì compile fail trong file ngoài ownership:

```text
tests/QuanLyPhongMay.Tests/SecurityStartupLoaderTests.cs(123,37): error CS0103: The name 'Results' does not exist in the current context
```

Vì vậy không có full-suite count mới và không claim M2b reviewed dựa trên targeted pass. Implementer cần sửa compile error này rồi executor có thể rerun full suite.

## Readiness và giới hạn

Đã chứng minh thêm boundary fail-closed của server đối với role/validity certificate và startup fail-fast cho peer identity malformed trên loopback. Đây vẫn là bằng chứng local với ephemeral in-memory CA/certificate; không chứng minh startup thật đã nạp TLS options, LAN profile fail-closed, UDP discovery capability, Windows trust store, rotation/revocation hay OS behavior.

Handoff hữu hạn cho M2b: giữ API shape validation này khi nối config/startup; chạy lại targeted và sau đó full suite một lần trên baseline dirty. Không stage/commit/reset trong lượt này.
