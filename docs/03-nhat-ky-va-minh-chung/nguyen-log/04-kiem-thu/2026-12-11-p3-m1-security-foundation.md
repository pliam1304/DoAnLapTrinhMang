# P3 M1 — Security profile và certificate foundation

Ngày: 11/12/2026
Trạng thái: **IMPLEMENTED_UNREVIEWED**

## Phạm vi

M1 này chỉ thêm nền tảng dùng API có sẵn của .NET 8, chưa nối vào listener, `SslStream`, Kestrel, UDP discovery hay TCP runtime. Không đọc/ghi OS trust store, không cài dependency, không đưa certificate/private key thật vào repository.

## File mới

- `src/QuanLyPhongMay.Common/Security/SecurityProfile.cs`
  - Khai báo profile `dev`/`lan`.
  - `dev` chỉ hợp lệ với `localhost`, `127.0.0.1` hoặc `::1`.
  - `lan` yêu cầu cluster key, CA path, certificate path, private-key path và expected identity; không tự fallback sang `dev`.
- `src/QuanLyPhongMay.Common/Security/CertificateLoader.cs`
  - Nạp identity PEM certificate + private key bằng `X509Certificate2.CreateFromPemFile`.
  - Nạp CA PEM riêng.
  - Kiểm private key, validity, SAN identity và EKU Server Authentication/Client Authentication.
  - Kiểm chain bằng `CustomRootTrust` với CA được truyền vào; revocation chỉ `NoCheck` ở helper nền tảng này và chưa phải policy runtime LAN.
- `tests/QuanLyPhongMay.Tests/SecurityProfileAndCertificateLoaderTests.cs`
  - Dùng CA/leaf RSA ephemeral tạo trong test và thư mục tạm; không lưu secret/certificate vào repo.

## Evidence đã chạy

Lệnh targeted:

```text
MSBUILDDISABLENODEREUSE=1 dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore -m:1 --filter FullyQualifiedName~SecurityProfileAndCertificateLoaderTests --logger "console;verbosity=minimal"
```

Kết quả: **5 passed, 0 failed, 0 skipped**. Lệnh đã build thành công `QuanLyPhongMay.Common`, `QuanLyPhongMay.Agent`, `QuanLyPhongMay.Server` và `QuanLyPhongMay.Tests` trên `net8.0`.

Các nhánh được kiểm:

- profile lạ và `dev` bind non-loopback bị reject;
- `lan` thiếu key/certificate/trust/identity bị reject;
- PEM identity được load, SAN/EKU/private key/validity được kiểm;
- chain leaf được tin cậy bởi CA explicit; anchor không phải CA bị reject;
- role sai, identity sai, private key thiếu và certificate hết hạn bị reject.

## Giới hạn và review boundary

`IMPLEMENTED_UNREVIEWED` chỉ có nghĩa code/test nền tảng đã được viết và targeted test local đã pass. Chưa chứng minh:

- listener LAN/HTTP/TCP thực sự fail-closed;
- `SslStream`/Kestrel đã dùng loader hoặc đã từ chối plaintext;
- mTLS mapping `ClientId` ↔ certificate identity;
- rotation/overlap/revocation, Windows certificate store, OS ACL hoặc triển khai 30 máy;
- compatibility với Agent/Server đang chạy.

Full suite baseline do reviewer khác giữ độc lập theo task handoff; không chạy song song. Report này không sửa tracker/snapshot và chưa commit vì workspace đang có rename `Nega` → `QuanLyPhongMay` cùng các thay đổi của agent khác trong working tree.

## Bước M2 hữu hạn

1. Reviewer đọc lại API và targeted tests, sau đó commit chọn lọc bốn file mới ở mục trên (hai implementation, một test, một report) khi index đã tách khỏi rename khác.
2. Tích hợp opt-in TLS loopback ở `TcpControlServer`/`ClientSession` và `TcpClientAgent`, vẫn giữ framing/ACK/retry semantics.
3. Thêm test handshake với CA/SAN/EKU đúng và các case unknown CA, expired, wrong identity, wrong EKU, missing client cert.
4. Chỉ sau evidence loopback ổn định mới thiết kế M3 LAN enforcement; không dùng M1 này để tuyên bố LAN readiness.

## Bài học ngắn

`.NET` không cho tạo leaf có thời hạn trước `NotBefore` của issuer; fixture phải tạo CA bao phủ cả khoảng thời gian leaf để test expired certificate đúng mục tiêu. `CustomRootTrust` giúp test trust deterministic mà không cần đụng OS trust store, nhưng không tự tạo ra policy identity hay runtime fail-closed.
