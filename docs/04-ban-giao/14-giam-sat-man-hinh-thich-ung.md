# Giám sát màn hình máy trạm

## Luồng dữ liệu

1. Agent chụp màn hình chính và gửi JPEG qua kết nối TCP hiện có. Bật `PHONGMAY_ALLOW_OS_CAPTURE=true` trên Windows và chạy Agent trong phiên desktop tương tác để xem màn hình thật. Khi chụp bị vô hiệu hóa hoặc GDI báo lỗi, Agent gửi ảnh dựng. Khi đang khóa, hiển thị thông báo hoặc đếm ngược tắt máy, Agent dùng ảnh dựng với trạng thái tương ứng.
2. Chế độ tổng quan gửi 1 khung hình/giây, tối đa 480 × 270. Agent gửi một ảnh khởi tạo ngay sau bắt tay, rồi chạy theo lịch tổng quan. Mỗi Agent dùng SHA-256 của mã máy để chọn một trong 1.000 pha mili giây trong chu kỳ một giây. Pha ổn định khi kết nối lại, nên máy mới không làm dồn hoặc đổi lịch các máy đang hoạt động. Phân bố theo hàm băm cho phép trùng pha, và đồng hồ các máy ảnh hưởng thời điểm bắt đầu. Agent dùng đồng hồ đơn điệu sau khi chọn pha để tránh nhảy lịch khi hệ thống đồng bộ giờ.
3. Bấm ảnh máy đang kết nối TCP để mở luồng MJPEG đã xác thực. Máy đang xem chuyển sang tối đa 960 × 540, mục tiêu 18 FPS. Các máy còn lại nhận `CmdStreamConfig` với `Mode=paused` và `Fps=0`, kể cả máy vừa kết nối. Agent chờ cấu hình tiếp theo trong lúc tạm dừng, không chụp và không mã hóa ảnh.
4. Mỗi phòng giữ một lượt xem chi tiết. Nếu một dashboard khác đang giữ lượt xem, lần mở tiếp theo bị từ chối. Khi đóng hộp xem, mất kết nối HTTP, phiên xác thực hết hạn, Agent được xem ngắt kết nối hoặc không có khung mới trong 5 giây, server khôi phục tổng quan. Khi Agent mất đường truyền trong lúc nhận lệnh đổi chế độ, phiên TCP đóng và Agent áp dụng lại chế độ phòng khi kết nối.
5. Agent đặt ảnh mới nhất vào một ô đệm và bỏ qua các mốc chụp bị lỡ, nên mạng chậm không tạo hàng đợi ảnh cũ. Trên Windows, GDI thu nhỏ ảnh trước khi đọc vào bộ nhớ .NET. Dashboard tải thumbnail khi bộ đếm ảnh thay đổi. Hộp xem nhận nhiều ảnh qua một kết nối HTTP trên cùng origin với dashboard.

Server và Agent cần cùng phiên bản để chế độ tạm dừng có hiệu lực. FPS thực đo phụ thuộc độ phân giải gốc, tốc độ chụp/mã hóa, tải máy ảo và băng thông. Ảnh zoom dùng tỷ lệ màn hình gốc trong giới hạn kích thước.

## Kiểm thử trên Mac và Windows UTM

1. Khởi động server. Trên Windows, đặt `$env:PHONGMAY_ALLOW_OS_CAPTURE = 'true'` trong terminal rồi khởi động bản Release của Agent từ terminal đó (`dotnet run -c Release` nếu chạy từ mã nguồn). Mở một cửa sổ dễ nhận biết trên desktop VM.
2. Mở dashboard ở chế độ tổng quan. Kiểm tra hình ảnh khớp desktop và thay đổi khi di chuyển cửa sổ. Quan sát bộ đếm `totalFramesReceived` từ `/api/overview` hai lần cách nhau 10 giây. Mỗi máy đang gửi thường tăng khoảng 10 khung.
3. Bật thêm một Agent giả lập hoặc máy thật. Bấm thumbnail Windows. Kiểm tra hình ảnh phóng to cập nhật khi di chuyển cửa sổ. Kiểm tra `streamMode=zoom` của máy đang theo dõi và `streamMode=paused` ở các máy khác. So sánh `totalFramesReceived` để đo FPS và xác nhận máy tạm dừng không tăng bộ đếm.
4. Đóng hộp xem rồi kiểm tra các luồng trở về `grid`. Lặp lại với thao tác đóng tab hoặc ngắt Agent đang được xem. Các máy còn kết nối phải gửi ảnh tổng quan trở lại.
5. Nếu chỉ thấy ảnh dựng, kiểm tra cờ capture, phiên desktop tương tác và trạng thái khóa hoặc đếm ngược. Nếu không thấy thumbnail, kiểm tra `isTcpConnected`, `hasFrame` và mã HTTP của `/api/frame/{clientId}` trong DevTools.

## Kết quả kiểm thử cục bộ

- 47 kiểm thử tự động liên quan đến JPEG, cấu hình chế độ cả phòng và vòng đời TCP đều đạt.
- Với 2 máy giả lập và bản Release trên Mac, mỗi máy tăng 2 khung trong 2,2 giây ở tổng quan. Luồng MJPEG nhận 37 khung trong khoảng 2 giây. Các máy còn lại tạm dừng và quay lại tổng quan sau khi đóng HTTP. FFmpeg giải mã thành công JPEG ở cả hai chế độ.
- Bản Debug đo được khoảng 7 FPS với cùng kích thước Zoom và nên dùng để gỡ lỗi. Các số liệu trên dùng ảnh giả lập. Đo FPS và kiểm tra hình desktop thật bằng quy trình UTM ở trên.
