# Tính năng phòng máy LAN trên Mac và Windows UTM

Phiên thử ngày 12/12/2026 theo giờ Việt Nam. Nhánh `codex/lan-classroom-features`. Mac chạy Server và Chrome. Một Windows 11 UTM chạy Agent .NET 8 Release trong phiên desktop tương tác. Server thử dùng cổng TCP 18888, UDP 19999 và HTTPS 15050, với TCP mTLS, CA phòng máy và khóa cụm riêng cho bài thử. Agent dùng `--server 172.20.10.4`. Kết quả này chỉ bao phủ đường kết nối chỉ định IP.

## Kế hoạch và tiêu chí nghiệm thu

1. Lần vết JPEG từ chụp màn hình Windows đến thẻ máy trên dashboard. Khi xem lưới, từng Agent gửi khoảng 1 khung/giây. Khi mở một máy, nâng tốc độ máy đó, tạm dừng các máy còn lại và tự khôi phục lưới khi đóng.
2. Kiểm tra ba trường hợp tắt máy gồm demo, hủy lệnh tắt thật và tắt nguồn thật trên đúng một VM đã được phép tắt. Xác nhận qua ACK ứng dụng và trạng thái UTM.
3. Dùng Chrome chọn một tab mẫu của Mac để chiếu. Xác nhận có hình trong cửa sổ Windows và cửa sổ đóng khi dừng chiếu.
4. Gửi một tệp mẫu từ dashboard xuống VM, nộp một tệp khác từ console Agent lên dashboard và đối chiếu nội dung ở đầu nhận.
5. Chạy kiểm thử tự động, cập nhật đặc tả và lưu lịch sử trên nhánh tính năng để nhóm kiểm thử thủ công.

## Cách chạy và dùng chức năng

Build Server Mac và Agent Windows từ cùng nhánh, với `dotnet build -c Release`. Chạy theo cấu hình LAN/mTLS và bộ chứng thư trong [runbook Mac–UTM](11-macos-server-utm-windows-client.md). Trên Windows, mở Agent từ tài khoản đang đăng nhập desktop để có thể chụp và hiển thị cửa sổ. Bật `PHONGMAY_ALLOW_OS_CAPTURE=true` trong terminal chạy Agent.

| Chức năng | Thao tác và kết quả cần quan sát |
|---|---|
| Giám sát | Mở lưới và kiểm tra ảnh thay đổi. Bấm ảnh một máy để mở luồng MJPEG, đóng hộp xem hoặc nhấn Escape để về lưới. [Chi tiết lịch gửi và đo FPS](14-giam-sat-man-hinh-thich-ung.md) |
| Tắt máy | Host hoặc CoAdmin chọn **Tắt máy**, giữ **Demo** để thử. Để thử thật, lưu công việc trên VM, đặt `PHONGMAY_ALLOW_REAL_SHUTDOWN=true` cho cả Server và Windows Agent, khởi động lại hai chương trình rồi bỏ chọn **Demo**. Có thể gửi **Hủy đếm ngược tắt máy** trước khi hết thời gian chờ. [Đặc tả tắt máy](../01-dac-ta-ung-dung/chuc-nang/F05-tat-may-tu-xa-va-safe-mode.md) |
| Chiếu màn hình | Host mở dashboard qua HTTPS được trình duyệt tin cậy, bấm **Chiếu màn hình** rồi chọn tab, cửa sổ hoặc toàn màn hình Mac. Cấp quyền chia sẻ theo trình duyệt và macOS. Agent Windows tương thích tự mở cửa sổ chiếu. Bấm **Dừng chiếu** trên dashboard hoặc trong giao diện chia sẻ của trình duyệt để đóng cửa sổ Windows. |
| Gửi tệp xuống | Host hoặc CoAdmin chọn tệp trong phần **Chuyển tệp lớp học**, rồi bấm **Gửi tới cả lớp**. Tệp lưu trong `%LOCALAPPDATA%\QuanLyPhongMay\ReceivedFiles` của tài khoản đang chạy Agent. Console Windows ghi đường dẫn sau khi lưu. Dashboard báo số kết nối đã ghi thành công. |
| Nộp tệp lên | Tại console Windows Agent, nhập `nop-tep "C:\duong-dan\bai-nop.pdf"`. Host hoặc CoAdmin mở **Chuyển tệp lớp học**, làm mới danh sách và bấm vào tệp để tải xuống. Server lưu tệp trong thư mục `QuanLyPhongMay/Submissions` dưới `.NET LocalApplicationData` của tài khoản chạy Server. |

## Luồng dữ liệu và lựa chọn triển khai

- **Giám sát.** Server dùng gói `0x06` để đặt chế độ lưới, xem riêng hoặc tạm dừng trên từng phiên. Ở lưới, Agent lấy pha mili giây ổn định từ mã máy để chia tải trong chu kỳ 1 giây. Khung đầu tiên sau kết nối gửi sớm để lưới lên ảnh ngay. Xem riêng có mục tiêu 18 FPS, ảnh tối đa 960×540. Agent giữ khung mới nhất và bỏ khung cũ bị chậm. Server điều phối một chế độ xem riêng cho cả phòng, gắn với phiên MJPEG và tự trả về lưới khi luồng bị đóng.
- **Chiếu màn hình.** Chrome gửi JPEG tối đa 960×540, khoảng 4 FPS, qua WebSocket cùng origin. Endpoint `/api/teacher-screen` nhận cả Upgrade HTTP/1.1 và CONNECT HTTP/2, kiểm tra vai trò Host và chỉ giữ một phiên chiếu. Server gửi gói `0x0A` đến các Agent Windows đã xác thực và công bố hỗ trợ. Mất phiên hoặc dừng chiếu sẽ đóng cửa sổ nhận. Khung được giữ trong bộ nhớ và luồng chiếu chỉ có hình. [Tài liệu WebSocket của ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/websockets?view=aspnetcore-8.0)
- **Chuyển tệp.** Hai chiều dùng gói nhị phân `0x09` trên các phiên TCP mTLS của Agent Windows tương thích. Mỗi tệp tối đa 5 MiB. Agent chỉ đọc tệp mà người dùng nhập đường dẫn. Đầu nhận kiểm tra tên, tạo tên lưu có mã riêng và ghi qua tệp tạm để tránh ghi đè hoặc hiện tệp chưa đầy đủ.
- **Tắt máy.** Agent giữ đếm ngược để lệnh hủy có thể dừng trước khi Windows nhận yêu cầu. Khi hết giờ, `shutdown.exe /s /t 0` giữ hành vi Windows cho phép ứng dụng đang mở xử lý dữ liệu chưa lưu. ACK hoàn tất phản ánh mã thoát của tiến trình Windows.

## Bằng chứng kiểm thử Mac–UTM

| Ca kiểm thử | Quan sát |
|---|---|
| Đăng ký và ảnh lưới | TCP TLS 1.2 thành công. Chrome đăng nhập Host và giải mã ảnh desktop Windows, ảnh mẫu 444×269. Nhật ký Server ghi thêm 5 JPEG sau khoảng 5,2 giây. |
| Xem riêng | Nhận 39 khung MJPEG trong cửa sổ đo 3 giây, xấp xỉ 13 FPS. Trong Chrome, chọn ảnh 444 px để mở ảnh xem riêng 888 px, rồi nhấn Escape để trở về lưới. Với hai máy giả lập bản Release, đo 37 khung trong khoảng 2 giây, máy thứ hai ngừng gửi và cả hai quay về lưới khi đóng luồng. |
| Tắt demo và hủy | Dashboard ghi bắt đầu đếm ngược 15 giây ở chế độ demo. Lệnh hủy nhận ACK và bỏ trạng thái chờ. |
| Hủy tắt thật | Hủy một lệnh tắt thật 30 giây trước hạn. Agent nhận lệnh mới sau khi hủy. |
| Tắt thật | Lệnh mới đếm ngược 5 giây, Server nhận `SHUTDOWN_COMPLETED` thành công lúc 14:18:40. UTM chuyển từ `started` sang `stopped`, sau đó được khởi động lại. Agent kết nối mTLS trở lại lúc 14:20:26. |
| Chiếu từ Chrome | Chrome nhận HTTP 200 khi bắt tay WebSocket qua HTTP/2 và hiển thị **Đang chiếu tới 1 máy Windows**. Ảnh Windows trong khi chiếu chứa tab mẫu Mac, và dashboard hiển thị xác nhận khi bấm dừng. HTTP/2 được thêm sau khi kiểm thử UI tái hiện lỗi HTTP 405 của route chỉ nhận GET. |
| Truyền tệp xuống | Server ghi đến một phiên. PowerShell trên Windows tính SHA-256 của tệp đã lưu, trùng SHA-256 tệp mẫu trên Mac. |
| Nộp và tải tệp | Nhập lệnh từ console Agent Windows. Tệp xuất hiện dưới tên máy trong danh sách Server. `cmp` xác nhận bản tải từ dashboard trùng byte với tệp mẫu. |

Khi dùng lại cùng chứng thư Server của phiên đang chạy, TLS của tiến trình thử dừng ở bước Keychain ký bắt tay. Bài thử tiếp tục bằng chứng thư Server riêng, có cùng CA phòng máy và SAN IP phù hợp. Các xác nhận trên máy thật chỉ bao phủ một VM. Tải đồng thời nhiều máy thật, UDP discovery và chiếu toàn màn hình macOS cần nghiệm thu riêng. Nhật ký lệnh ban đầu có thể hết hạn sau khi gửi một lệnh hủy thành công riêng biệt. Để xác nhận hủy, đọc ACK `CANCEL_SHUTDOWN` và trạng thái đếm ngược của máy.

## Kiểm tra mã và truy vết

Toàn bộ 286 kiểm thử trên Mac đạt với `dotnet test -c Release`. Nhóm hồi quy bổ sung bao phủ đóng luồng xem riêng, gói tệp và an toàn tên tệp, cập nhật trạng thái khi Windows từ chối tắt, trình chiếu qua cả HTTP/1.1 và HTTP/2, hai máy nhận đồng thời và từ chối phiên kém quyền.

Graphify CLI chạy phân tích AST cục bộ với `extract . --code-only --no-cluster --out <thu-muc-rieng>`. Trước triển khai, lần quét tìm 93 tệp mã, 1.428 node và 5.343 cạnh. Sau khi bổ sung các mô-đun, lần quét tìm 103 tệp mã, 1.511 node và 5.597 cạnh. Graph hỗ trợ lần theo `TcpClientAgent` → `ClientSession` → `WorkstationRegistry` → `ServerApiEndpoints`, cùng các đường mới `TeacherScreenEndpoints`, `TeacherScreenViewer` và `ClassroomFileInbox`. Snapshot graph không chứa tài liệu hay chứng minh hành vi Windows. Các kết quả thực thi nằm trong biên bản ở trên.
