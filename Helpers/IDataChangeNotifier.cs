using System;

namespace CinemaAPP.Helpers
{
    /// <summary>
    /// Dịch vụ thông báo thay đổi dữ liệu giữa các màn hình (dùng thay event tĩnh toàn cục).
    /// </summary>
    public interface IDataChangeNotifier
    {
        event Action? RoomsChanged;
        event Action? BookingsChanged;

        void NotifyRoomsChanged();
        void NotifyBookingsChanged();
    }

    public sealed class DataChangeNotifier : IDataChangeNotifier
    {
        public static DataChangeNotifier Default { get; } = new();

        public event Action? RoomsChanged;
        public event Action? BookingsChanged;

        public void NotifyRoomsChanged() => RoomsChanged?.Invoke();
        public void NotifyBookingsChanged() => BookingsChanged?.Invoke();
    }
}
