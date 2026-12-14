# Hướng dẫn tra cứu tài liệu

Bắt đầu từ `index.md` nếu muốn xem báo cáo tổng quan. Dùng sơ đồ dưới đây để tìm nhanh tài liệu theo chủ đề:

```text
docs/
|-- README.md
|   `-- Hướng dẫn tìm tài liệu (file hiện tại)
|-- index.md
|   `-- Báo cáo tổng quan và bản đồ tài liệu
|-- 01-dac-ta-ung-dung/
|   |-- 01-tong-quan-yeu-cau.md
|   |   `-- Bối cảnh, mục tiêu và phạm vi ứng dụng
|   |-- 02-kien-truc-he-thong.md
|   |   `-- Kiến trúc, thành phần và luồng hệ thống
|   |-- 03-giao-thuc-va-du-lieu.md
|   |   `-- Giao thức mạng và mô hình dữ liệu
|   |-- 04-ma-tran-phan-quyen.md
|   |   `-- Vai trò, phân quyền và bảo mật
|   |-- 05-design-system-ui-ux.md
|   |   `-- Giao diện và quy chuẩn trải nghiệm
|   |-- 06-quy-chuan-lap-trinh.md
|   |   `-- Quy ước phát triển mã nguồn
|   `-- chuc-nang/ (đặc tả chi tiết từng chức năng)
|       |-- F01-tu-dong-nhan-dien-udp-lan.md
|       |-- F02-truyen-luong-jpeg-tcp-va-zoom-hd.md
|       |-- F03-khoa-chuot-ban-phim-fail-safe.md
|       |-- F04-thong-bao-khan-va-xac-nhan-ack.md
|       |-- F05-tat-may-tu-xa-va-safe-mode.md
|       |-- F06-cap-tai-khoan-phan-quyen-va-qr-code.md
|       |-- F07-cum-gia-lap-va-telemetry.md
|       `-- F08-dinh-huong-thi-cu-2-vai-tro.md
|-- 02-ket-qua-dat-duoc/ (kết quả, kiểm thử, hiệu năng và cách chạy)
|   |-- 01-tong-ket-chuc-nang.md
|   |-- 02-kiem-thu-unit-test.md
|   |-- 03-toi-uu-hieu-nang.md
|   `-- 04-huong-dan-cai-dat-khoi-chay.md
|-- 03-nhat-ky-va-minh-chung/ (lịch sử, quyết định và sự cố)
|   |-- 01-lich-su-commit-github.md
|   |-- 02-nhat-ky-quyet-dinh-ky-thuat.md
|   |-- 03-nhat-ky-su-co-va-sua-loi.md
|   `-- nguyen-log/
|       |-- 00-bao-cao-du-an/
|       |-- 01-tien-trinh/
|       |-- 02-y-tuong/
|       |-- 03-loi-va-khac-phuc/
|       |-- 04-kiem-thu/
|       |-- 05-do-dac-du-lieu/
|       |-- 05-do-dac-va-du-lieu/
|       |-- 06-minh-chung/
|       |-- 07-ghi-chu-ky-thuat/
|       `-- _templates/
|-- 04-ban-giao/ (bàn giao, báo cáo, thuyết trình và demo)
|   |-- 01-ban-giao-ky-thuat.md
|   |-- 02-bao-cao-ngan-2026-12-11.md
|   |-- 03-outline-thuyet-trinh-8-10-slide.md
|   |-- 04-kich-ban-demo-local-5-7-phut.md
|   `-- 05-ma-tran-yeu-cau-va-qa.md
|-- 05-dinh-huong-phat-trien/ (khảo sát, kế hoạch, tiến độ và thiết kế)
|   |-- 01-khao-sat-hien-trang-workbuddy.md
|   |-- 02-danh-gia-va-ke-hoach-phat-trien.md
|   |-- 03-bao-cao-ngan.md
|   |-- 04-theo-doi-trien-khai.md
|   |-- 05-hop-dong-ack-replay-va-retry.md
|   |-- 06-trang-thai-ban-giao-hien-tai.md
|   |-- 07-ke-hoach-kiem-tra-tong-hop.md
|   |-- 08-p3a-thiet-ke-trust-tls-fail-closed.md
|   |-- 09-ban-giao-agent-tiep-quan.md
|   |-- 10-huong-dan-cau-hinh-bao-mat-local-lan.md
|   |-- 11-viec-can-nguoi-dung-ho-tro.md
|   `-- 12-bao-cao-cong-viec-con-lai-cho-agent.md
|-- architecture/ (thư mục bổ sung, hiện chưa có tài liệu)
|-- feat/ (thư mục bổ sung, hiện chưa có tài liệu)
|-- project-management/ (thư mục bổ sung, hiện chưa có tài liệu)
`-- testing/ (thư mục bổ sung, hiện chưa có tài liệu)
```

## Tìm nhanh theo nhu cầu

- [Theo dõi thư mục Z và lịch sử ứng dụng trên Windows](04-ban-giao/17-theo-doi-hoat-dong.md)

- Muốn biết ứng dụng làm gì: `01-dac-ta-ung-dung/01-tong-quan-yeu-cau.md`.
- Muốn hiểu hệ thống hoặc giao thức: các tài liệu `02-kien-truc-he-thong.md` và `03-giao-thuc-va-du-lieu.md` trong `01-dac-ta-ung-dung/`.
- Muốn tìm một tính năng cụ thể: mở tài liệu tương ứng từ `01-dac-ta-ung-dung/chuc-nang/`.
- Muốn xem kết quả, test hoặc hướng dẫn chạy: vào `02-ket-qua-dat-duoc/`.
- Muốn xem lịch sử, quyết định hoặc sự cố: vào `03-nhat-ky-va-minh-chung/`.
- Muốn thử giám sát, tắt máy, trình chiếu và chuyển tệp trên Mac–UTM, xem [biên bản và hướng dẫn tính năng LAN](04-ban-giao/15-tinh-nang-phong-may-lan.md).
- Muốn chuẩn bị bàn giao, thuyết trình hoặc demo: vào `04-ban-giao/`.
- Muốn xem kế hoạch và trạng thái phát triển: vào `05-dinh-huong-phat-trien/`.
- Muốn biết cần chuẩn bị máy/mạng gì: `05-dinh-huong-phat-trien/11-viec-can-nguoi-dung-ho-tro.md`.
- Muốn agent tiếp tục code/review theo workflow hiện tại: `05-dinh-huong-phat-trien/12-bao-cao-cong-viec-con-lai-cho-agent.md`.
