using CinemaAPP.Models;

namespace CinemaAPP.Services
{
    // Hợp đồng nghiệp vụ bán vé, truy vấn ghế, thanh toán, tra cứu hóa đơn và hủy vé.
    public interface IBookingService
    {
        List<Showtime> GetTodayShowtimes();
        List<Seat> GetSeats(int roomId);
        HashSet<int> GetSoldSeatIds(int showtimeId);
        bool IsBookingPaid(int bookingId);
        Booking CreateBooking(int accountId, int showtimeId, int? customerId,
            PaymentMethod method, decimal cashGiven, int pointsUsed, IReadOnlyList<SeatQuote> requestedSeats,
            int expectedMovieId, DateTime expectedShowStart, string expectedShowFormat, string expectedAudioType);
        List<Booking> GetSales(DateTime from, DateTime to);
        void CancelBooking(int bookingId, int accountId, string reason);
    }

    // Lỗi tầng lưu trữ khi ghi thanh toán khiến trạng thái giao dịch chưa chắc chắn (nhân viên cần đối chiếu trước khi thử lại).
    public sealed class PaymentPersistenceException : Exception
    {
        public PaymentPersistenceException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
