# Báo cáo công việc còn lại cho agent

Cập nhật: 11/12/2026. Đây là đầu vào để agent tiếp tục roadmap. Người dùng yêu cầu agent làm trực tiếp, không chia subagent; tiến hành luân phiên một lượt review độc lập rồi một lượt implementation, ghi evidence và cập nhật file này/handoff sau mỗi mốc.

## Trạng thái có bằng chứng

- P0–P2: tracker ghi hoàn thành trong phạm vi review local; xem `04-theo-doi-trien-khai.md` và report từng mốc, không suy ra LAN/Windows.
- P3: có config profile `dev|lan`, certificate validation, TCP TLS/mTLS, HTTPS startup path, UDP discover profile/TLS-port metadata có HMAC, hash password PBKDF2 và backoff login bounded. Evidence là test local/loopback. Chưa có LAN thật, cert rotation/revocation, persistence/credential operation.
- P4: chưa nghiệm thu. Capture thật trong source hiện có đường macOS `screencapture`; Windows capture và input lock/native alert/OS shutdown chưa có bằng chứng chạy trên Windows.
- P5: TCP cohort 1/10/30 trên loopback pass; test mỗi ClientId registration + LOCK + per-client ACK. Đây không đo throughput/tài nguyên, không kiểm UDP broadcast hai máy, JPEG LAN, reconnect/slow reader soak.
- P6: README, hướng dẫn cài đặt và CI draft được thêm; `git diff --check` sạch. Full Debug gần nhất 265/265 trước docs/CI; Release build chạy 5 phút rồi kết thúc thất bại 0 warning/0 error, chưa có diagnostic. GitHub CI chưa chạy.
- Có tài liệu người dùng cần hỗ trợ: `11-viec-can-nguoi-dung-ho-tro.md`. Đợi người dùng cung cấp máy Windows, LAN/số agent, khung giờ và tình trạng CA khi đến acceptance thật.

## Thứ tự việc agent cần làm

### A. Review và sửa Release build/CI (P6, làm ngay)

1. Đọc AGENTS, skill ponytail, `git status`, staged/unstaged diff và project graph; giữ nguyên các rename/deletion `Nega → QuanLyPhongMay`, memory/journal và `graphify-out` của luồng khác.
2. Kiểm tra `QuanLyPhongMay.slnx`, project references và `.github/workflows/ci.yml`. Xác nhận SDK 10 setup hợp lệ cho `.slnx`, restore/build/test thứ tự đúng, workflow chạy PR/push với quyền read-only.
3. Tái hiện Release build bằng lệnh đơn tiến trình, có timeout/log rõ ràng; bắt diagnostic thật. Không chạy đồng thời nhiều dotnet build/test. Tìm nguyên nhân 5 phút treo và sửa nếu thuộc diff hiện tại.
4. Chạy Release build và full Release test khi build ổn. Lưu command, exit code, test count, elapsed time. `git diff --check`; validate YAML bằng parser sẵn có nếu có.
5. CI hosted chưa thể claim pass cho tới khi run GitHub thật có kết quả. Nếu không có remote/credential, ghi rõ command/manual action để chủ repo xem run; không push ngoài authorization.

### B. Review trạng thái P3 (sau build)

Đọc `08-p3a-thiet-ke-trust-tls-fail-closed.md`, `10-huong-dan-cau-hinh-bao-mat-local-lan.md` và P3 reports. Kiểm lời hướng dẫn khớp code/env, startup profile fail-closed, cookie Secure và header PIN qua HTTPS, password không xuất API, backoff lockout theo account/IP, UDP hint HMAC và TLS identity. Tìm claims chưa có evidence; sửa docs/test/code tối thiểu. Không tạo hoặc log secret/certificate thật.

### C. P4 Windows (code work + cần người dùng để nghiệm thu)

- Phân loại code theo capability hiện có; desktop mô phỏng không được báo là OS success.
- Thiết kế adapter Windows rõ quyền/session và fail-safe. Capture thật phải trả lỗi capability thay vì âm thầm trả desktop giả trong mode yêu cầu capture thật.
- Input lock có unlock cục bộ/watchdog. Alert ACK chỉ sau khi native UI thật hiển thị. Shutdown phải dry-run mặc định, có cancel và kiểm tra chỉ trên máy test riêng.
- Bổ sung unit tests cho capability/error/dedup/cancel, rồi integration Windows trên máy test đã sắp xếp. Không gọi P/Invoke tác động input hoặc shutdown trên máy phát triển macOS.
- Nếu không có Windows machine, hoàn thành code/test mock an toàn nhưng để acceptance Windows pending; ghi cụ thể user setup yêu cầu.

### D. P5 LAN/load (chờ user window)

- Trước ngày đo, review harness và chuẩn bị runbook thu log/metrics. Phân biệt simulator loopback, multi-process cùng host và thiết bị LAN vật lý.
- Khi user bố trí 2 host: xác nhận UDP DISCOVER/ANNOUNCE, profile/TLS port, HMAC và peer identity.
- Theo bậc 1→10→30 kiểm connect, JPEG freshness, LOCK/ACK per client, reconnect, slow reader và CPU/RSS/NIC; soak theo thời lượng thống nhất. Ghi OS/SDK/NIC/res/FPS/quality/hash/build và raw CSV/log đã khử dữ liệu nhạy cảm.
- Không chạy tải khi máy local đang bận hoặc trước khi chốt thời gian. Không đặt ngưỡng pass mới nếu roadmap chỉ định “đề xuất” mà chưa được nhóm chốt.

### E. P6 docs/đóng bàn giao

- Rà các tài liệu phần kỹ thuật đang nêu con số cũ: 34 tests, 16 simulator, port/bind HTTP, plaintext password, PING/retry cũ; đã gắn banner lịch sử ở `docs/04-ban-giao/01-ban-giao-ky-thuat.md` nhưng chưa rà hết claim.
- Kiểm internal links sau rename, hướng dẫn `.env`, local dev vs LAN cert/HTTPS, firewall ports, test commands và giới hạn OS/LAN.
- Chạy site/docs build chỉ nếu dependency có sẵn; nếu không ghi rõ chưa chạy.
- Chia commit theo phần sở hữu sau khi index/rename được hiểu rõ. Không stage all, không commit deletion/rename ngoài scope, không push/merge/reset/amend. Ghi author dùng Git identity hiện hữu.
- Cập nhật tracker, report, test evidence và agent handoff; phase chỉ VERIFIED sau review/test acceptance, không chỉ sau implementer báo done.

## Workflow bắt buộc của lượt tiếp theo

1. Gửi một update ngắn nêu lượt này là review hay implementation.
2. Lượt review: kiểm độc lập diff trước, chạy targeted/full theo rủi ro, ghi findings, chưa nhảy task khác nếu blocker.
3. Lượt implementation: sửa một scope nhỏ theo finding ưu tiên, test đúng scope và cập nhật report.
4. Lặp review ↔ implementation. Không tạo subagent. Không ước lượng quota; nếu dừng giữa phase, cập nhật file handoff với file ownership, command/result thực, finding còn mở và action kế tiếp.

## Kiểm thử tham chiếu

```sh
dotnet --info
dotnet build QuanLyPhongMay.slnx --no-restore --configuration Release -m:1 -p:UseSharedCompilation=false
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore --configuration Release --nologo -m:1 -p:UseSharedCompilation=false
git diff --check
```

Chỉ ghi các lệnh thực sự chạy. Lần Release trước đã dừng sau 5 phút với FAILED và không diagnostic; đừng chép kết quả Debug 265/265 thành kết quả Release.

## Cổng hoàn tất còn mở

- P3: production certificate provisioning/rotation và kiểm LAN.
- P4: chức năng OS Windows thật, fail-safe, minh chứng máy test.
- P5: UDP two-host và LAN tải 1/10/30 với metrics/soak.
- P6: Release build pass, CI workflow review + hosted pass, docs/link audit, commit scope rõ, tracker/handoff chính xác.

Không đánh dấu roadmap toàn cục hoàn tất cho tới khi các acceptance bắt buộc của giảng viên và các phase đã chọn được phân loại rõ là pass hoặc limitation được người dùng chấp nhận.
