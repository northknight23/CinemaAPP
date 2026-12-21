namespace CinemaAPP.Models
{
    // Quy tắc lịch chiếu và phạm vi mở bán dùng chung giữa tầng Service và ViewModel
    // (tách khỏi lớp ShowtimeService cụ thể để ViewModel chỉ phụ thuộc vào Model & Interface).
    public static class ShowtimeRules
    {
        public const int CleaningMinutes = 15;   // thời gian dọn phòng giữa 2 suất
        public const int SaleOpenDays = 1;       // mở bán vé tại quầy cho suất trong ngày hôm nay (thống nhất với POS)
    }
}
