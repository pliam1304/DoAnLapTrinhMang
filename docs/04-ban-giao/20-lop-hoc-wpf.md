# Thử lớp học với Mac và Windows qua Tailscale

## 1. Máy giáo viên

Dừng Server cũ nếu đang chạy. Từ thư mục gốc dự án trên Mac, dùng bộ chứng chỉ đã cấp cho lần thử trước.

```bash
bash scripts/tailscale-server-macos.sh /private/tmp/phongmay.Y9fJ1YM8 100.94.179.116
```

Đường dẫn trên là thư mục tạm của máy thử. Chứng chỉ Server hết hạn ngày 21/12/2026 lúc 14 giờ 07 giờ Việt Nam. Nếu đã chuyển thư mục, thay đường dẫn trong lệnh. Script đọc server.pem và server.key ở thư mục gốc, ca.pem và cluster.txt trong client/ hoặc ở gốc. Nếu IP đổi, cần chứng chỉ có SAN khớp IP mới. Xem [cách thiết lập Tailscale](18-ket-noi-mac-windows-that-qua-tailscale.md). Giữ khóa riêng Server và CA trên Mac.

Mở địa chỉ dashboard do Server in ra, đăng nhập Host hoặc CoAdmin, vào **Lớp học**. Hai vai trò có cùng quyền quản lý bài. Viewer chỉ xem trạng thái. Mỗi lúc mở một buổi, có thể giao nhiều bài theo máy trạm.

## 2. Máy học viên

1. Dừng Agent PowerShell cũ. Giữ nguyên agent.pem, agent.key, ca.pem và cluster.txt trong `C:\PhongMayCerts`.
2. Chuyển `out/PhongMay-Student-Windows-x64.zip` sang Windows x64 và giải nén vào thư mục cố định. Chạy **PhongMay.Student.exe**. Gói đã có runtime và không chứa chứng chỉ. Để đóng gói lại trên Mac, chạy `bash scripts/package-student.sh`.
3. Nhập `100.94.179.116` và kết nối. Ứng dụng lưu IP sau khi xác thực và nhận trạng thái lớp. Có thể nhập IP khác và kết nối lại. Tùy chọn chạy cùng Windows mặc định tắt.
4. Khi kết nối, Agent có thể chia sẻ màn hình với giáo viên. Nút X thu xuống khay hệ thống, kết nối vẫn hoạt động. Dùng menu khay để mở lại hoặc thoát.
5. Chọn bài, tải đề nếu có, chọn một tệp tối đa 5 MiB rồi xác nhận nộp. Nếu có nhiều tệp, nén trước. Chờ biên nhận có giờ nộp. Khi mất mạng, kiểm tra trạng thái sau khi kết nối lại trước khi thử lại.

## 3. Kiểm tra thủ công

- [ ] Kiểm tra tên máy, quyền Admin, phiên desktop, thư mục lớp trên Z: và khả năng trình chiếu. Thử thông báo, chiếu, gửi tệp, tạo tệp trên Z: và xem sự kiện. Trạng thái sẵn sàng chưa xác nhận cửa sổ chiếu thực sự xuất hiện.
- [ ] Thử khóa ngắn rồi mở lại. Ghi riêng kết quả gõ phím, di chuyển và nhấn bằng touchpad, chuột rời. So sánh quyền thường với Run as administrator. Kiểm tra lại Z: trong đúng phiên chạy ứng dụng vì ánh xạ ổ có thể khác.
- [ ] Giơ tay, hủy, giơ lại và để giáo viên tiếp nhận. Thử ngắt mạng rồi kết nối lại.
- [ ] Nộp một lần, thử nộp tiếp, mở lại từ dashboard. Ngắt mạng khi thay bài và kiểm tra vẫn tải được bản cũ. Nộp lại thành công rồi kiểm tra nội dung mới trong ZIP của lớp.
- [ ] Hết hạn thì chặn lượt mới. Server phải bắt đầu nhận dữ liệu trước hạn và cho phép hoàn tất đến hết 30 giây sau hạn. Thử gia hạn riêng một máy và cả lớp. Với máy đã nộp và hết giờ, cần cả mở lại lượt và gia hạn.
- [ ] Đóng buổi, khởi động lại Server, kiểm tra tải bài. Chỉ thử xóa trên dữ liệu thử. Xóa tệp vẫn giữ biên nhận và không tự cấp lượt mới.

## 4. Dữ liệu và giới hạn

Server lưu danh mục lessons.json và tệp riêng trong `~/Library/Application Support/QuanLyPhongMay/Lessons` trên Mac. Sao lưu cả thư mục khi Server dừng. Chỉ chạy một Server trên kho này. Bài được giữ đến khi giáo viên xóa hoặc thay thế thành công qua lượt nộp lại. Không có lịch sử phiên bản cũ.

Kiểm thử mTLS trên máy cục bộ mô phỏng 1, 10 và 30 kết nối. Cần đo riêng độ trễ hình ảnh và thử giao diện trên Windows thật.
