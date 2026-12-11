---
id: bao-cao-ngan
title: Báo cáo ngắn sau khảo sát bàn giao
---

# Báo cáo ngắn — 06/12/2026

**Đánh giá:** QuanLyPhongMay có khung mạng phù hợp đồ án và đáng tiếp tục phát triển, nhưng chưa đủ minh chứng để nghiệm thu quản lý 30 máy thật.

**Điểm tốt:** UDP discovery, TCP framing đọc đủ byte, JPEG, đồng bộ ghi và hàng đợi giữ frame mới nhất đã có trong code. WorkBuddy báo cáo 34/34 unit test pass; kết quả đó chưa chứng minh hoạt động LAN end-to-end.

**Năm việc cần ưu tiên:**

1. Hoàn thiện capture màn hình, khóa input và thông báo trên OS nghiệm thu: hiện capture thật chỉ có nhánh macOS; khóa/thông báo còn mô phỏng.
2. Chặn xử lý ACK trước xác thực, buộc ACK đúng phiên và lệnh; không bỏ xác thực khi key rỗng ở chế độ triển khai thật.
3. Thêm deadline, gửi lệnh độc lập theo máy, quản lý phiên cũ/mới và watchdog mở khóa không phụ thuộc stream.
4. Phân biệt “phát hiện được”, “điều khiển được”, “ảnh còn mới”, “lệnh đã áp dụng”; không báo tắt máy/đã đọc nếu chưa có bằng chứng.
5. Kiểm thử 1→10→30 máy và lỗi mạng; đo trước khi đổi transport hay tối ưu encoder.

**Lộ trình:** baseline → phiên tin cậy → lệnh chịu lỗi → chức năng OS thật → đo 30 máy → cập nhật hồ sơ nghiệm thu. Test và CI đi cùng từng bước. Giữ UDP Broadcast + JPEG/TCP để đúng môn học.

**Học từ sản phẩm khác:** nguồn chính thức Veyon, LanSchool và NetSupport cho thấy cần chú trọng tương thích cấu hình, chẩn đoán TCP/UDP/firewall và cập nhật thành phần dùng chung. Nguồn và cách áp dụng nằm trong [kế hoạch chi tiết](02-danh-gia-va-ke-hoach-phat-trien.md).

**Định hướng nâng cao:** nhiều phòng/VLAN, truyền file, phát màn hình giáo viên, quản lý ứng dụng/web và thi cử. Không đưa chúng thành yêu cầu bắt buộc của giảng viên.

**Trạng thái phiên này:** đã khảo sát và viết tài liệu; chưa sửa code ứng dụng, chưa triển khai chức năng, chưa nghiệm thu máy thật. Một số kết luận quá mạnh và số liệu ước lượng của WB-01 đã được hiệu chỉnh rõ trong kế hoạch chi tiết.
