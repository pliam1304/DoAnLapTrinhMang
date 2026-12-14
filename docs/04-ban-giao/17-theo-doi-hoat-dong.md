# Theo dõi thư mục lớp học và lịch sử ứng dụng

## Cấu hình trước khi chạy

Build cả Agent và Server từ cùng nhánh. Dùng cấu hình LAN mTLS của [hướng dẫn Mac–UTM](11-macos-server-utm-windows-client.md). Đăng nhập dashboard bằng Host hoặc CoAdmin. Agent chạy trong phiên Windows của học viên có ổ mạng Z đã ánh xạ.

Ví dụ thư mục chia sẻ của lớp có thư mục con riêng cho từng ClientId. Với Windows tên DESKTOP-78339H3, kiểm tra trong PowerShell trước khi chạy Agent.

```powershell
Get-PSDrive -Name Z
$env:PHONGMAY_CLASSROOM_Z_FOLDER = 'host-' + $env:COMPUTERNAME.ToLowerInvariant()
Test-Path (Join-Path 'Z:\' $env:PHONGMAY_CLASSROOM_Z_FOLDER) -PathType Container
```

Kết quả cuối cần là True. Biến trên nhận đường dẫn tương đối trong Z, tối đa tám thành phần. Nếu chưa khai báo, ổ đĩa cục bộ, thư mục sai hoặc đi qua junction, chế độ tệp báo không khả dụng. Mỗi máy nên được cấp quyền ghi riêng thư mục của mình. Khi nhiều người sửa chung thư mục, sự kiện chỉ xác định máy quan sát được thay đổi.

Để tải trực tiếp, gắn cùng thư mục chia sẻ trên Mac. Ví dụ thư mục trên Mac là `/Volumes/LopHoc/host-desktop-78339h3`. Đặt biến ở Terminal chạy Server trỏ tới thư mục cha có quyền đọc.

```bash
export PHONGMAY_CLASSROOM_SHARE_ROOT=/Volumes/LopHoc
zsh scripts/lan-server-macos.sh
```

Trên Windows chạy script ở thư mục dự án, thay IP bằng IPv4 hiện tại của Mac.

```powershell
.\scripts\lan-agent-windows.ps1 -ServerIp 172.16.1.67
```

## Thao tác và ý nghĩa dữ liệu

Mở **Theo dõi hoạt động máy trạm**, chọn máy Windows và một chế độ, sau đó chọn **Bật chế độ**. Mỗi máy chỉ chạy một chế độ tại một thời điểm. Đổi máy trên bảng hoặc thu gọn bảng vẫn duy trì việc ghi. Chọn **Dừng theo dõi** trên từng máy để kết thúc. Sau khi mất kết nối, cần bật lại.

| Chế độ | Dữ liệu và giới hạn |
|---|---|
| Thay đổi tệp lớp học | Theo dõi trực tiếp các tệp ngay trong thư mục đã chọn. Ghi tên và thao tác tạo, sửa, đổi tên hoặc xóa. Thư mục con không được quét đệ quy. Bấm **Tải tệp** để nhận phiên bản hiện tại còn tồn tại trên share Mac, với tên thuộc 100 sự kiện gần nhất của phiên đang kết nối. Tệp đã xóa hoặc đổi tên có thể trả 404. Khi Mac chưa gắn share, học viên có thể gửi bản cần tải bằng `nop-tep`. |
| Hoạt động hiện tại | Windows hỏi học viên trước khi bắt đầu, hiển thị thông báo và nút Dừng trong phiên. Lấy mẫu ứng dụng tiền cảnh mỗi giây và ghi thay đổi giữa hoạt động và nghỉ sau 60 giây không thao tác. Không lưu phím, nội dung gõ hay tiêu đề cửa sổ. |
| Lịch sử ứng dụng | Sau khi người dùng đồng ý, kiểm tra cửa sổ ứng dụng mỗi hai giây. Các cửa sổ cùng tên tiến trình được gộp. Ví dụ Code từ 12h50 đến 12h55 có thời lượng 5 phút, kể cả khi chuyển sang ứng dụng khác. Mốc thời gian tính trong khoảng quan sát. Ứng dụng chạy rất ngắn có thể bị bỏ qua. |

## Thiết kế và kiểm tra

1. Dùng thông báo thay đổi thư mục của hệ điều hành để tránh liệt kê liên tục trên SMB. Gom thay đổi cùng tên trong 250 ms, tối đa 128 tên mỗi lượt. Các lần lưu gần nhau có thể gộp thành một dòng. Khi tràn bộ đệm, kiểm tra thông báo thiếu sự kiện.
2. Dùng gói lệnh `0x0B` và sự kiện `0x0C` qua TCP hiện có. Mã phiên loại bỏ báo cáo trễ khi đổi chế độ. Hàng đợi Agent chứa tối đa 128 báo cáo. Agent có thể bỏ sự kiện khi đường truyền chậm. Chỉ gửi thay đổi trạng thái hoặc khoảng thời gian.
3. Dashboard lấy tối đa 100 sự kiện mỗi hai giây khi mở bảng. Server lưu JSONL theo mã máy đã băm trong `LocalApplicationData/QuanLyPhongMay/Monitoring`. Mỗi dòng có mã phiên, chế độ và sự kiện theo UTC. Khi tệp đạt 8 MiB, Server giữ một bản trước với đuôi `.previous`. Nút **Tải nhật ký JSONL** tải tệp hiện tại. Giờ trên dashboard theo múi giờ trình duyệt.
4. Khi nghiệm thu, kiểm tra Viewer không có quyền điều khiển. Tạo, lưu, đổi tên và xóa một tệp mẫu trên Z, chờ giữa các thao tác và tải trước khi xóa. Thử từ chối, cho phép và dừng tại Windows. Mở Code, chuyển cửa sổ, đóng Code rồi so sánh hai chế độ. Ngắt TCP giữa phiên và kiểm tra khoảng đang mở được kết thúc trong nhật ký.

Các kiểm thử `DriveMonitorTests` dùng thư mục tạm. `MonitorJournalTests` kiểm tra chuyển chế độ, kết thúc khoảng, loại sự kiện trễ và lỗi gửi. Cần kiểm tra riêng với share SMB và hộp thoại Windows tương tác.
