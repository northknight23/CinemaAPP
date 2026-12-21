using CinemaAPP.Helpers;
using CinemaAPP.Models;

namespace CinemaAPP.ViewModels
{
    // Một suất thật trong cột suất chiếu hôm nay.
    public class ShowtimeOption : ObservableObject
    {
        public int ShowtimeID { get; init; }
        private int movieId;
        public int MovieID { get => movieId; set => SetProperty(ref movieId, value); }
        private int roomId;
        public int RoomID { get => roomId; set => SetProperty(ref roomId, value); }
        private decimal basePrice;
        public decimal BasePrice { get => basePrice; set => SetProperty(ref basePrice, value); }
        public bool CanSell
        {
            get
            {
                DateTime now = DateTime.Now;
                return StartTime > now
                    && StartTime.Date >= now.Date
                    && StartTime.Date < now.Date.AddDays(ShowtimeRules.SaleOpenDays)
                    && FreeSeats > 0;
            }
        }
        private string movieTitle = "";
        public string MovieTitle { get => movieTitle; set => SetProperty(ref movieTitle, value); }
        private DateTime startTime;
        public DateTime StartTime
        {
            get => startTime;
            set
            {
                if (SetProperty(ref startTime, value))
                {
                    OnPropertyChanged(nameof(StartText));
                    OnPropertyChanged(nameof(EndTime));
                    OnPropertyChanged(nameof(TimeRange));
                    OnPropertyChanged(nameof(CanSell));
                    OnPropertyChanged(nameof(StatusBadge));
                }
            }
        }
        private int durationMin;
        public int DurationMin
        {
            get => durationMin;
            set
            {
                if (SetProperty(ref durationMin, value))
                {
                    OnPropertyChanged(nameof(EndTime));
                    OnPropertyChanged(nameof(TimeRange));
                    OnPropertyChanged(nameof(StatusBadge));
                }
            }
        }
        private string roomName = "";
        public string RoomName
        {
            get => roomName;
            set
            {
                if (SetProperty(ref roomName, value))
                    OnPropertyChanged(nameof(RoomFormat));
            }
        }
        private string showFormat = "";   // 2D / 3D / IMAX
        public string ShowFormat
        {
            get => showFormat;
            set
            {
                if (SetProperty(ref showFormat, value))
                {
                    OnPropertyChanged(nameof(RoomFormat));
                    OnPropertyChanged(nameof(FormatAudio));
                }
            }
        }
        private string audioType = "";    // Phụ đề / Lồng tiếng
        public string AudioType
        {
            get => audioType;
            set
            {
                if (SetProperty(ref audioType, value))
                    OnPropertyChanged(nameof(FormatAudio));
            }
        }

        // Các SeatID thật đã có vé Active của suất này.
        public HashSet<int> SoldSeatIds { get; } = new HashSet<int>();

        public string StartText => StartTime.ToString("HH:mm");
        public DateTime EndTime => StartTime.AddMinutes(DurationMin);
        public string TimeRange => $"{StartText} – {EndTime:HH:mm}";
        public string RoomFormat => $"{RoomName} · {ShowFormat}";
        public string FormatAudio => $"{ShowFormat} · {AudioType}";

        private int freeSeats;
        public int FreeSeats
        {
            get => freeSeats;
            set
            {
                if (SetProperty(ref freeSeats, value))
                {
                    OnPropertyChanged(nameof(FreeText));
                    OnPropertyChanged(nameof(CanSell));
                    OnPropertyChanged(nameof(StatusBadge));
                }
            }
        }
        public string FreeText => $"Còn {FreeSeats} ghế";
        public string StatusBadge => GetStatusBadge(DateTime.Now);

        internal string GetStatusBadge(DateTime now)
        {
            if (now >= EndTime) return "END";
            if (now >= StartTime) return "START";
            if (StartTime.Date < now.Date || StartTime.Date >= now.Date.AddDays(ShowtimeRules.SaleOpenDays)) return "KHÁC NGÀY";
            return FreeSeats <= 0 ? "ĐÃ HẾT GHẾ" : "";
        }

        internal void NotifyAvailabilityChanged()
        {
            OnPropertyChanged(nameof(CanSell));
            OnPropertyChanged(nameof(StatusBadge));
        }

        private bool isCurrent;
        public bool IsCurrent { get => isCurrent; set => SetProperty(ref isCurrent, value); }
    }
}
