# P3 prerequisite — certificate identity hardening

Ngày: 11/12/2026
Trạng thái: **IMPLEMENTED_UNREVIEWED**

## Phạm vi và API

Đã sửa `src/QuanLyPhongMay.Common/Security/CertificateLoader.cs` và thêm test độc lập `tests/QuanLyPhongMay.Tests/CertificateIdentityRegressionTests.cs`. Chưa nối `SslStream`, Kestrel, listener hay TLS runtime.

API identity mới giữ loại SAN thay vì gom thành chuỗi:

- `CertificateIdentityKind.DnsName`: so sánh `OrdinalIgnoreCase`.
- `CertificateIdentityKind.IpAddress`: parse địa chỉ và so sánh bytes, không cho DNS SAN chuỗi giống IP match IP expectation.
- `CertificateIdentityKind.Uri`: so sánh `StringComparison.Ordinal` bảo thủ; không tự canonicalize hoặc đổi casing URI.
- `ValidateLocalIdentity(...)`: yêu cầu private key cho certificate identity cục bộ.
- `ValidatePeerCertificate(...)`: cho phép peer certificate public-only, nhưng vẫn bắt buộc validity, EKU, không phải CA và SAN identity đúng. Không có cờ public tùy ý để tắt private-key check.
- Overload cũ `Validate(certificate, role, string, now)` vẫn tương thích và được hiểu rõ là local DNS identity.

SAN parser yêu cầu DER sequence đúng và không còn byte trailing; malformed SAN/IP length hoặc cấu trúc không hợp lệ bị trả lỗi validation. `CertificateRole` và `CertificateIdentityKind` ngoài enum đều bị reject.

## Regression/evidence

Test mới kiểm:

- DNS case-insensitive nhưng DNS/IP không lẫn loại;
- IPv6 SAN match theo bytes và peer public cert không cần private key;
- local validation trên cùng public cert vẫn reject thiếu private key;
- URI exact pass, khác casing fail theo Ordinal;
- trailing SAN DER và invalid role fail.

Lệnh targeted compatibility:

```text
MSBUILDDISABLENODEREUSE=1 dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore -m:1 --filter "FullyQualifiedName~CertificateIdentityRegressionTests|FullyQualifiedName~SecurityProfileAndCertificateLoaderTests" --logger "console;verbosity=minimal"
```

Kết quả: **9 passed, 0 failed, 0 skipped**; build `Common/Agent/Server/Tests` (`net8.0`) pass. Test tạo certificate ephemeral trong memory; không commit secret/private key và không đọc/ghi OS trust store.

## Caller và giới hạn

`rg` hiện chỉ thấy caller của `CertificateLoader` trong test foundation cũ; chưa có production caller tích hợp TLS. Vì vậy evidence này chỉ chứng minh helper/config validation local, không chứng minh LAN fail-closed, TLS peer handshake, trust rotation, mTLS mapping hay readiness cho 30 máy. Full suite do reviewer chạy sau các task liên quan; không chạy tại đây.

Workspace đang có rename/delete và staged/index changes của agent khác. Chưa stage/commit/reset; reviewer cần commit chọn lọc `CertificateLoader.cs`, `CertificateIdentityRegressionTests.cs` và report này sau khi index tách khỏi unrelated changes.
