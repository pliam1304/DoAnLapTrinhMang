# Bàn giao agent tiếp quản kế hoạch cải tiến

Cập nhật: 11/12/2026, Asia/Ho_Chi_Minh. Đây là snapshot điều phối, không thay thế kiểm tra Git và báo cáo test mới nhất.

## Cập nhật ưu tiên sau audit lại P0–P6

- Baseline mới theo report23: P4-A/P4-B focused `55/55` pass; full Release **273/273 pass, 0 skip, khoảng 44s** sau review. Restore/hosted CI chưa verified. Lifecycle test synchronization/fixture và P4-A/P4-B adapters đã được review; Windows native acceptance vẫn chưa đạt.
- Guard Agent identity canonical URI có targeted Release 11/11 pass (report16); audit_current đang review độc lập, đồng thời cập nhật docs13/15 và report19.
- Graphify đã chạy code-only local mới (report14), graph cũ stale.
- P4-A input lock/unlock capability/result adapter + fake/simulated/unsupported explicit đã review độc lập tại report21; không hook OS thật, report20. Capture/alert/shutdown native còn backlog.
- audit_current đã review độc lập P4-B, sau đó chạy focused **55/55** và full Release cuối **273/273**. Không gán local pass thành Windows/LAN/hosted CI acceptance.
- P4 còn thiếu implementation Windows; P5 loopback chưa là LAN evidence. Không commit unrelated hoặc tác động OS/LAN thật.

## Mục tiêu và cách làm đã được người dùng yêu cầu

- Hoàn thành roadmap cải tiến đồ án Lập trình mạng quản lý phòng máy LAN khoảng 30 máy; tập trung tầng mạng. Ban đầu chỉ viết kế hoạch, sau đó người dùng đã yêu cầu triển khai code, docs, test và commit.
- Yêu cầu giảng viên: UDP broadcast discovery, JPEG stream qua TCP, khóa chuột/bàn phím, tắt máy, thông báo khẩn. Phân biệt các cải tiến bảo mật/chất lượng với yêu cầu bắt buộc.
- Mỗi lượt dùng hai subagent model nhẹ GPT-5.6 Luna: một kiểm độc lập phần trước, một làm phần kế tiếp. Chia quyền sở hữu file rõ ràng; không chạy hai full suite cùng lúc.
- Giao việc dài xong thì kết thúc lượt, người dùng báo tiếp/xong để kiểm. Việc dưới khoảng 3 phút có thể chờ và đọc luôn. Không tự tạo vòng lặp vô hạn.
- Vai trò đóng góp Cao Khôi Nguyên; dùng danh tính Git đã có trên máy, không tự đổi tác giả. Không push/merge/reset/amend khi chưa có yêu cầu tương ứng.
- Người dùng cần báo cáo sớm nhưng vẫn muốn tiếp tục toàn roadmap. Không tuyên bố hoàn tất chỉ vì tài liệu báo cáo đã đủ bố cục.

## Đọc đầu tiên

1. AGENTS.md áp dụng nếu tồn tại, `git status --short`, `git diff --stat`, `git diff --cached --stat`, HEAD và branch hiện tại.
2. `02-danh-gia-va-ke-hoach-phat-trien.md`, `04-theo-doi-trien-khai.md`, `06-trang-thai-ban-giao-hien-tai.md` cùng thư mục.
3. `08-p3a-thiet-ke-trust-tls-fail-closed.md` và các báo cáo mới nhất trong `docs/03-nhat-ky-va-minh-chung/nguyen-log/04-kiem-thu/`.
4. Skill ponytail tại `/Users/caotiendattx/.agents/skills/ponytail/SKILL.md`: thay đổi tối thiểu nhưng đầy đủ, kiểm caller và trust boundary. Người dùng cũng yêu cầu graphify; chưa có bằng chứng xác thực đã chạy graphify. `graphify-out/` xuất hiện nhưng provenance chưa kiểm, không nhận là evidence của mình.

## Trạng thái Git cần đặc biệt lưu ý

HEAD quan sát ở lượt này: `8730068` (save existing work log change). Nhiều thay đổi do luồng khác đang đổi `Nega` thành `QuanLyPhongMay`, gồm xóa đường dẫn cũ, thêm cây src/tests mới, sửa docs/env/gitignore; còn staged deletions ở website/workflow. Trạng thái đã biến đổi giữa các lượt, không suy ra ownership chỉ từ tên file.

**Không stage toàn bộ, không commit index hiện tại một cách mù quáng, không khôi phục/xóa thay đổi của người khác.** Các agent lượt này được yêu cầu không commit. Sau khi xác định ownership và ổn định rename, mới gom đúng thay đổi đã review thành commit riêng; không coi việc chưa commit là đã bàn giao xong.

Giữ nguyên `.workbuddy-ai/memory/*`, nhật ký cá nhân, `graphify-out/` và mọi dirty không thuộc task. Không cài trust store, không lưu private key/secret thật vào repo.

## Đã làm và mức bằng chứng

| Phần | Trạng thái có thể khẳng định |
|---|---|
| P0/P1 và P2 trước lượt này | Có triển khai và kiểm local theo tracker/report; cần đọc evidence từng mục, không suy thành đã đạt LAN/Windows |
| P2d2 retry/ACK | Đã triển khai attempt/session correlation, bounded retry descriptor, reservation dưới ledger gate, cleanup theo attempt, dedup/fail-safe; không hứa exactly-once |
| Offline cached retry | Fix `f01bbf1`, report `b6394fb`; executor báo 223/223 pass. Review độc lập trên renamed workspace: targeted 1/1, full 223/223 khoảng 34 giây |
| AckFailed offline ở HTTP | Review chỉ ra còn thiếu regression runtime riêng; đang bổ sung trong lượt hiện tại |
| P3 M1 | Có SecurityProfile.cs, CertificateLoader.cs, SecurityProfileAndCertificateLoaderTests.cs; executor báo build pass, targeted 5/5. **IMPLEMENTED_UNREVIEWED**, chưa nối runtime listener/TLS |
| Báo cáo/demo | Có docs/04-ban-giao/02..05; cần rà đường dẫn sau rename. Demo loopback seed không chứng minh UDP broadcast |

Full 223/223 là bằng chứng baseline trước các kiểm mới P3, không gán số đó cho trạng thái mới nhất. M1 unit tests không chứng minh LAN fail-closed hoặc TLS runtime đã hoạt động.

## Kết quả lượt kiểm vừa hoàn tất

- Review trực tiếp sau M2b: full suite chạy ngoài sandbox đạt **254/254 pass**, khoảng 34–35 giây. Sandbox trước đó bị `SocketException (13) Permission denied` khi test runner bind socket; đây là giới hạn môi trường, không phải kết quả test.
- Đã harden API session: cookie có `Secure` khi profile `lan`; header Admin PIN chỉ được nhận qua HTTPS trong LAN, vẫn cho phép loopback HTTP ở profile `dev` để giữ demo local; URL mời tài khoản dùng `https` ở LAN. Full suite sau thay đổi vẫn 254/254.
- Review code còn mở: `UserAccount.Password` vẫn plaintext trong RAM và endpoint `/accounts` vẫn trả password; đây là P3 credential-hardening riêng, chưa xử lý trong lát nhỏ này. Chưa có rate limit login.
- UDP discovery đã bổ sung metadata có HMAC: `securityProfile` và `tlsPort`. Profile LAN phải quảng bá TLS port; Agent bỏ qua gói LAN thiếu `tlsPort`. Đây chỉ là capability hint; Agent vẫn phải xác thực server certificate/expected identity qua TLS. Full suite sau thay đổi UDP: **254/254 pass**.
- Credential hardening đã chuyển `UserAccount` từ plaintext password sang PBKDF2-SHA256 salted hash (100.000 vòng), giữ nguyên API đăng nhập; endpoint `/accounts` không còn trả password. Full suite sau thay đổi: **254/254 pass**. Chưa có rate limit/backoff login, chưa có persistence/rotation credential.
- Đã bổ sung backoff đăng nhập theo tài khoản: sau 5 lần sai liên tiếp khóa 30 giây, xóa bộ đếm khi đăng nhập đúng; tài khoản khác không bị ảnh hưởng. Có regression test và full suite mới **255/255 pass**. Giới hạn: bộ đếm chỉ trong RAM, chưa phân biệt theo IP, chưa có persistence/telemetry/rate-limit phân tán.
- Backoff đã được cô lập theo cặp tài khoản + `RemoteIpAddress` cho HTTP login/PIN; một nguồn bị khóa không chặn nguồn khác. Thêm regression test và full suite mới **256/256 pass**. Giới hạn vẫn là state trong RAM, không có persistence/rate-limit phân tán và chưa có cleanup chủ động cho nhiều IP lâu ngày.
- Rate limiter hiện cũng ghi nhận username không tồn tại theo nguồn, dọn các entry đã hết hạn ở lần xác thực kế tiếp và vẫn reset khi đăng nhập đúng. Regression mới + full suite: **257/257 pass**. Giới hạn còn lại: state RAM, không phân tán/persistence; cleanup là lazy và chưa có giới hạn cardinality tuyệt đối.
- Đã giới hạn bảng backoff tối đa 4096 entry; khi đầy sẽ loại một entry không còn bị block để chống username/IP giả làm phình RAM. Regression flood 4.200 username + full suite: **258/258 pass**. Giới hạn: giới hạn này chỉ áp dụng từng process, chưa có persistence/rate-limit phân tán.
- Review P4 OS: capture thật hiện chỉ có macOS `screencapture`; Windows và các hook lock/input/alert/shutdown chưa được chứng minh. Đã ghi checklist và quyết định chưa thêm P/Invoke nguy hiểm trong `2026-12-11-p4-os-readiness-review.md`. Không gọi desktop mô phỏng là màn hình thật hay ACK policy là tác động OS.
- Bổ sung `UdpDiscoveryContractTests`: HMAC bao phủ `securityProfile` và `tlsPort`, sửa một trong hai trường làm xác thực thất bại; dev vẫn giữ plain TCP compatibility. Full suite sau test UDP: **260/260 pass**. Đây là contract evidence, chưa thay thế UDP hai-host LAN acceptance.
- Agent UDP hiện reject profile ngoài `dev|lan`, TCP port ngoài 1–65535 và LAN discovery thiếu TLS port trước khi phản hồi/kết nối. Thêm regression validation; full suite: **261/261 pass**. Đây vẫn là unit/contract evidence, chưa phải LAN acceptance.
- Harness `LabSimulatorService` đã nâng trần từ 16 lên **30 Agent** đúng mục tiêu phòng máy, với test clamp 0/30/31. Full suite: **262/262 pass**. Đây chỉ chứng minh giới hạn cấu hình/harness; chưa chạy 30 Agent đồng thời hay đo LAN.
- Review lượt sau: harness 30 Agent chỉ là trần cấu hình; test mới chạy 30 `TcpClientAgent` thật về mặt code qua `TcpControlServer` thật trên loopback, chờ đủ 30 đăng ký và gửi LOCK nhận đủ ACK. Targeted **1/1 trong 247 ms**, full suite **263/263 trong 35 s**. Đây vẫn không phải UDP discovery/LAN hay benchmark tài nguyên.
- Review test xác nhận `SendLockInputCommandAsync` trả số frame gửi, không phải ACK; đã siết regression: chờ ledger có 30 `Acknowledged` và kiểm từng ClientId. Targeted **1/1 trong 251 ms**, full suite vẫn **263/263 trong 34 s**. Giờ test chứng minh server-side ACK loopback cho từng máy.
- P5 matrix mở rộng test cùng Server/TCP thật loopback cho cohort **1, 10, 30 Agent**; từng ClientId phải đăng ký, áp LOCK, có ACK `Acknowledged` trong ledger. Targeted **3/3, 338 ms**, full suite **265/265, 35 s**. Report `2026-12-11-p5-loopback-cohort.md`. Chưa đo CPU/RSS/NIC, UDP hai host, JPEG LAN, reconnect/slow reader soak; P5 chưa hoàn thành và cần phối hợp thời gian cho tải thật.
- P6 bắt đầu: thêm `.github/workflows/ci.yml` chạy restore/build Release/test trên Ubuntu với SDK 10 (slnx), sửa hướng dẫn cài đặt để phản ánh dev loopback và LAN TLS/HTTPS, thêm cảnh báo snapshot cũ trong handoff kỹ thuật. CI chưa được GitHub thực thi; local Release build đang treo không xuất output và đã gửi cancel nhưng chưa thoát. Cần xác minh lại session/build trước khi nhận P6.
- P6 docs entry point: README gốc được thay bằng hướng dẫn clone/run local, lệnh simulator, test và liên kết hồ sơ. `git diff --check` sạch. Không có kết quả build Release hợp lệ ở lượt này; suite Debug gần nhất 265/265 pass trước các chỉnh docs/CI.

- M2b startup wiring đã triển khai: runtime env/config + SecurityStartupLoader, Server dev loopback / LAN TCP mTLS và HTTPS, Agent expected identity từ config, simulator LAN tắt. Trạng thái IMPLEMENTED_UNREVIEWED. Report `2026-12-11-p3-m2b-startup-security.md`.
- Implementer báo startup/HTTPS 7/7, TLS+legacy 9/9, solution build pass. Reviewer lần full gặp compile `Results` thiếu namespace; file hiện đã có `using Microsoft.AspNetCore.Http`, nên cần xác minh lại tree cuối thay vì coi lỗi cũ còn tồn tại.
- M2a options fail-fast expected server identity và negative raw-peer wrong EKU/expired cert đã thêm; targeted 11/11 theo reviewer, report `2026-12-11-p3-m2a-negative-cert-review.md`.
- **Chưa có full-suite pass mới sau M2b**; 239/239 chỉ là baseline M2a trước đó. Không gọi M2b VERIFIED_LOCAL dựa trên targeted hoặc build của implementer.

## Hai task đang được giao ở lượt hiện tại

### Luồng A — `/root/report_readiness_review`

Review độc lập M2b startup thực; sở hữu loader/Program/wiring/tests startup nếu cần sửa. Xác minh compile hiện tại, profile/default/bind/ASPNETCORE_URLS override, dev agent endpoint restrictions, mTLS mapping, cert disposal, simulator. Kiểm gap test HTTPS host riêng so với Program production. Targeted rồi full cuối. Report `2026-12-11-p3-m2b-independent-review.md`.

### Luồng B — `/root/finalize_p2d2`

Hoàn thiện tài liệu vận hành mới `10-huong-dan-cau-hinh-bao-mat-local-lan.md`: config thật, provision per-agent identity, dev/LAN, migration/rollback không bypass validation, giới hạn rotation và checklist acceptance. Không tạo cert thật/OS trust hoặc sửa runtime của A. Review độc lập options/negative cert tests vừa sửa; gửi finding A, tests riêng chỉ khi phối hợp. Không chạy full; A sở hữu full cuối.

Cả hai không stage/commit/reset vì shared index và rename của luồng khác, không ghi đè .env.example dirty. Chưa có OS/LAN thật. Agent tiếp quản kiểm trạng thái trước khi giao lại.

## Tiếp tục sau lượt này

1. Nhận cả hai kết quả; đọc diff và báo cáo, xử lý findings còn mở. Ghi rõ đã làm/chưa kiểm/đang sửa; cập nhật snapshot khi không đụng luồng sửa docs khác.
2. Ổn định và rà tác động rename, đặc biệt project paths/env/runbook. Không tự coi staged deletion website là lỗi phải restore.
3. P3 M2: tích hợp TLS loopback theo thiết kế, hai phía SslStream, xác thực trust và identity, negative tests, giữ semantics framing/backpressure/retry. Triển khai từng lát nhỏ có review, không bypass certificate validation.
4. P3 tiếp: enforcement LAN, HTTPS/auth/cookie/credential hardening, provision/rotation và migration evidence theo scope roadmap.
5. P4: đối chiếu roadmap và hoàn thiện/tích hợp các chức năng OS Windows còn mô phỏng; cần test Windows thật, không chỉ ghi là môi trường thiếu khi code cũng còn thiếu.
6. P5: UDP hai host và đo LAN/1–10–30 máy, reconnect/slow peer/JPEG/ACK; phối hợp người dùng trước chạy đo để tránh máy local bận làm sai kết quả.
7. P6: CI, docs/test evidence, bàn giao và kiểm cuối theo roadmap. Không đóng plan khi còn acceptance bắt buộc chưa đạt.

## Kiểm thử và điều kiện nghiệm thu

Project hiện tại: `tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj` (kiểm tra tồn tại trước chạy).

```sh
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false
```

Nếu asset/restore sau rename không hợp lệ, ghi nguyên nhân rồi restore/build phù hợp; không báo pass khi lệnh không chạy. Targeted bằng --filter đúng tên test thực tế. Mỗi báo cáo ghi lệnh, ngày, HEAD + dirty scope, pass/fail, limitation. Có test security meaningful, không chỉ mirror implementation. Một full suite sau tích hợp đủ; không chạy lặp vô ích.

Không thực thi shutdown/lock OS thật, capture màn hình thật hay benchmark gây tải nếu chưa phối hợp môi trường. Khi cần người dùng đo, giao checklist rõ OS/topology/số agent/thời lượng/chỉ số/log cần lưu; loopback không thay LAN. Không nêu phần trăm thiếu mẫu số và trọng số.

## Bài học tránh lặp lại

- ACK phải kiểm attempt/session/type trước khi cập nhật trạng thái; write cleanup cũ không được xóa attempt mới.
- Retry closed-check phải cùng gate với mutation/session removal; terminal cache không phụ thuộc còn session.
- Agent báo done chỉ là IMPLEMENTED_UNREVIEWED; kết quả baseline không áp dụng tự động lên diff mới.
- UDP direct seed là giới hạn evidence demo, không tự kết luận UDP bị hỏng.
- TLS/cert helper chưa nối runtime không đồng nghĩa transport đã an toàn.
- Báo cáo phải có đường dẫn hiện hành sau rename; giữ lịch sử commit/bằng chứng cũ đúng ngữ cảnh.

## Quota và cập nhật bàn giao

Không có bộ đếm quota tài khoản đáng tin cậy trong phiên này, không bịa dự báo còn bao nhiêu. Cập nhật file này sau mỗi mốc hoặc trước khi dừng: task nào xong, ai đang sửa file nào, test nào thật sự chạy, findings còn lại, next action cụ thể. Nếu giới hạn xuất hiện, ưu tiên lưu kết quả và trạng thái thật thay vì mở task lớn mới. File bàn giao hỗ trợ tiếp quản, không bảo đảm chất lượng nếu agent kế tiếp bỏ qua review/acceptance.
