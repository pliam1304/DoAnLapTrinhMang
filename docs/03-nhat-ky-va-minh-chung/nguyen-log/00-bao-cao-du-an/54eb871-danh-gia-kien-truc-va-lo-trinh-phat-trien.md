---
title: "Đánh giá kiến trúc hệ thống Nega và Lộ trình phát triển cho phòng máy LAN 15–30 thiết bị"
commit: 54eb871d1c78376d424903039b715378427ce783
date: 2026-11-20
author: Cao Khôi Nguyên (`Nguyen06-CSE`)
status: Báo cáo đánh giá tại mốc commit
---

# Đánh giá kiến trúc hệ thống Nega và Lộ trình phát triển cho phòng máy LAN 15–30 thiết bị

> **Thông tin mốc đánh giá**
>
> * **Commit:** `54eb871d1c78376d424903039b715378427ce783` — `docs: hoan thien bo tai lieu ky thuat Docusaurus, Unit Test va GitHub Pages` (2026-11-20).
> * **Phạm vi hệ thống:** `Nega.Common`, `Nega.Server`, `Nega.Agent`, `Nega.Tests`, `website/` (Docusaurus).
> * **Bối cảnh mục tiêu:** phòng thực hành 15–30 máy tính để bàn trong mạng LAN nội bộ, ưu tiên Gigabit Ethernet, vận hành theo mô hình tự chủ tại chỗ (on-premise).

## Tóm tắt điều hành

Xét trên quy mô 15–30 máy tính để bàn trong mạng cục bộ (LAN), Nega sở hữu một nền tảng kiến trúc mạng lõi đi đúng hướng và linh hoạt ở hai điểm then chốt: cơ chế kết nối TCP ngược chiều từ máy trạm về máy chủ (Agent → Server `:8888`) tương đồng với triết lý gọn nhẹ của Epoptes, và giao diện quản trị Web Dashboard thuần trình duyệt (`:5050`) giúp không cần cài đặt ứng dụng điều khiển chuyên biệt trên máy giảng viên như Veyon Master, LanSchool Classic hay NetSupport School Tutor.

Tuy nhiên, khi đối chiếu với các chuẩn mực phổ biến gồm Veyon, LanSchool (Classic & Air), NetSupport School và Epoptes, Nega hiện bộc lộ bốn điểm nghẽn trọng yếu cần giải quyết trước khi mở rộng tính năng:

1. **Truyền ảnh toàn khung (full-frame JPEG)** gây dư thừa băng thông và áp lực cấp phát bộ nhớ ở chế độ Zoom HD.
2. **Web Polling 450 ms** làm giảm độ mượt và nhân đôi lưu lượng xuất khi có nhiều quản trị viên.
3. **Kết nối TCP `:8888` chưa mã hóa**, kèm lớp khóa màn hình chưa chạm tới tầng Session/Driver của hệ điều hành.
4. **Thiếu vắng các tính năng sư phạm cốt lõi**: chiếu màn hình 1-tới-N (Broadcast/Demo), điều khiển chuột phím từ xa (Remote Control), gửi/thu bài tập và Wake-on-LAN.

### Cơ sở đánh giá và ranh giới của số liệu

Hiện chưa có phép đo chuẩn hóa độc lập nào đặt Nega, Veyon, LanSchool và NetSupport School trên cùng một phần cứng phòng máy để so sánh trực tiếp mức tiêu thụ tài nguyên. Các thông số về đối thủ trong báo cáo được tổng hợp từ tài liệu kỹ thuật chính thức của nhà phát triển; còn các chỉ số băng thông, tốc độ khung hình và cấp phát bộ nhớ của Nega được xác lập từ **mô hình tính toán định lượng dựa trên tham số thiết kế của hệ thống** cho kịch bản 15 và 30 máy trạm. Những con số này là ước tính phục vụ thiết kế, không phải kết quả đo thực tế — cần đối chiếu lại bằng các phiên đo `BENCH-*` tại [`../05-do-dac-va-du-lieu/bao-cao-do-dac.md`](../05-do-dac-va-du-lieu/bao-cao-do-dac.md) trước khi công bố như số liệu thực nghiệm.

Lộ trình phát triển được thiết kế riêng cho mô hình phòng thực hành 15–30 desktop nối dây LAN (ưu tiên Gigabit Ethernet), tránh phụ thuộc vào hạ tầng đám mây bên ngoài như LanSchool Air nhằm giữ trọn lợi thế tự chủ tại chỗ (on-premise), độ trễ thấp và không phát sinh chi phí thuê bao máy chủ.

---

## 1. So sánh kiến trúc Nega với các nền tảng quản lý phòng máy tiêu biểu

Các phần mềm quản lý phòng máy hiện nay chia thành hai trường phái kiến trúc rõ rệt: vận hành cục bộ trong mạng LAN (Veyon, LanSchool Classic, NetSupport School, Epoptes) và điều phối qua dịch vụ đám mây (LanSchool Air). Nega kết hợp luồng kết nối ngược siêu nhẹ kiểu Epoptes với giao diện điều khiển Web Dashboard giống LanSchool Air, nhưng giữ toàn bộ luồng dữ liệu nằm gọn trong mạng LAN nội bộ như LanSchool Classic và Veyon.

**Ưu thế kiến trúc nổi bật nhất** của Nega là lựa chọn Reverse Outbound Connect (Agent → Server `:8888`) kết hợp gói khám phá UDP `:9999` ký số HMAC-SHA256 và tham số dự phòng `--server`. Trong môi trường phòng máy sinh viên, cả Veyon (mở cổng Inbound TCP `11100` và `11400`), LanSchool Classic (mở TCP `796`, `11796` và UDP `1053`, `2426` giữa máy giáo viên và học sinh) lẫn NetSupport School (mở cổng `5405` TCP/UDP) đều đòi hỏi cấu hình ngoại lệ tường lửa trên từng máy trạm và dễ gặp sự cố khi IP máy trạm thay đổi qua DHCP hoặc khi Windows Firewall phân loại nhầm mạng thành Public. Ngược lại, Epoptes áp dụng mô hình kết nối ngược (`epoptes-client` chủ động gọi về daemon `epoptes-server` qua cổng `789`), nhờ đó tiêu thụ dưới 1 MB RAM trên máy khách và vượt qua tường lửa cục bộ lẫn NAT một cách tự nhiên. Việc Nega đi theo hướng kết nối ngược này giúp triệt tiêu phần lớn chi phí cấu hình tường lửa phía máy trạm cho phòng máy 15–30 desktop.

**Điểm khác biệt quyết định hiệu suất truyền hình ảnh** lại nằm ở giao thức hiển thị. Veyon sử dụng nhân UltraVNC chạy giao thức RFB (Remote Framebuffer, RFC 6143), gửi các hình chữ nhật cập nhật đúng vùng màn hình thay đổi (dirty-rectangle updates) với bộ nén Tight/JPEG/Zlib và chế độ quét raster thưa (turbo mode) để giảm tải CPU. LanSchool Classic sử dụng giao thức remote desktop riêng tối ưu cho LAN, trong khi NetSupport School tách kênh UDP `5421` hỗ trợ Multicast/Broadcast cho tính năng chiếu màn hình giáo viên và phân phối tệp tin. Trong khi đó, Nega hiện nén và truyền toàn bộ khung hình JPEG (`0x02 ScreenFrame`) ở mọi chu kỳ quét, chưa tận dụng tính chất thay đổi cục bộ của giao diện desktop khi sinh viên đọc tài liệu hoặc viết mã.

### Bảng đối chiếu kỹ thuật

| Tiêu chí kỹ thuật | Nega (Hiện tại) | Veyon (Mã nguồn mở) | LanSchool Classic / Air | NetSupport School | Epoptes (Mã nguồn mở) |
|---|---|---|---|---|---|
| **Mô hình kết nối** | Agent kết nối ngược về Server trung tâm | Master kết nối trực tiếp tới từng Service máy trạm | Classic: P2P LAN hoặc qua LCS Server; Air: Cloud lưu trữ ngoài | Tutor kết nối Student hoặc qua Name & Connectivity Server | Client kết nối ngược về Daemon trung tâm |
| **Cổng mạng chính** | UDP `9999`, TCP `8888`, HTTP `5050` | TCP `11100` (Server), `11200` (VNC nội bộ), `11300`, `11400` (Demo) | Classic: TCP `796`, `11796`, UDP `1053`, `2426`; Air: TCP `80/443`, UDP `3478` | TCP/UDP `5405`, UDP `5421` (Multicast), WoL `7/9`, `443`, `37777` | TCP `789` (Daemon), Unix Socket nội bộ, VNC x11vnc |
| **Giao thức truyền màn hình** | Khung nhị phân `0xAA 0x55` + JPEG toàn khung thuần C# | RFB (UltraVNC): vùng thay đổi (rectangles), Tight/JPEG, Turbo raster | Classic: giao thức riêng qua LAN; Air: TLS qua TCP `80/443` và UDP `3478` | Giao thức riêng tối ưu LAN + UDP Multicast cho Broadcast Show | `x11vnc -connect` (giám sát) và `x11vnc -viewonly` (chiếu màn hình) |
| **Giao diện điều khiển** | Web Dashboard HTTP (`:5050`), 3 vai trò RBAC | Ứng dụng native đa nền tảng + WebAPI bổ trợ | Classic: app native Win/Mac; Air: Web browser đa thiết bị | Ứng dụng Tutor Windows/Touch + App di động Tutor Assistant | Ứng dụng GTK trên Linux hỗ trợ nhiều GUI cùng nối vào daemon |
| **Xác thực & Bảo mật** | HMAC-SHA256 cho UDP; Cookie HttpOnly cho Web; TCP chưa mã hóa | Cặp khóa bất đối xứng (Public/Private Key) hoặc Logon OS, LDAP/AD | Classic: mật khẩu kênh/kết nối; Air: mã hóa TLS toàn trình | Mật khẩu cấu hình, kiểm soát truy cập theo phòng và quyền Tutor | Xác thực qua quyền sở hữu nhóm Unix `epoptes` trên socket |
| **Độ sâu khóa màn hình** | Lớp phủ UI + cờ trạng thái (tự nhả sau 30s mất kết nối) | Driver Interception chặn `Ctrl+Alt+Del`, ẩn Taskbar/Desktop | Blank screen, khóa bàn phím/chuột, chặn Task Manager | Blank screen, khóa phím/chuột hoặc khóa phiên đăng nhập (Workstation Lock) | Script hệ thống `lock_screen.py` chạy dưới quyền hệ thống/systemd |
| **Nền tảng hỗ trợ** | Windows, macOS (.NET 8) | Windows, Linux, macOS | Classic: Win/Mac; Air: Win, Mac, Chromebook | Windows, Android, iOS | Chủ yếu Linux (X11; đang phát triển cho Wayland) |

---

## 2. Phân tích hiệu năng và điểm nghẽn của Nega ở quy mô 15–30 máy trạm LAN

Để đánh giá sức chịu tải của Nega trên phòng máy 15 và 30 desktop, mô hình định lượng khảo sát đồng thời cả luồng đẩy vào Agent → Server (`:8888`) lẫn luồng xuất ra Server → Web Dashboard (`:5050`). Giả định kích thước đầu ra của `SimpleJpegEncoder` đạt trung bình **25 KB** cho khung hình Grid View (`480×270`, chất lượng `45%`, `3 FPS`) và **90 KB** cho khung hình Zoom HD (`960×540`, chất lượng `75%`, `10 FPS`), kết hợp hệ số phụ tải giao thức `1,04` (tương ứng header 7 byte của `PacketFramer` và ~54 byte header TCP/IP trên mỗi phân đoạn MSS 1.460 byte). Băng thông trên đường truyền (Mbps) cho $N$ máy đồng nhất được xác định theo biểu thức:

$$
B = \frac{N \times S_{\text{KB}} \times 1024 \times 8 \times F \times 1{,}04}{10^6}
$$

Trong đó $S_{\text{KB}}$ là kích thước khung hình trung bình (KB) và $F$ là tần số khung hình (FPS); đối với kịch bản hỗn hợp, tổng băng thông bằng tổng của $(N - 1)$ máy chạy Grid cộng với 1 máy chạy Zoom HD.

### Bảng chỉ số hiệu năng mô hình hóa

| Chỉ số hiệu năng mô hình hóa | 15 máy trạm | 30 máy trạm (1 Viewer) | 30 máy trạm (Host + 1 CoAdmin) | Ghi chú phương pháp tính |
|---|---|---|---|---|
| Lưu lượng vào Server — Tất cả Grid (3 FPS) | 9,22 Mbps (9,58 Mbps trên dây) | 18,43 Mbps (19,17 Mbps trên dây) | 18,43 Mbps (19,17 Mbps trên dây) | 45 khung/s (15 máy) và 90 khung/s (30 máy) |
| Lưu lượng vào Server — Hỗn hợp (1 Zoom + còn lại Grid) | 15,97 Mbps (16,61 Mbps trên dây) | 25,19 Mbps (26,20 Mbps trên dây) | 25,19 Mbps (26,20 Mbps trên dây) | 52 khung/s (15 máy) và 97 khung/s (30 máy) |
| Băng thông tiết kiệm được nhờ gửi byte thô thay Base64 | 3,07 Mbps (ở chế độ Grid) | 6,14 Mbps (ở chế độ Grid) | 6,14 Mbps (ở chế độ Grid) | Base64 làm tăng kích thước thêm 33,3% |
| Mức tương đương nếu dùng Dirty-Rect (10% thay đổi) | 0,92 Mbps (Grid) | 1,84 Mbps (Grid) | 1,84 Mbps (Grid) | Giả định trung bình 10% diện tích màn hình biến đổi |
| Lưu lượng Metadata Polling (450 ms = 2,22 Hz) | 96,9 Kbps | 190,2 Kbps | 380,4 Kbps | 350 byte JSON/máy + 200 byte khung bao |
| Lưu lượng ảnh xuất ra Dashboard (`:5050`) | 13,84 Mbps | 20,76 Mbps | 41,52 Mbps | Grid cập nhật ở nhịp poll 2,22 Hz + Zoom 10 FPS |
| **Tổng tải NIC trên Server (Vào + Ra hỗn hợp)** | **30,45 Mbps** | **46,96 Mbps** | **67,72 Mbps** | Cộng gộp cả luồng Inbound `:8888` và Outbound `:5050` |

Kết quả mô hình hóa cho thấy ở quy mô 15–30 máy, băng thông không làm nghẽn mạng LAN dây Gigabit (1.000 Mbps), nhưng lại tạo ra tổng tải card mạng (NIC) bất đối xứng khá cao trên Server khi có nhiều người xem Dashboard đồng thời, và gây áp lực cấp phát bộ nhớ lớn trên máy trạm ở chế độ Zoom HD.

**Phân tích độ nhạy** cho phòng 30 máy (29 Grid + 1 Zoom) khi nội dung màn hình sinh viên chứa nhiều chữ chi tiết hoặc đồ họa phức tạp — khiến dung lượng ảnh Grid dao động 15–40 KB và Zoom dao động 60–130 KB — cho thấy băng thông payload đẩy vào cổng `:8888` trải dài trong khoảng **15,61–39,16 Mbps**. Dải lưu lượng này vận hành thoải mái trên switch dây 1 Gbps, nhưng sẽ tiến sát ngưỡng bão hòa nếu Server kết nối qua cổng 100 Mbps (Fast Ethernet) hoặc Wi-Fi chia sẻ khi phải phục vụ thêm 2 người xem Dashboard (tổng tải NIC lên tới 67,72 Mbps ở mức ảnh trung bình và cao hơn nữa khi ảnh phức tạp). Thực tế này lý giải vì sao tài liệu quản trị của Veyon khuyến nghị hạ tầng Gigabit Ethernet ngay khi phòng máy vượt mốc 10 thiết bị.

**Điểm nghẽn đáng ngại hơn băng thông mạng lại nằm ở CPU và áp lực thu gom rác (Garbage Collector) trên `Nega.Agent`.** Một khung hình Zoom HD `960×540` ở định dạng 32-bit BGRA có kích thước thô **2.025,0 KB** (20,74 MB/giây ở 10 FPS) và phải phân tách thành **8.160 khối DCT 8×8** mỗi khung, tức **81.600 phép biến đổi DCT 2D mỗi giây**. Nếu bộ chụp màn hình và `SimpleJpegEncoder` cấp phát mảng `byte[]` cùng các vùng đệm YCbCr mới cho từng khung mà không tái sử dụng từ pool, một Agent ở chế độ Zoom sẽ tạo ra **41,61 MB/giây rác bộ nhớ** (so với 3,13 MB/giây ở chế độ Grid), dễ gây các đợt tạm dừng GC làm giật ứng dụng sinh viên đang mở. Ngoài ra, trên Windows, phương pháp chụp màn hình bằng GDI (`BitBlt`) phải đi qua một luồng lệnh dùng chung cho toàn hệ thống ứng dụng, làm tích tụ chi phí chuyển đổi ngữ cảnh CPU và GPU so với các đường dẫn đồ họa trực tiếp.

**Ở chiều giao diện**, cơ chế HTTP Polling 450 ms (2,22 Hz) trên Dashboard `:5050` làm giảm hiệu quả của kênh Zoom HD: trong khi Agent mất công nén và đẩy ảnh ở tốc độ 10 FPS (mỗi 100 ms), trình duyệt chỉ đồng bộ trạng thái mỗi 450 ms; nếu trình duyệt tải lại toàn bộ 30 ảnh thumbnail theo nhịp 2,22 Hz mà không giữ luồng đẩy liên tục, máy chủ phải xử lý **66,7 HTTP Request ảnh/giây**, tiêu tốn khoảng **330,7 Kbps chỉ riêng cho phần HTTP Header**.

---

## 3. Đánh giá lỗ hổng bảo mật, độ bền hệ điều hành và khoảng trống tính năng

### 3.1. Hạn chế của khóa màn hình ở tầng người dùng và rào cản Session 0

Khi nhận lệnh `0x03 CMD_LOCK_INPUT`, `Nega.Agent` hiện cập nhật cờ `_isLocked = true` và vẽ lớp phủ "NEGA SECURITY LOCK". Nếu cơ chế này chỉ hoạt động như một tiến trình người dùng thông thường, sinh viên hoàn toàn có thể nhấn `Ctrl+Alt+Del` (Secure Attention Sequence — SAS) để gọi Task Manager và kết thúc tiến trình Agent. Để khắc phục tình trạng này, Veyon phải cài đặt driver Interception ở tầng nhân nhằm chặn các tổ hợp phím đặc biệt như `Ctrl+Alt+Del` trước khi hệ điều hành xử lý, kết hợp tùy chọn ẩn thanh Taskbar, Start Menu và Desktop.

Nếu nâng cấp `Nega.Agent` thành Windows Service để tự khởi chạy cùng máy và khóa được ngay từ màn hình đăng nhập, hệ thống sẽ đối mặt với cơ chế **Session 0 Isolation** và **UIPI** (User Interface Privilege Isolation) của Windows. Một Service chạy ở Session 0 không thể trực tiếp hiển thị hộp thoại cảnh báo `0x05 CMD_ALERT` hay tương tác giao diện trên màn hình của người dùng (Session 1+), mà buộc phải tách kiến trúc tương tự cặp Veyon Service + Veyon Server: dùng `WTSSendMessage` cho thông báo hoặc `CreateProcessAsUser` để khởi chạy tiến trình phụ trợ bên trong phiên đăng nhập người dùng.

Trên macOS (nhất là các bản mới từ Sequoia đến macOS 26 và bản thử nghiệm 27.3), các tiến trình nền dạng LaunchAgent/LaunchDaemon không tự động sở hữu quyền TCC; việc dùng `CGEventTap` để chặn phím chuột (`PostEvent`) hay chụp màn hình đòi hỏi kiểm tra trạng thái quyền qua `CGPreflightScreenCaptureAccess()` và `AXIsProcessTrusted()`, đồng thời đối mặt với việc bộ nhớ đệm quyền TCC có thể bị cũ sau khi cập nhật ứng dụng và các ràng buộc khắt khe hơn về quyền bỏ qua bảo vệ hệ thống trên macOS mới.

### 3.2. Bề mặt tấn công trên kênh TCP và HTTP trong mạng LAN dùng chung

Nega đã giải quyết tốt ba điểm nhạy cảm: xác thực gói khám phá UDP `:9999` bằng HMAC-SHA256 (`NEGA_CLUSTER_KEY`), chống Shell Injection ở lệnh tắt máy qua `SanitizeShutdownComment`, và bảo vệ Cookie Web bằng thuộc tính `HttpOnly` / `SameSite=Strict`. Tuy nhiên, kênh truyền dữ liệu chính TCP `:8888` hiện truyền JSON và JPEG dạng bản rõ, chưa có lớp mã hóa TLS hay bước xác thực mật mã hai chiều ở tầng TCP. Trong mạng phòng máy dùng chung, một máy trạm có thể nghe lén lưu lượng LAN hoặc giả mạo gói `0x01 Handshake` / `0x07 ACK` gửi vào cổng `:8888`.

Tương tự, Web Dashboard `:5050` nếu chạy HTTP thuần mà không bọc HTTPS sẽ khiến Cookie phiên 8 giờ của Host hoặc CoAdmin có nguy cơ bị đánh cắp khi giảng viên điều khiển qua Wi-Fi lớp học. So sánh với chuẩn công nghiệp, Veyon áp dụng xác thực thử thách – phản hồi bằng cặp khóa công khai/khóa bí mật cho mỗi kết nối, còn LanSchool Air mã hóa toàn trình bằng TLS.

### 3.3. Khoảng trống tính năng so với nhu cầu thực tế của lớp học 15–30 máy

Đối chiếu với bốn phần mềm chuẩn mực (Veyon, LanSchool, NetSupport School, Epoptes), Nega hiện đáp ứng trọn vẹn nhóm **Giám sát thụ động và kỷ luật cơ bản** (xem lưới, phóng to, khóa máy kèm cơ chế tự nhả an toàn, phát thông báo có xác nhận đọc `ALERT_READ`, tắt máy đếm ngược). Tuy nhiên, giảng viên tại phòng thực hành 15–30 desktop thường xuyên cần bốn nhóm tính năng tương tác mà Nega chưa có:

1. **Chiếu màn hình giảng viên tới cả lớp (Demo / Broadcast Mode)** — tính năng đứng đầu về tần suất sử dụng trong giảng dạy thực hành. Về mặt kỹ thuật mạng, nếu Server phát 30 luồng TCP Unicast riêng biệt ở chuẩn Zoom HD (`960×540`, `10 FPS`, ~7,37 Mbps/luồng theo mô hình), tổng lưu lượng chiều ra sẽ đạt khoảng **221 Mbps** (30 × 7,37 Mbps), dễ gây nghẽn cổ chai nếu phòng máy dùng Wi-Fi hoặc switch 100 Mbps.
2. **Điều khiển chuột và bàn phím từ xa (Remote Control 1-tới-1)** — cho phép giảng viên chuyển từ chế độ chỉ xem sang chia sẻ điều khiển ngay trong khung Zoom HD để sửa bài trực tiếp cho sinh viên như NetSupport School hay Veyon.
3. **Phân phối và thu thập tệp tin (File Distribute & Collect)** — đẩy đề thi xuống 30 máy và gom bài làm tự động có gắn tên máy trạm khi hết giờ.
4. **Bật máy hàng loạt bằng Wake-on-LAN** — dựa trên gói Magic Packet 102 byte gửi qua UDP cổng `7` hoặc `9` tới địa chỉ Broadcast nội mạng, kết hợp sắp xếp lưới theo sơ đồ chỗ ngồi vật lý và nút Giơ tay / Báo hỗ trợ từ phía sinh viên.

---

## 4. Lộ trình phát triển đề xuất cho Nega tối ưu cho 15–30 máy LAN

Thay vì mở rộng Nega thành hệ thống quản trị doanh nghiệp phụ thuộc Active Directory hay máy chủ đám mây, lộ trình nâng cấp nên phát huy tối đa kiến trúc 3 phân hệ gọn nhẹ trên .NET 8 & C# 12, không phụ thuộc thư viện native phức tạp, và tập trung giải quyết dứt điểm trải nghiệm phòng máy 15–30 desktop trong cùng một phân đoạn mạng LAN.

### Giai đoạn 1 — Tối ưu lõi hiệu năng, giao tiếp thời gian thực và bảo mật LAN

Ưu tiên hàng đầu là xử lý điểm nghẽn bộ nhớ trên `Nega.Agent` và độ trễ Web trên `Nega.Server`.

* Bộ mã hóa `SimpleJpegEncoder` cần được viết lại theo hướng **không cấp phát mới trên mỗi khung hình** bằng cách mượn vùng đệm từ `ArrayPool<byte>.Shared`, thao tác trên `Span<byte>` và tận dụng tập lệnh vector SIMD (`System.Runtime.Intrinsics`) của .NET 8 để tăng tốc bước chuyển đổi màu YCbCr và 2D DCT 8×8, qua đó triệt tiêu mức rác 41,61 MB/giây ở chế độ Zoom HD.
* Agent nên bổ sung bước **kiểm tra sai khác nhanh trên buffer màn hình** (chia lưới khối hoặc so sánh băm từng vùng); khi màn hình đứng yên hoặc chỉ thay đổi khoảng 10% diện tích như lúc sinh viên đọc đề hay gõ code, lưu lượng trung bình của 30 máy ở chế độ Grid có thể giảm tới 90% (từ 18,43 Mbps xuống mức tương đương 1,84 Mbps).
* Trên Windows, cần ưu tiên dùng API chụp màn hình **DXGI Desktop Duplication** và giữ GDI `BitBlt` làm phương án dự phòng để giảm chi phí ngữ cảnh CPU/GPU.
* Trên `Nega.Server`, thay thế HTTP Polling 450 ms bằng **ASP.NET Core SignalR (WebSockets) hoặc Server-Sent Events (SSE)** cho metadata JSON kết hợp luồng HTTP MJPEG / WebSocket nhị phân cho khung hình sẽ giúp Zoom HD đạt độ mượt 10 FPS thực sự thay vì bị khựng ở nhịp 450 ms. Cách thiết kế dùng chung một tham chiếu vùng đệm khung hình `ReadOnlyMemory<byte>` trên Server để đẩy tới tất cả phiên trình duyệt cũng giữ cho tải xuất ra không làm tăng chi phí xử lý khi có cả Host và CoAdmin cùng giám sát.
* Về an ninh mạng LAN, cần bọc kết nối TCP `:8888` bằng `SslStream` (**TLS 1.3**) kèm xác thực token dẫn xuất từ `NEGA_CLUSTER_KEY` ngay trong gói `0x01 Handshake`, đồng thời bật HTTPS nội bộ cho cổng `:5050` để bảo vệ Cookie phiên làm việc.
* Về độ bền khóa màn hình trên Windows, cần tách `Nega.Agent` thành **mô hình dịch vụ kép**: Windows Service chạy ở Session 0 (tự khởi chạy cùng máy, giám sát và hồi phục tiến trình) kết hợp Helper Process chạy trong phiên người dùng qua `CreateProcessAsUser`. Khi nhận `0x03 CMD_LOCK_INPUT`, hệ thống kết hợp lớp phủ khóa đầu vào với chính sách hạn chế Task Manager hoặc driver lọc đầu vào (tương tự cơ chế Interception của Veyon và tính năng giới hạn Task Manager của LanSchool Classic), nhưng luôn gắn chặt với bộ đếm an toàn `FailSafeAutoUnlockSeconds` (30 giây) để tự động gỡ bỏ hoàn toàn nếu mất kết nối với Server.
* Trên macOS, Agent cần gọi kiểm tra `CGPreflightScreenCaptureAccess()` và `AXIsProcessTrusted()` ngay lúc khởi động để cảnh báo quản trị viên cấp quyền trước khi vào ca thi.

### Giai đoạn 2 — Bổ sung bộ tính năng sư phạm thiết yếu cho phòng thực hành

Khi lõi truyền tải đã mượt và bảo mật, Nega nên mở rộng bảng mã `PacketType` trên chính kênh TCP `:8888` để bổ sung bốn tính năng tương tác trực tiếp.

* **Điều khiển từ xa 1-tới-1** ngay trong ô Zoom HD trên Dashboard: trình duyệt gửi tọa độ chuột chuẩn hóa và mã phím qua SignalR xuống Server rồi chuyển qua socket TCP `NoDelay = true` tới Agent để giả lập thao tác qua `SendInput` (Windows) hoặc `CGEventPost` (macOS), giúp giảng viên chuyển đổi tức thì giữa chế độ chỉ xem và hỗ trợ trực tiếp.
* **Chiếu màn hình giảng viên 1-tới-30 (Demo / Broadcast Mode)** thiết kế theo cơ chế lai cho mạng LAN để tránh ngưỡng nghẽn ~221 Mbps của 30 luồng Unicast. Hình ảnh màn hình máy Host được nén **một lần duy nhất** trên Server ở chuẩn `960×540 @ 10 FPS` (~7,37 Mbps theo mô hình): nếu mạng LAN cho phép truyền quảng bá, Server phân mảnh và phát qua **UDP Multicast** (tương tự kênh `5421` của NetSupport School) để cả 30 máy trạm cùng nhận chỉ với một luồng ~7,37 Mbps trên toàn switch; nếu hệ thống phát hiện mạng đang cô lập thiết bị (chế độ `--server`), Server tự động chuyển sang phát **TCP Unicast** dùng chung một mảng byte nén và áp dụng giới hạn băng thông thích ứng (tương tự tùy chọn Bandwidth limit của Veyon Demo Server).
* **Phân phối và thu thập tệp tin** truyền theo từng khối nhỏ (ví dụ 64 KB) đi qua `SemaphoreSlim(1, 1)` xen kẽ với gói `ScreenFrame` và `PingPong` để tránh làm đứt nhịp giám sát khi gửi đề thi hoặc thu bài có gắn tên máy trạm.
* **Wake-on-LAN**: bổ sung trường `macAddress` vào gói `ANNOUNCE` và lưu danh sách máy đã biết vào tệp cấu hình/SQLite cục bộ trên Server để kích hoạt WoL; chỉ với một thao tác trên Dashboard, Server gửi Magic Packet 102 byte qua UDP cổng `9` tới địa chỉ Subnet Directed Broadcast để đánh thức toàn bộ 15–30 máy đang tắt trước giờ học.

### Giai đoạn 3 — Tối ưu trải nghiệm lớp học, kiểm tra thi cử và ghép nối di động

* **Mobile CoAdmin**: tận dụng trực tiếp bộ sinh mã QR Code SVG offline chuẩn ISO/IEC 18004 sẵn có trong dự án; giảng viên dùng điện thoại hoặc máy tính bảng quét mã QR trên màn hình Server để đăng nhập nhanh vào giao diện Web `:5050` tối ưu cho cảm ứng, mang lại sự linh hoạt di chuyển quanh lớp tương tự Tutor Assistant của NetSupport School mà không phải phát triển ứng dụng di động riêng.
* **Sơ đồ lớp**: Web Dashboard hỗ trợ kéo-thả sắp xếp vị trí các ô màn hình khớp với sơ đồ bàn máy thực tế và nhận tín hiệu giơ tay xin hỗ trợ từ Agent.
* **Exam Mode**: tích hợp hai tiện ích chuẩn bị bài giảng gồm Mở đồng loạt trang web / Khởi chạy ứng dụng cùng danh sách đóng tiến trình ngoài luồng phục vụ các buổi thi thực hành.

### Bảng tổng hợp lộ trình

| Giai đoạn | Hạng mục nâng cấp trọng tâm | Giải pháp kỹ thuật trên .NET 8 / C# 12 | Tác động kỳ vọng với 15–30 máy LAN | Mức ưu tiên |
|---|---|---|---|---|
| Giai đoạn 1 | Thay Polling 450 ms bằng Push thời gian thực | ASP.NET Core SignalR + luồng MJPEG / WebSocket nhị phân | Triệt tiêu độ trễ 450 ms ở Zoom HD; tránh nhân đôi công việc khi có CoAdmin | Rất cao |
| Giai đoạn 1 | Tối ưu nén ảnh, bộ nhớ và chụp màn hình | `ArrayPool<byte>`, SIMD DCT, bỏ qua vùng tĩnh, DXGI | Triệt tiêu rác GC ~41,6 MB/s; giảm tới 90% lưu lượng khi chỉ 10% màn hình đổi | Rất cao |
| Giai đoạn 1 | Mã hóa kênh TCP và gia cố khóa máy | `SslStream` TLS 1.3 trên `:8888`, HTTPS `:5050`, Service + Helper | Chống nghe lén LAN; ngăn vượt khóa bằng `Ctrl+Alt+Del` / Task Manager | Rất cao |
| Giai đoạn 2 | Điều khiển chuột phím 1-tới-1 | Lệnh qua TCP `NoDelay`, Win32 `SendInput` / `CGEventPost` | Đáp ứng hỗ trợ kỹ thuật trực tiếp cho từng sinh viên | Cao |
| Giai đoạn 2 | Chiếu màn hình 1-tới-30 (Demo Mode) | Nén 1 lần trên Server + UDP Multicast (dự phòng Unicast) | Giảm lưu lượng phát từ ~221 Mbps (Unicast) xuống ~7,37 Mbps (Multicast) | Cao |
| Giai đoạn 2 | Gửi/Thu tệp tin và Wake-on-LAN | Truyền phân mảnh xen kẽ `SemaphoreSlim`; lưu MAC + UDP `:9` Magic Packet | Tự động hóa phát đề, thu bài và bật máy hàng loạt đầu giờ | Trung bình |
| Giai đoạn 3 | Sơ đồ lớp, QR Mobile CoAdmin và Exam Mode | Sắp xếp Grid JSON, tái sử dụng QR SVG ISO/IEC 18004, mở URL/app | Nâng trải nghiệm sư phạm ngang tầm sản phẩm thương mại | Trung bình |

---

## 5. Danh mục kiểm tra triển khai hạ tầng cho phòng máy 15–30 desktop

Để hệ thống Nega đạt độ ổn định cao nhất ở phiên bản hiện tại cũng như sẵn sàng cho các giai đoạn nâng cấp trên quy mô 15–30 máy trạm, bộ phận kỹ thuật phòng máy cần rà soát đồng bộ các điều kiện sau:

1. **Hạ tầng mạng cho máy chủ Nega.Server:** kết nối máy tính chạy `Nega.Server` vào switch trung tâm bằng dây cáp chuẩn Gigabit Ethernet (1000BASE-T) thay vì Wi-Fi hoặc cổng 100 Mbps, đảm bảo đủ biên độ an toàn cho tổng lưu lượng hai chiều của 30 máy (46,96–67,72 Mbps) và tính năng Broadcast Demo về sau.
2. **Cấu hình BIOS và card mạng cho Wake-on-LAN:** kích hoạt sẵn tùy chọn Wake on LAN / Power on by PCI-E trong BIOS/UEFI, tắt chế độ tiết kiệm điện sâu cắt nguồn standby trên card mạng và bật tùy chọn đánh thức bằng Magic Packet trong driver hệ điều hành để sẵn sàng cho mô-đun bật máy từ xa (lưu ý gói Magic Packet không đi qua router nên Server và 30 máy trạm cần nằm cùng miền broadcast).
3. **Chính sách tường lửa và cô lập mạng:** chỉ mở cổng Inbound trên duy nhất máy chủ `Nega.Server` (UDP `9999`, TCP `8888`, TCP `5050`); giữ nguyên tường lửa chặn Inbound trên 30 máy trạm sinh viên để tận dụng tối đa lợi thế của Reverse Outbound Connect, và cấu hình đồng bộ biến `NEGA_CLUSTER_KEY` kèm tham số `--server <IP_Server>` nếu VLAN phòng máy bật cô lập broadcast.
4. **Kiểm thử cơ chế an toàn trước khi vận hành thực tế:** chỉ thiết lập `NEGA_ALLOW_REAL_SHUTDOWN=true` sau khi đã kiểm chứng trực tiếp ngưỡng ngoại tuyến 10 giây (`ClientOfflineTtlMs`) và chu kỳ tự nhả khóa 30 giây (`FailSafeAutoUnlockSeconds`) bằng kịch bản rút dây mạng đột ngột trên ít nhất 3 máy trạm mẫu.

---

## 6. Kết luận

Ở mốc commit `54eb871`, Nega đã có nền tảng phù hợp cho phòng máy LAN 15–30 thiết bị nhờ kiến trúc kết nối ngược, tường lửa phía máy trạm đơn giản và giao diện quản trị không cần cài đặt. Ưu tiên trước mắt không nằm ở việc thêm tính năng mới mà ở ba nhóm công việc ở Giai đoạn 1: thay Polling bằng luồng đẩy thời gian thực, tái sử dụng vùng đệm/nén ảnh để triệt tiêu rác GC, và mã hóa kênh TCP `:8888` cùng gia cố khóa màn hình. Khi các điểm nghẽn này được xử lý, việc bổ sung Demo, Remote Control, File Transfer và Wake-on-LAN ở Giai đoạn 2 sẽ phát huy hiệu quả mà không làm tăng rủi ro nghẽn mạng hay lộ dữ liệu trong lớp học.
