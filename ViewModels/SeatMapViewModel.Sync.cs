using System.Windows.Input;
using CinemaAPP.Models;

namespace CinemaAPP.ViewModels
{
    // Đồng bộ nền của màn bán vé. Chỉ áp dụng dữ liệu sau khi kiểm tra lại phiên chọn suất.
    public partial class SeatMapViewModel
    {
        private const int SyncFailureLimit = 3;
        private const string SyncWarning = "Mất kết nối, sơ đồ ghế có thể chưa cập nhật.";
        private int syncFailures;
        private bool isSyncing;
        private bool HasSyncWarning => syncFailures >= SyncFailureLimit;

        private void ResetSyncFailures()
        {
            bool wasVisible = HasSyncWarning;
            syncFailures = 0;
            if (isLoadError) ShowMessage(IsShiftClosed ? ShiftClosedNotice : "", IsShiftClosed);
            if (wasVisible) NotifySyncWarning();
        }

        private void NotifySyncWarning()
        {
            // Dùng chung vùng thông báo, giữ nguyên nội dung của đơn và trạng thái ca.
            OnPropertyChanged(nameof(Message));
            OnPropertyChanged(nameof(IsMessageError));
        }

        internal async Task SyncFromDatabaseAsync()
        {
            if (isSyncing || IsBusy) return;
            isSyncing = true;
            long version = seatMapVersion;
            int showId = CurrentShowtime.ShowtimeID;
            try
            {
                var (movies, shiftClosed) = await ReadScheduleAsync();
                if (version != seatMapVersion || IsBusy) return;

                var latest = movies.SelectMany(m => m.Showtimes).FirstOrDefault(s => s.ShowtimeID == showId);
                if (latest == null)
                {
                    SyncShift(shiftClosed);
                    await SyncWithoutCurrentShowAsync(movies, showId);
                    return;
                }

                var (seats, sold) = await ReadSeatMapAsync(latest.RoomID, showId);
                if (version != seatMapVersion || IsBusy) return;

                SyncShift(shiftClosed);
                SyncCurrentShow(movies, latest, seats, sold);
                // Lượt tải khi bấm chọn suất có thể vẫn đang chờ với giá hoặc ghế cũ.
                seatMapVersion++;
                ResetSyncFailures();
            }
            catch (Exception ex)
            {
                if (version != seatMapVersion || IsBusy) return;
                System.Diagnostics.Trace.TraceWarning("Không đồng bộ được POS: {0}", ex.Message);
                if (HasSyncWarning) return;
                syncFailures++;
                if (HasSyncWarning) NotifySyncWarning();
            }
            finally
            {
                isSyncing = false;
            }
        }

        private async Task<(List<MovieShowtimes> Movies, bool ShiftClosed)> ReadScheduleAsync()
        {
            var shows = Task.Run(bookingService.GetTodayShowtimes);
            var shift = Task.Run(QueryIsShiftClosed);
            await Task.WhenAll(shows, shift);
            return (MovieShowtimes.GroupFrom(shows.Result), shift.Result);
        }

        private async Task<(List<Seat> Seats, HashSet<int> Sold)> ReadSeatMapAsync(int roomId, int showId)
        {
            var seats = Task.Run(() => bookingService.GetSeats(roomId));
            var sold = Task.Run(() => bookingService.GetSoldSeatIds(showId));
            await Task.WhenAll(seats, sold);
            return (seats.Result, sold.Result);
        }

        private void SyncShift(bool closed)
        {
            if (IsShiftClosed == closed) return;
            IsShiftClosed = closed;
            if (closed)
            {
                ClearDraftSeats();
                ShowMessage(ShiftClosedNotice, true);
            }
            else if (message == ShiftClosedNotice)
            {
                Message = "";
            }
        }

        private async Task SyncWithoutCurrentShowAsync(List<MovieShowtimes> movies, int oldShowId)
        {
            bool replaced = SyncMovies(movies);
            if (oldShowId == 0)
            {
                // Chỉ tự chọn khi danh sách mới có suất bán được, không làm mất vé đang chờ in.
                if (replaced && !IsPaidTicket)
                {
                    var first = Movies.SelectMany(m => m.Showtimes).FirstOrDefault(s => s.CanSell);
                    if (first != null)
                    {
                        // LoadSeatMapAsync chỉ gỡ cảnh báo khi cả sơ đồ ghế đã tải thành công.
                        await SelectShowtimeAsync(first);
                        return;
                    }
                }
                ResetSyncFailures();
                return;
            }

            Rows.Clear();
            TotalSeats = 0;
            CurrentShowtime = new ShowtimeOption();
            OnPropertyChanged(nameof(TotalSeats));
            NotifyPrices();
            if (!IsPaidTicket)
            {
                ClearDraftSeats();
                ShowMessage("Suất chiếu đang chọn đã chuyển sang ngày khác hoặc không còn mở bán hôm nay. Vui lòng chọn suất khác.", true);
            }
            OnPropertyChanged(nameof(CanPay));
            CommandManager.InvalidateRequerySuggested();
            ResetSyncFailures();
        }

        private void SyncCurrentShow(List<MovieShowtimes> movies, ShowtimeOption latest,
            List<Seat> seats, HashSet<int> sold)
        {
            // So sánh trước khi cập nhật các đối tượng đang được Binding.
            var current = CurrentShowtime;
            bool priceOrRoomChanged = current.BasePrice != latest.BasePrice || current.RoomID != latest.RoomID;
            bool rebuild = priceOrRoomChanged ||
                !AllSeats().SelectMany(s => s.SeatIDs).SequenceEqual(seats.Select(s => s.SeatID));
            string? reason = ReselectionReason(current, latest, priceOrRoomChanged, rebuild);
            var parent = movies.First(m => m.Showtimes.Contains(latest));
            bool detailsChanged = current.MovieTitle != latest.MovieTitle || current.DurationMin != latest.DurationMin
                || current.RoomName != latest.RoomName
                || Movies.FirstOrDefault(m => m.Showtimes.Contains(current))?.AgeRating != parent.AgeRating;

            if (SyncMovies(movies))
            {
                parent.IsCurrent = true;
                latest.IsCurrent = true;
                CurrentShowtime = latest;
            }
            if (priceOrRoomChanged) NotifyPrices();

            if (rebuild) RebuildSeatMap(seats, latest.BasePrice, sold);
            else SyncSoldSeats(sold);

            if (reason != null && !IsPaidTicket && SelectedSeats.Count > 0)
            {
                ClearDraftSeats();
                ShowMessage(reason, true);
            }
            else if (detailsChanged && !IsPaidTicket)
            {
                RefreshTicket();
            }
            UpdateFreeSeats();
        }

        private static string? ReselectionReason(ShowtimeOption current, ShowtimeOption latest,
            bool priceOrRoomChanged, bool rebuild)
        {
            if (current.MovieID != latest.MovieID)
                return "Suất chiếu vừa được đổi sang phim khác, vui lòng xác nhận lại với khách và chọn lại ghế.";
            if (current.StartTime != latest.StartTime)
                return "Giờ chiếu của suất vừa thay đổi, vui lòng xác nhận lại với khách và chọn lại ghế.";
            if (!string.Equals(current.ShowFormat.Trim(), latest.ShowFormat.Trim(), StringComparison.OrdinalIgnoreCase)
                || !string.Equals(current.AudioType.Trim(), latest.AudioType.Trim(), StringComparison.OrdinalIgnoreCase))
                return "Định dạng hoặc âm thanh của suất vừa thay đổi, vui lòng xác nhận lại với khách và chọn lại ghế.";
            if (priceOrRoomChanged)
                return "Thông tin suất chiếu (giá/phòng) vừa được cập nhật, vui lòng chọn lại ghế.";
            return rebuild ? "Sơ đồ ghế của phòng vừa được cập nhật, vui lòng chọn lại ghế." : null;
        }

        // Thay cả danh sách chỉ khi phim hoặc thứ tự suất thay đổi, giữ vị trí cuộn khi cập nhật tại chỗ.
        private bool SyncMovies(List<MovieShowtimes> movies)
        {
            bool sameGroups = Movies.Count == movies.Count && Movies.Zip(movies).All(pair =>
                pair.First.MovieID == pair.Second.MovieID &&
                pair.First.Showtimes.Select(s => s.ShowtimeID).SequenceEqual(pair.Second.Showtimes.Select(s => s.ShowtimeID)));
            if (!sameGroups)
            {
                Movies.Clear();
                foreach (var movie in movies) Movies.Add(movie);
                OnPropertyChanged(nameof(ShowtimeCount));
                return true;
            }

            foreach (var (target, source) in Movies.Zip(movies))
            {
                target.Title = source.Title;
                target.AgeRating = source.AgeRating;
                target.Genre = source.Genre;
                target.DurationMin = source.DurationMin;
                target.PosterPath = source.PosterPath;
                foreach (var (show, latest) in target.Showtimes.Zip(source.Showtimes))
                {
                    show.MovieTitle = latest.MovieTitle;
                    show.RoomID = latest.RoomID;
                    show.RoomName = latest.RoomName;
                    show.StartTime = latest.StartTime;
                    show.DurationMin = latest.DurationMin;
                    show.BasePrice = latest.BasePrice;
                    show.ShowFormat = latest.ShowFormat;
                    show.AudioType = latest.AudioType;
                    show.FreeSeats = latest.FreeSeats;
                }
            }
            return false;
        }

        private void RebuildSeatMap(List<Seat> seats, decimal basePrice, HashSet<int> sold)
        {
            var rows = SeatMapBuilder.BuildSeatRows(seats, basePrice, sold);
            Rows.Clear();
            foreach (var row in rows) Rows.Add(row);
            TotalSeats = seats.Count;
            OnPropertyChanged(nameof(TotalSeats));
        }

        private void SyncSoldSeats(HashSet<int> sold)
        {
            bool removed = false;
            foreach (var seat in AllSeats())
            {
                seat.IsSold = seat.SeatIDs.Any(sold.Contains);
                if (!seat.IsSold || !seat.IsSelected || IsPaidTicket) continue;
                seat.IsSelected = false;
                SelectedSeats.Remove(seat);
                removed = true;
            }
            if (removed)
            {
                UpdateSummary();
                ShowMessage("Một số ghế bạn đang chọn vừa được bán ở nơi khác.", true);
            }
        }

        private void ClearDraftSeats()
        {
            if (IsPaidTicket || SelectedSeats.Count == 0) return;
            foreach (var seat in SelectedSeats) seat.IsSelected = false;
            SelectedSeats.Clear();
            UpdateSummary();
        }

        private void NotifyPrices()
        {
            OnPropertyChanged(nameof(StandardPrice));
            OnPropertyChanged(nameof(VipPrice));
            OnPropertyChanged(nameof(CouplePrice));
        }

        private void UpdateFreeSeats()
        {
            CurrentShowtime.FreeSeats = AllSeats().Where(s => !s.IsSold).Sum(s => s.SeatIDs.Count);
            OnPropertyChanged(nameof(CanPay));
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
