using CinemaAPP.Models;

namespace CinemaAPP.Services
{
    // Hợp đồng nghiệp vụ quản lý suất chiếu: đọc lịch, kiểm tra trùng giờ, thêm, sửa, xóa và lấy danh sách phòng.
    public interface IShowtimeService
    {
        List<Showtime> GetRange(DateTime from, DateTime to);
        Showtime? FindOverlap(int roomId, DateTime start, int durationMin, int excludeShowtimeId = 0);
        int CountSoldSeats(int showtimeId);
        int Add(Showtime s);
        void Update(Showtime s);
        void Delete(int showtimeId);
        List<RoomOption> GetRooms();
    }
}
