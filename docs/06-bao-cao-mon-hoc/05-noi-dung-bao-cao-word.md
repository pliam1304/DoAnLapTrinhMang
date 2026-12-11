# Phần mềm Giám sát phòng máy và Remote Control mini

BÁO CÁO ĐỒ ÁN MÔN LẬP TRÌNH MẠNG

Trường/Khoa: [Điền thông tin]

Giảng viên: [Điền họ tên] — Lớp học phần: [Điền mã lớp]

Nhóm thực hiện, MSSV và phân công: [Điền danh sách]

Ngày nộp: [Điền ngày] — Phiên bản source nghiệm thu: [Điền commit]

Lưu ý sử dụng bản thảo: báo cáo được soạn theo giả định hệ thống đã hoàn thiện để nhóm chuẩn bị thuyết trình. Mô tả thiết kế và chức năng mục tiêu không thay thế kết quả nghiệm thu. Trước khi nộp, nhóm phải đối chiếu bản chạy thực tế, điền minh chứng và điều chỉnh mọi chức năng chưa hoàn thành; không xóa lưu ý này trước khi hoàn tất đối chiếu.

## 1. Giới thiệu đề tài

Trong phòng máy đại học, người quản lý cần quan sát nhiều máy trạm và gửi chỉ dẫn đến người sử dụng mà không phải đi tới từng máy. Đồ án xây dựng hệ thống Server–Agent trong mạng LAN, hướng tới quy mô khoảng 30 máy. Server quản lý danh sách máy, tiếp nhận hình ảnh và điều phối lệnh; Agent chạy trên từng máy trạm để giao tiếp với Server và thực hiện thao tác được cho phép.

Ba yêu cầu nền tảng của đề tài là tự nhận diện máy bằng UDP Broadcast, truyền chuỗi ảnh JPEG qua TCP và gửi lệnh khóa chuột/bàn phím, tắt máy, thông báo khẩn. Các nội dung TLS/mTLS, phân quyền, ACK, chống lặp lệnh và giám sát kết nối là phần nâng cao nhằm tăng độ tin cậy và an toàn vận hành.

Hệ thống tập trung vào phòng máy thuộc quyền quản lý của nhà trường. Phạm vi không bao gồm điều khiển máy bất kỳ qua Internet, vượt quyền người dùng hoặc bảo đảm mọi hệ điều hành có cùng khả năng native. Việc giám sát màn hình cần được thông báo trong quy chế sử dụng phòng máy.

## 2. Kiến trúc tổng thể hệ thống

### 2.1. Các thành phần và trách nhiệm

Dashboard là giao diện trên trình duyệt để người quản lý xem các máy và thao tác. Trình duyệt trao đổi HTTP/HTTPS với Server; nó không trực tiếp phát broadcast hoặc mở socket TCP đến Agent.

Server gồm dịch vụ discovery UDP, dịch vụ TCP quản lý session, registry lưu trạng thái và ảnh mới nhất, bộ theo dõi lệnh đang chờ ACK, API phân quyền và telemetry. Registry trong bộ nhớ phục vụ trạng thái phiên đang chạy, không mặc nhiên là cơ sở dữ liệu bền vững sau restart.

Agent gồm bộ nhận discovery, TCP client, bộ tạo ảnh JPEG, bộ thực thi lệnh và cơ chế kiểm tra kết nối. Phần thao tác hệ điều hành được tách khỏi chính sách mạng để có thể mô phỏng, kiểm thử và báo lỗi rõ khi môi trường không hỗ trợ.

Thư viện Common chứa kiểu dữ liệu giao thức, đóng/tách khung TCP, cấu hình và tiện ích bảo mật dùng chung. Trong solution, Server có tham chiếu Agent để chạy simulator nội bộ; vì vậy sơ đồ triển khai demo khác với triển khai các Agent trên máy riêng.

### 2.2. Ba đường trao đổi dữ liệu

Đường discovery: Server phát DISCOVER qua UDP Broadcast trong miền quảng bá LAN. Agent nhận thông tin hợp lệ, phản hồi ANNOUNCE và biết endpoint để kết nối. Trong cấu hình LAN, metadata được xác thực bằng HMAC; thông tin discovery chỉ là gợi ý kết nối, danh tính cuối cùng phải được kiểm tra ở TLS và handshake ứng dụng.

Đường giám sát/điều khiển: Agent chủ động kết nối TCP đến Server. Sau xác thực và handshake, Agent gửi JPEG; Server gửi lệnh; Agent gửi kết quả hoặc thông báo ACK tương ứng. TCP là full-duplex nên hai chiều có thể cùng trao đổi, nhưng các lần ghi trên cùng chiều cần được tuần tự hóa để khung không xen kẽ.

Đường giao diện: Dashboard lấy trạng thái và ảnh từ API Server, gửi yêu cầu điều khiển tới API. Server kiểm quyền rồi mới chuyển yêu cầu thành gói điều khiển tới session của máy đích. Cấu hình LAN dùng HTTPS; môi trường phát triển loopback có thể dùng HTTP theo policy.

### 2.3. Ví dụ xuyên suốt trong phòng máy

Giả sử máy giảng viên là Server S và có ba máy trạm A, B, C. Khi S phát thông điệp tìm máy trong LAN, mỗi Agent phản hồi để S biết máy đang hiện diện. Sau đó các Agent thiết lập TCP/TLS đến S và gửi ảnh JPEG. Người quản lý chọn B để gửi thông báo “Lưu bài trong 5 phút”; Server kiểm quyền, gửi lệnh có mã định danh tới B và chờ kết quả. A và C tiếp tục gửi ảnh mà không cần nhận thông báo dành riêng cho B.

Nếu B mất kết nối sau khi nhận lệnh nhưng trước khi gửi ACK, Server chưa thể kết luận lệnh chưa được thực hiện. Mã lệnh, attempt và bản ghi chống lặp giúp xử lý gửi lại trong phạm vi bộ nhớ/cửa sổ lưu trữ. Cơ chế này không tự tạo ra bảo đảm exactly-once qua mọi tình huống mất điện hoặc restart.

## 3. Công nghệ và nền tảng sử dụng

Ngôn ngữ chính là C#. Các project target .NET 8; quy trình build solution .slnx sử dụng SDK .NET 10 theo cấu hình công cụ của repository. Nhóm cần phân biệt runtime đích với SDK dùng để build.

Server sử dụng ASP.NET Core và Kestrel cho API/giao diện web; HTML, CSS và JavaScript phục vụ Dashboard. UDP/TCP dùng thư viện mạng của .NET; SslStream bổ sung TLS cho kênh TCP. SemaphoreSlim bảo vệ các đoạn ghi chung, CancellationToken phối hợp dừng tác vụ và deadline giới hạn chờ. Những cơ chế này cần được thiết kế cùng ownership của socket/session để tránh task cũ tác động phiên mới.

Ảnh được mã hóa JPEG để giảm dữ liệu so với ảnh pixel thô. Đây là chuỗi ảnh độc lập, không phải codec video có dự đoán chuyển động như H.264. JSON phục vụ các payload điều khiển/metadata theo mô hình chung; payload ảnh là byte JPEG.

Bảo mật sử dụng HMAC cho một số thông điệp discovery/handshake, chứng thư X.509 và TLS/mTLS cho transport LAN, password hashing và cơ chế giới hạn thử đăng nhập theo implementation. HMAC xác thực tính toàn vẹn và bên biết khóa dùng chung, không mã hóa nội dung; TLS mới bảo vệ tính bí mật khi thiết lập đúng trust và danh tính.

Kiểm thử dùng xUnit trong project Tests, gồm unit và tích hợp socket loopback. Git quản lý phiên bản; workflow CI thực hiện restore/build/test theo cấu hình repository. Có file workflow không đồng nghĩa đã có một lần chạy hosted CI thành công.

## 4. Cơ sở lý thuyết và thiết kế giao thức

### 4.1. UDP Broadcast cho tự phát hiện

Broadcast phù hợp giai đoạn chưa biết địa chỉ máy khác: một gói có thể đến nhiều máy trong cùng broadcast domain. UDP không cần thiết lập kết nối nên discovery đơn giản, nhưng gói có thể mất, trùng hoặc sai thứ tự. Vì vậy việc phát hiện cần được lặp có kiểm soát và danh sách máy phải dựa thêm vào trạng thái kết nối/liveness.

Router, VLAN và firewall có thể ngăn broadcast; không thể giả định hai máy cùng Wi-Fi luôn nhận được nhau. Kết nối trực tiếp bằng IP là phương án riêng, không được dùng để minh chứng discovery tự động đã thành công.

### 4.2. TCP và đóng khung thông điệp

TCP cung cấp luồng byte tin cậy, có thứ tự trong một kết nối. Nó không giữ ranh giới giữa các lần Write của ứng dụng: một lần Read có thể nhận một phần khung hoặc nhiều khung. Ứng dụng phải đọc đủ header, kiểm chiều dài, rồi đọc đủ payload.

Khung hiện có gồm magic 0xAA 0x55 (2 byte), loại gói (1 byte), độ dài payload (4 byte big-endian) và payload N byte. Header dài 7 byte; payload quá giới hạn hoặc magic sai phải bị từ chối. Ví dụ payload JPEG 20.000 byte tạo khung ứng dụng 20.007 byte, chưa tính TLS, TCP/IP và liên kết mạng.

Write lock ngăn hai tác vụ gửi JPEG và ACK xen byte vào cùng khung. Deadline phải tính cả thời gian chờ lock lẫn ghi socket; nếu chỉ giới hạn bước ghi, hàng đợi vẫn có thể làm phản hồi trễ vô hạn.

### 4.3. JPEG, độ trễ và tải hệ thống

Chu trình ảnh là chụp màn hình → điều chỉnh kích thước/chất lượng → nén JPEG → đóng khung → gửi → cập nhật ảnh mới nhất trên Server → hiển thị Dashboard. Chất lượng JPEG, độ phân giải và FPS ảnh hưởng trực tiếp băng thông và CPU.

Ví dụ minh họa, nếu mỗi ảnh trung bình 40 KB (quy ước 1 KB = 1.000 byte), mỗi Agent gửi 5 ảnh/giây và có 30 Agent, tải JPEG vào Server là 6 MB/giây, xấp xỉ 48 Mb/giây. Đây chỉ là phép tính giả định, chưa gồm overhead và lưu lượng Dashboard; không phải số đo của đồ án. Cần đo kích thước ảnh thực và tải khi nội dung màn hình thay đổi.

Với giám sát, ảnh mới thường có giá trị hơn ảnh cũ. Latest-frame slot giảm tích lũy các frame đã lỗi thời, nhưng không loại bỏ tắc nghẽn ở TCP hoặc tranh chấp đường gửi. TCP có thể tăng độ trễ khi truyền lại dữ liệu mất; hệ thống cần giới hạn chất lượng/tốc độ và xử lý peer chậm.

### 4.4. ACK, retry và fail-safe

Socket gửi thành công chỉ có nghĩa dữ liệu đã được chấp nhận trên đường gửi theo API, không chứng minh máy đích đã áp dụng thao tác OS. ACK ứng dụng phải được kiểm ClientId, session, mã lệnh, attempt và loại kết quả. ACK cũ hoặc sai phiên không được cập nhật trạng thái lệnh mới.

Retry cần chính sách theo loại lệnh, giới hạn thời gian và số lần thử. Bản ghi dedup giúp lệnh trùng không thực hiện side effect lần hai trong cửa sổ được hỗ trợ; khi đã có kết quả terminal thì replay phải giữ nguyên thành công hoặc thất bại. Không retry mù quáng shutdown.

Heartbeat phát hiện phiên không còn phản hồi; reconnect tạo phiên mới và có backoff. Fail-safe cho input lock cần thực sự yêu cầu adapter mở khóa; chỉ được báo đã mở khi adapter xác nhận. Nếu OS mở khóa thất bại, trạng thái phải giữ lỗi để người vận hành biết cần can thiệp.

## 5. Các chức năng chính và tiêu chí chứng minh

### 5.1. Nhận diện máy trong LAN

Chức năng mục tiêu là tự cập nhật máy trạm thông qua DISCOVER/ANNOUNCE và TCP handshake. Minh chứng phải có hai host riêng cùng LAN, Agent không seed IP thủ công, log hoặc packet capture thể hiện discovery đi trước kết nối. Máy có bản ghi discovery nhưng chưa xác thực TCP không được xem như một session điều khiển hợp lệ.

### 5.2. Giám sát màn hình

Người quản lý xem nhiều thumbnail và chọn máy cần theo dõi. Agent cung cấp ảnh JPEG cho Server; Server phục vụ ảnh mới nhất cho Dashboard. Để chứng minh màn hình Windows thật, cần cho thay đổi nội dung cửa sổ trên máy đích và quan sát ảnh tương ứng; ảnh mô phỏng không đủ cho tiêu chí capture OS.

### 5.3. Khóa và mở khóa input

Trong thiết kế hoàn thiện, lệnh đi qua kiểm quyền, TCP session, executor và adapter Windows. Chỉ ACK thành công khi adapter xác nhận áp dụng. Có đường mở khóa chủ động và fail-safe khi mất kết nối. Kiểm thử cần xác nhận bàn phím/chuột thực, quyền/interactive session, giải phóng khóa và lỗi quyền trên máy thử riêng.

### 5.4. Thông báo khẩn

Người quản lý nhập nội dung, chọn máy và gửi. Agent hiển thị bằng cơ chế phù hợp môi trường; nếu yêu cầu ACK thì phản hồi theo hợp đồng ALERT_READ của ứng dụng. Tên ALERT_READ không tự chứng minh con người đã đọc; báo cáo phải nói chính xác ACK xác nhận hiển thị, mô phỏng hay hành động xác nhận của người dùng. Với bản chưa có native UI, phải báo unsupported thay vì thành công giả.

### 5.5. Tắt máy và hủy lệnh

Người quản lý có quyền gửi yêu cầu tắt máy có kiểm soát. Chế độ an toàn mô phỏng countdown/cancel để demo; thực thi OS chỉ được bật có chủ đích trên máy thử. ACK tiếp nhận hoặc schedule không chứng minh máy đã tắt. Minh chứng cần phân biệt gửi lệnh, đặt lịch, hủy thành công và quan sát máy đích thực sự tắt nếu bài thử cho phép.

### 5.6. Chức năng nâng cao

Các phần mở rộng gồm phân quyền, quản lý tài khoản, TLS/mTLS, heartbeat, reconnect, telemetry, retry/dedup và simulator. Chúng hỗ trợ yêu cầu môn học nhưng không thay thế việc chứng minh UDP, TCP JPEG và tác động remote control trên máy đích.

## 6. Đánh giá và minh chứng nghiệm thu

Nhóm điền kết quả thực tế sau khi tổng duyệt. Mỗi kết quả cần commit, môi trường, thao tác, kết quả mong đợi, kết quả quan sát và đường dẫn minh chứng. Không điền PASS chỉ vì code đã tồn tại.

- UDP hai host: [OS, NIC/subnet, không manual IP, log DISCOVER/ANNOUNCE, kết quả].
- JPEG Windows thật: [độ phân giải, FPS, thay đổi nội dung, độ trễ đo, ảnh minh chứng].
- LOCK/UNLOCK và fail-safe: [quyền/session, tác động input, cách khôi phục, lỗi quan sát].
- ALERT: [native UI, ý nghĩa ACK, thử duplicate và RequireAck=false].
- Shutdown/cancel: [Safe Mode trước, máy thử riêng, schedule/cancel/quan sát OS].
- Bảo mật: [missing/wrong cert, sai key/identity, quyền API, không có side effect khi bị từ chối].
- Tải 1/10/30 máy: [topology, thời lượng, CPU/RAM/NIC, p50/p95 ACK, frame age, log gốc].
- Build/test/CI: [lệnh, SDK, pass/fail/skip, exit code, commit, link hosted run nếu có].

Đánh giá theo từng loại bằng chứng: unit test, tích hợp loopback, Windows OS, LAN nhiều host và đo tải. Không quy đổi số unit test thành tỷ lệ đáp ứng phòng máy thật. Nếu một hạng mục chưa có điều kiện đo, ghi rõ chưa nghiệm thu và đưa vào hướng phát triển.

## 7. Tuyên bố sử dụng AI

Nhóm có sử dụng các công cụ AI để hỗ trợ quá trình phát triển và chuẩn bị tài liệu. Sinh viên là người đề xuất ý tưởng cốt lõi, xác định bài toán phòng máy và phạm vi yêu cầu; đồng thời phân chia giai đoạn, lựa chọn ưu tiên, giao việc, giám sát tiến độ và xem xét kết quả theo vai trò quản lý dự án (PM).

AI được sử dụng cho khảo sát source, đề xuất thiết kế, sinh và sửa một phần mã nguồn, xây dựng test, hỗ trợ review lỗi, biên soạn tài liệu và gợi ý nội dung thuyết trình. Các công cụ đã tham gia trong quá trình làm việc gồm WorkBuddy, OpenCode và Codex cùng các subagent; Graphify hỗ trợ phân tích quan hệ trong source. Danh sách và phạm vi cuối cùng cần được nhóm xác nhận theo lịch sử thực tế.

Sinh viên chịu trách nhiệm cuối cùng về việc chấp nhận thay đổi, hiểu và giải thích thuật toán/giao thức, kiểm tra kết quả, bảo vệ thông tin dự án và tính trung thực của báo cáo. Vai trò PM không thay thế trách nhiệm kỹ thuật của người học. Những phần AI đề xuất nhưng chưa được nhóm kiểm chứng phải được ghi rõ; nhóm không coi câu trả lời AI hoặc test sinh tự động là bằng chứng độc lập đầy đủ.

Nhóm sẽ lưu nhật ký task, diff/commit, báo cáo review và kết quả test để minh bạch mức hỗ trợ. Tuyên bố này cần được mọi thành viên đồng thuận trước khi nộp; không đồng nghĩa mọi dòng code đã được sinh viên tự viết hoặc mọi test đã được sinh viên chạy thủ công.

## 8. Kết luận và định hướng phát triển

Đồ án vận dụng trực tiếp socket UDP/TCP, mô hình client–server, đóng khung dữ liệu, lập trình bất đồng bộ và xử lý lỗi phân tán. Giá trị học tập nằm ở việc hiểu vì sao cần hai giao thức, cách dữ liệu đi qua từng thành phần và cách phản ứng khi mạng hoặc máy đích lỗi.

Trong kịch bản hệ thống được nghiệm thu đầy đủ, nhóm có thể kết luận đã đáp ứng ba nhóm yêu cầu của đề tài trong môi trường và quy mô ghi ở mục 6. Nếu minh chứng chưa đủ, cần điều chỉnh kết luận theo hạng mục thực sự đạt. Định hướng tiếp theo gồm mở rộng khả năng OS, hoàn thiện vòng đời chứng thư, đo tải phòng máy thực, lưu audit lâu dài và tối ưu chất lượng ảnh theo tải mạng.

## 9. Nguồn nội bộ để đối chiếu

Đặc tả giảng viên do nhóm cung cấp là cơ sở phân loại yêu cầu bắt buộc. Source đối chiếu: Common/Protocol/PacketFramer.cs; Server/Discovery/UdpDiscoveryService.cs; Agent/Discovery/UdpDiscoveryAgent.cs; Server/TcpServer/ClientSession.cs; Agent/TcpClient/TcpClientAgent.cs; Agent/Control/RemoteControlExecutor.cs; Common/Security/SecurityStartupLoader.cs và các csproj trong src. Đường dẫn đầy đủ nằm trong repository QuanLyPhongMay.

Bằng chứng trạng thái hiện tại cần đối chiếu docs/05-dinh-huong-phat-trien, đặc biệt review P0–P6 và các báo cáo cập nhật. Bộ câu hỏi, chi tiết chức năng và nội dung sơ đồ trong docs/06-bao-cao-mon-hoc là tài liệu chuẩn bị, không thay thế log nghiệm thu.
