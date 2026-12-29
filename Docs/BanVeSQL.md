# Bán vé lưu SQL Server — phần C

## Cài đặt

- **Tạo mới** bằng [CinemaDB.sql](../Database/CinemaDB.sql). Script đã bao gồm bảng `SHIFT_HANDOVER` và cột `SystemCash`.
- **Nâng cấp CSDL đang dùng** bằng cách chọn đúng CSDL có bảng `dbo.SHIFT_HANDOVER`, chạy [MigrateShiftSystemCash.sql](../Database/MigrateShiftSystemCash.sql) trước khi mở bản mới. Script chỉ thêm cột nếu thiếu, có thể chạy lại. Giữ nguyên dữ liệu và không chạy lại các script tạo bảng, nạp mẫu.
- **Dữ liệu mẫu cho CSDL mới, trống**. Chạy [seed_codinh_1011_2711.sql](../Database/seed_codinh_1011_2711.sql) rồi [seed_codinh_2811_1012.sql](../Database/seed_codinh_2811_1012.sql) theo thứ tự, mỗi tệp một lần trước khi bán vé. Đây là lịch cố định từ 10/11 đến 10/12/2026. Ngoài khoảng này cần tạo suất trong ngày để thử POS.
- Sơ đồ giữ hai dãy ghế biên và hai lối đi như giao diện cũ. Ô lối đi chỉ là phần tử ẩn giữ chỗ, không được tính vào sức chứa hoặc gửi vào TICKET.
- Không sửa `Data/Db.cs`; dùng `CINEMADB_CONN` nếu máy khác dùng SQL Express.

## Luồng thật

1. BookingService đọc suất hôm nay từ SQL, ghế theo RoomID, vé Active; khách tra qua CustomerService.FindByPhone.
2. Ghế thường = BasePrice, VIP = BasePrice × 1,2, ghế đôi = hai ghế vật lý liền nhau, mỗi ghế BasePrice × 1,2 (theo seed dùng chung). Giá làm tròn 4 chữ số thập phân tương thích SQL MONEY.
3. Có thể chọn các ghế còn trống trong cùng suất. Một cặp đôi tính 2 ghế vật lý và hiển thị một dòng trên vé chung.
4. CreateBooking kiểm tra lại nhân viên còn hoạt động, mã phim, giờ chiếu, định dạng, âm thanh, ghế thuộc đúng phòng, cặp đôi, giá từng ghế, tiền khách và số dư điểm.
5. Một SqlTransaction Serializable lưu BOOKING + từng TICKET + cập nhật CUSTOMER.Points. Các khóa suất/ghế/khách và unique index vé Active bảo vệ bán trùng, dùng trùng điểm.
6. Chỉ sau Commit mới hiển thị vé đã trả và nút In vé, dùng BookingID thật. Lỗi giữa chừng rollback cả đơn.
7. Nếu lỗi kết nối lúc xác nhận Commit, app không khẳng định chắc chắn chưa lưu: cần kiểm tra lịch sử SQL trước khi thử lại.
8. MyShift và Transactions đọc đơn từ SQL sau mỗi Refresh; CancelBooking lưu hủy, chuyển vé sang Cancelled và hoàn/trừ điểm trong cùng transaction. Không xóa vé lịch sử; ghế Active được giải phóng để bán lại. Nhân viên bị chặn hủy đơn ở cả UI lẫn SQL nếu ca hôm nay đã chốt / bàn giao.
9. Khi Admin xác nhận bàn giao, `ShiftService.ConfirmHandover` lưu `ConfirmedCash` (tiền đếm) và `SystemCash` (tổng tiền mặt của các đơn Paid theo ngày và nhân viên) trong cùng transaction. Áp dụng cho cả xác nhận trực tiếp và xác nhận sau khi nhân viên đã nộp báo cáo.
10. In vé kiểm tra lại trạng thái Paid trước và sau khi chọn máy in. Không thanh toán thêm lần nữa khi in.

## Đối soát và đồng bộ

- Chênh lệch sau bàn giao bằng `ConfirmedCash - SystemCash`. Với ca chưa xác nhận hoặc dữ liệu cũ có `SystemCash` là NULL, ứng dụng dùng tổng tiền mặt hiện tại. Không tự điền lại ca cũ vì giao dịch có thể đã thay đổi.
- Nếu ca đã xác nhận khớp 1.000.000đ rồi Admin hoàn 100.000đ, tiền mặt thực thu còn 900.000đ. Hai màn đối soát vẫn so với 1.000.000đ và hiện chênh lệch 0đ.
- Màn `SeatMapView` dùng `SeatMapViewModel`. Phần đồng bộ nằm trong [SeatMapViewModel.Sync.cs](../ViewModels/SeatMapViewModel.Sync.cs). Màn đang mở thử đồng bộ mỗi 3 giây và khi nhận sự kiện thay đổi. Sau 3 lần lỗi liên tiếp, vùng thông báo cảnh báo sơ đồ có thể cũ. Lần đồng bộ thành công tiếp theo tự gỡ cảnh báo và giữ thông báo của đơn.

## Điểm

- Tích 5% thường, 7% VIP, 10% đôi trên tiền thực trả sau giảm, quy đổi 1.000đ = 1 điểm, Floor sau khi cộng cả đơn.
- Dùng 1 điểm giảm 1.000đ, không giới hạn 20%: được trừ tương ứng theo số điểm đang có và không vượt quá tổng tiền vé hiện đang thanh toán.
- BOOKING lưu riêng PointsEarned và PointsUsed. Nếu điểm thưởng của đơn đã bị dùng khiến hủy tạo số dư âm, từ chối hủy để xử lý số dư trước.
- Các đơn cũ không có phương thức thanh toán được hiển thị Chưa có dữ liệu, không tự giả định là tiền mặt.

## Phần chưa tích hợp

- Thu tiền mặt/chuyển khoản/thẻ vẫn do nhân viên xác nhận; chưa có kết nối ngân hàng hoặc máy POS, không còn QR giả.
- Tài liệu HuongDan_Code_Phan_C_CinemaAPP.md ngoài repo là snapshot commit c5316b7, không còn mô tả đầy đủ phiên bản SQL mới.
