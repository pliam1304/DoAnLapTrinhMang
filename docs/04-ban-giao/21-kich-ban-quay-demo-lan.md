# Kịch bản quay demo | Quản lý phòng máy qua LAN

**Thời lượng 5 phút** · Mac chạy Server và Chrome · Windows trong UTM chạy Agent · Một máy trạm

Mạch chính của video là theo dõi một lệnh từ lúc giáo viên bấm nút đến khi Windows phản hồi. Sau đó dùng chính khung dữ liệu vừa quan sát làm ví dụ giảng bài.

## Chuẩn bị trước khi bấm quay

- Mở dashboard LAN ở chế độ Giám sát. Kiểm tra có đúng một máy UTM trực tuyến, chưa khóa. Lần thử trước Mac dùng 172.20.10.4 và Windows dùng 172.20.10.2. Nếu IP đã đổi, dùng địa chỉ dashboard đang hiển thị.
- Đặt Chrome và UTM cạnh nhau. Chừa khoảng hai phần ba khung hình cho Chrome. Khi đọc nhật ký, phóng lớn Chrome. Quay 1080p, 30 FPS, bật micro và tắt thông báo cá nhân. Ẩn Terminal chứa PIN, đường dẫn chứng chỉ và thông tin chia sẻ tài khoản.
- Trên Windows, mở Notepad với dòng “Kiểm tra bàn phím” và đặt con trỏ cuối dòng. Đảm bảo gõ được trước khi thử khóa. Chạy thử một lần với cửa sổ Windows có tiêu điểm. Nếu khóa cần quyền quản trị, chuẩn bị Agent phù hợp trước khi quay.
- Mở [trang chiếu](demo-lan/Bai-giang.html) bằng Chrome trong tab riêng. Để đáp án ẩn. Chuẩn bị [đề bài](demo-lan/De-bai.txt) trên Mac. Nếu quay phần WPF, chép [bài làm mẫu](demo-lan/Bai-lam.txt) vào Windows trước.
- Thử trước quyền chia sẻ màn hình của Chrome. Chỉ chọn tab bài giảng khi chiếu để tránh hình lặp. Nếu quay bằng công cụ chọn cửa sổ, kiểm tra bản ghi có cả Chrome và UTM.
- Có thể thu từng cảnh riêng. Giữ nguyên đoạn khóa → mở khóa → đối chiếu ACK để người xem theo dõi được tính liên tục.

## 00:00–00:20 | Mở đầu bằng câu hỏi

**Hình** Đặt dashboard cạnh Windows, đưa chuột qua thẻ máy UTM và tên máy.

**Lời thoại**

> Khi em bấm khóa bàn phím trên máy giáo viên, làm sao biết máy học viên đã thực hiện? Trong video này, em sẽ thử trực tiếp trên Windows và đối chiếu phản hồi ở Server. Máy Mac bên trái chạy Server, máy Windows bên phải chạy Agent trong UTM. Hai máy đang kết nối qua mạng LAN.

## 00:20–01:00 | Phát hiện máy và thiết lập kết nối

**Thao tác** Mở **Luồng mạng**, chọn **UDP**, bấm **Quét LAN**. Đợi xuất hiện DISCOVER và ANNOUNCE từ IP Windows rồi bấm **Tạm dừng**. Trỏ vào chiều TX, RX, địa chỉ và số bit. Chuyển sang **TCP**, nhập `Handshake` vào ô tìm kiếm nếu bản ghi vẫn còn. Xóa từ khóa rồi bấm **Tiếp tục**.

**Lời thoại**

> Server phát DISCOVER qua UDP để tìm máy trong mạng. Đây là dòng TX, tức dữ liệu Server đã gửi. Dòng RX cho thấy Server nhận ANNOUNCE từ máy Windows. Sau bước khám phá, Agent kết nối TCP với Server. Khung Handshake mang thông tin định danh máy trạm. Trong cấu hình LAN này, hai đầu xác thực bằng chứng chỉ.

**Khi quay** Nhật ký mới nhất nằm trên cùng. Quét lại không tạo Handshake mới cho một máy đã kết nối. Nếu cần quay lúc khởi động, ghi riêng cảnh Agent kết nối lần đầu. Nếu không thấy ANNOUNCE, kiểm tra LAN trước khi thu lời.

## 01:00–01:30 | Giám sát trực tiếp

**Thao tác** Trở về **Giám sát**. Kéo cửa sổ Notepad trong UTM để thấy ảnh thay đổi. Bấm ảnh để xem riêng, chỉ vào FPS và băng thông nếu đang hiển thị, rồi đóng cửa sổ xem riêng.

**Lời thoại**

> Em di chuyển cửa sổ trên Windows. Hình ảnh trên dashboard thay đổi theo. Giáo viên có thể xem nhiều máy ở dạng lưới, điều chỉnh kích thước ảnh hoặc mở riêng một máy để quan sát rõ hơn.

## 01:30–02:05 | Thử khóa và mở khóa

**Thao tác** Gõ chữ A vào Notepad. Bấm **Khóa** trên thẻ UTM. Sau khi có phản hồi, đưa tiêu điểm về UTM và thử gõ B trong 3–5 giây. Trở về Mac, bấm **Mở khóa** ngay, rồi gõ C trong cùng cửa sổ. Giữ hình khoảng hai giây để người xem đọc kết quả.

**Lời thoại nếu kết quả là AC**

> Trước khi khóa, em gõ được chữ A. Sau khi Agent báo đã khóa, em thử gõ B. Bây giờ em mở khóa và gõ C. Trên màn hình chỉ có A và C. Tiếp theo, em sẽ kiểm tra hai lệnh này trên đường truyền.

**Nếu chữ B vẫn xuất hiện** Mở khóa ngay. Nói “Agent đã phản hồi, nhưng thử nghiệm bàn phím chưa cho kết quả như mong đợi”. Kiểm tra quyền Agent và tiêu điểm UTM trước khi quay lại. Không suy ra kết quả chuột từ thử nghiệm bàn phím.

## 02:05–03:00 | Cảnh trọng tâm — Chứng minh bằng khung TCP

**Thao tác** Mở **Luồng mạng → Khóa, mở khóa và ACK**. Bấm **Tạm dừng**. Chọn mã lệnh ở dòng **Khóa**, tránh chọn dòng **Mở khóa** mới hơn. Khi còn hai dòng, đọc TX trước rồi chỉ sang ACK. Đọc các số của lần quay hiện tại.

**Lời thoại**

> Dòng TX có loại CmdLockInput, mã 0x03. Khung ứng dụng gồm hai byte đánh dấu AA 55, một byte loại gói, bốn byte độ dài và phần dữ liệu. Em cộng bảy byte tiêu đề với số byte dữ liệu rồi nhân tám để ra số bit.
>
> Dòng RX có mã 0x07. Đây là ACK do ứng dụng Agent trả về. Hai dòng có cùng mã lệnh. Kết quả cho biết Agent báo thành công hay thất bại. Khoảng thời gian từ TX đến ACK bao gồm cả xử lý ở Agent. Con số này khác với độ trễ ping.

**Số liệu tham khảo từ lần thử UTM trước** Chỉ dùng khi khớp bản ghi trên video.

| Lệnh | Server gửi | Server nhận ACK | TX → ACK |
|---|---:|---:|---:|
| Khóa | 199 + 7 = 206 B = 1.648 bit | 310 B = 2.480 bit | 38 ms |
| Mở khóa | 200 + 7 = 207 B = 1.656 bit | 304 B = 2.432 bit | 21 ms |

Kích thước trên thuộc khung ứng dụng. Không cộng TLS, TCP/IP hay Ethernet. Tạm dừng chỉ dừng hiển thị. Xóa mã tìm kiếm và bấm **Tiếp tục** trước cảnh sau.

## 03:00–03:35 | Thông báo và xác nhận đã đọc

**Thao tác** Trở lại **Giám sát**. Bấm **Thông báo** trên thẻ UTM. Chọn **Thông báo chung**, nhập “Thực hành 01” và “Hãy tính số bit của khung lệnh khóa vừa quan sát.” Bấm **Phát Thông báo qua TCP**. Quay hộp thoại Windows, xác nhận đã đọc, rồi mở **Thông báo** bên trái để xem kết quả.

**Lời thoại**

> Em gửi câu hỏi thực hành cho máy đang chọn. Khi học viên xác nhận trên Windows, giáo viên kiểm tra được trạng thái đã đọc trên dashboard. Việc gửi lệnh và việc người dùng xác nhận là hai mốc riêng.

## 03:35–04:15 | Chiếu bài giảng

**Thao tác** Bấm **Chiếu màn hình**, chọn tab “Thực hành 01 · Khung dữ liệu TCP”. Quay cả tab nguồn và cửa sổ nhận trên UTM. Bấm **Hiện đáp án**, chờ phía Windows đổi theo rồi bấm **Dừng chiếu** trên dashboard.

**Lời thoại**

> Bây giờ em đổi chiều truyền hình ảnh. Giáo viên đang chia sẻ một tab bài giảng cho Windows. Với ví dụ có 199 byte dữ liệu và bảy byte tiêu đề, tổng cộng là 206 byte, tương đương 1.648 bit. Khi em hiện đáp án, máy học viên cũng nhận được hình mới.

**Điểm cần thấy** Cửa sổ bên Windows phải hiện nội dung và thay đổi theo. Nếu chỉ thấy số máy nhận trên Mac, chưa đủ để khẳng định hình đã hiển thị.

## 04:15–04:45 | Phát đề

**Thao tác** Chọn **Chuyển tệp**, chọn `De-bai.txt` và bấm **Gửi tới cả lớp** khi chỉ có UTM trong phòng. Trên Windows, mở tệp theo đường dẫn Agent báo “Đã lưu” hoặc từ danh sách tệp nhận của WPF. Quay rõ câu hỏi trong tệp.

**Lời thoại**

> Em gửi tệp đề bài qua kết nối của phòng máy. Đây là tệp vừa được lưu ở phía Windows. Em mở trực tiếp để đối chiếu nội dung với bài giảng vừa chiếu.

## 04:45–05:00 | Kết thúc

**Hình** Trở về **Giám sát**, chỉ vào máy UTM trực tuyến và trạng thái đã mở khóa.

> Qua phần demo, em đã minh họa cách UDP hỗ trợ tìm máy và cách TCP truyền lệnh, hình ảnh cùng tệp. Với lệnh khóa, em có thể đối chiếu thao tác trên Windows với đúng phản hồi mà Server ghi nhận.

## Cảnh mở rộng 90 giây | Chỉ quay khi UTM chạy ứng dụng WPF

Chèn trước đoạn kết để có video 6 phút 30 giây. Mở WPF thay cho Agent dòng lệnh, tránh chạy đồng thời hai Agent trên cùng máy. Kiểm tra từ trước khả năng chạy bản ứng dụng trên Windows UTM của bạn.

| Thời lượng | Thao tác | Lời thoại |
|---|---|---|
| 0–20 giây | Mac → **Lớp học → Tạo buổi học**. Đặt tên “Thực hành TCP”, thêm bài “Tính kích thước khung”, đính kèm đề, chọn hạn sau 10 phút. | “Giáo viên giao bài có thời hạn và theo dõi tiến độ theo từng máy trạm.” |
| 20–40 giây | Windows → **Tải đề bài → Giơ tay xin hỗ trợ**. Mac → **Tiếp nhận → Hoàn tất**. | “Máy cần hỗ trợ xuất hiện trong hàng đợi để giáo viên tiếp nhận.” |
| 40–65 giây | Windows → **Chọn tệp → Bai-lam.txt → Nộp bài**. Xác nhận, đợi hiện giờ nộp. | “Chỉ sau khi Server xác nhận lưu bài, máy học viên mới hiển thị biên nhận.” |
| 65–90 giây | Mac → **Tiến độ từng máy → Tải bài**. Mở nội dung. Chỉ vào **Mở lại** và **Gia hạn**. | “Mỗi máy có một lượt nộp. Giáo viên có thể cấp thêm lượt hoặc gia hạn. Bài cũ được giữ đến khi bài thay thế lưu thành công.” |

**Trước khi dừng quay** Kiểm tra máy đã mở khóa, đã dừng chiếu, nhật ký tiếp tục cập nhật. Không cần thử tắt máy, xóa bài hoặc hiển thị khóa bí mật trong video.
