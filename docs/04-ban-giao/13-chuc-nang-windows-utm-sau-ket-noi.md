# Kiểm tra chức năng Windows UTM sau khi kết nối

Ảnh Dashboard lúc 13:24 ngày 12/12/2026 chứng minh máy `DESKTOP-78339H3` online và nhận JPEG, nhưng thumbnail là màn hình dựng, chưa phải desktop Windows. Nhật ký ghi `ACK-FAIL` cho thông báo và khóa input. `commands.log` xác nhận Server gửi lệnh khóa và nhận `success=False` từ Agent. Đường mạng và TLS đã thông; lỗi nằm ở adapter hệ điều hành.

## Thay đổi trong nhánh hiện tại

- Agent Windows nay chọn `WindowsInputLockAdapter` thay cho adapter luôn trả `unsupported-real-input-lock`. Adapter dùng `BlockInput` trên một thread riêng; lệnh mở khóa và fail-safe đi qua cùng thread vì Windows yêu cầu chính thread đã khóa thực hiện mở khóa. Nếu Windows từ chối API, ACK tiếp tục báo thất bại kèm mã Win32, không báo thành công giả.
- Agent Windows nay chọn `WindowsAlertAdapter`, mở MessageBox native trên thread STA nền. Nếu không tạo được thread, ACK báo thất bại. Hiện ACK `ALERT_READ` vẫn được phát sau khoảng chờ của executor; nó **chưa chứng minh người dùng đã bấm OK**. Cần sửa giao thức/adapter để gắn ACK đọc với hành động xác nhận thật trước khi nghiệm thu chức năng này.
- Luồng shutdown đã có sẵn: mặc định chỉ đếm ngược Dry-Run; tắt nguồn thật cần `PHONGMAY_ALLOW_REAL_SHUTDOWN=true` trên Agent. Không bật chế độ này trong lúc thử VM khi chưa chuẩn bị snapshot.
- Khi `PHONGMAY_ALLOW_OS_CAPTURE=true` trong môi trường Agent, Windows thử chụp desktop bằng GDI và nén JPEG; khi API lỗi thì quay về thumbnail dựng. Lần chạy trong ảnh chưa bật/kiểm chứng đường này. UDP tự nhận diện chưa được xác minh khi chạy Agent bằng `--server`.

## Cách thử trên UTM

1. Đồng bộ source mới trên Windows, `dotnet build .\src\QuanLyPhongMay.Agent\QuanLyPhongMay.Agent.csproj`. Đóng Agent cũ rồi chạy lại với cùng CA/cert, cluster key và `--server 172.20.10.4` như biên bản 12. Server Mac đang chạy không cần build lại cho thay đổi Agent này.
2. Gửi một thông báo từ Dashboard. Kiểm tra popup native hiện trên Windows, và đọc `commands.log` trên Mac. Chỉ ghi nhận **hiển thị**, chưa ghi nhận ACK đọc thật.
3. Gửi Khóa cho riêng VM. Nếu input bị chặn, chờ fail-safe tự mở sau khi ngắt Agent/đường mạng theo policy; kiểm tra cả lệnh Mở khóa khi mạng còn hoạt động. Giữ quyền điều khiển UTM từ Mac để quan sát. Nếu ACK thất bại, ghi mã `block-input-win32-*` và quyền chạy Agent; không coi overlay trên thumbnail là khóa thật.
4. Chạy shutdown Dry-Run và hủy đếm ngược. Kiểm tra ACK bắt đầu/hủy trên Dashboard và VM vẫn hoạt động.
5. Trong terminal Agent Windows, đặt `$env:PHONGMAY_ALLOW_OS_CAPTURE = 'true'` rồi chạy lại. Mở cửa sổ dễ nhận biết trên desktop VM và xác nhận thumbnail thay đổi theo cửa sổ. Nếu vẫn là ảnh dựng, kiểm tra Agent đang chạy trong desktop session tương tác và API GDI.
6. Khi cần test discovery, bỏ `--server`; thu log UDP ở cả Mac và VM. Thử này độc lập với lệnh điều khiển.

Đã build Agent trên Mac: 0 warning, 0 error. `dotnet test` không chạy được trong sandbox hiện tại do VSTest cần bind socket cục bộ (`SocketException (13): Permission denied`); vì vậy hành vi Win32 trên Windows vẫn phải xác nhận qua UTM.
