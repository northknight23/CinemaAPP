using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CinemaAPP.Helpers;
using CinemaAPP.Services;
using CinemaAPP.Models;

namespace CinemaAPP.ViewModels
{
    // POS đọc và lưu dữ liệu thật qua các interface dịch vụ (DI từ App.xaml.cs); chỉ cho in sau khi transaction thành công.
    public class SeatMapViewModel : ObservableObject, IActivatable
    {
        private readonly IBookingService bookingService;
        private readonly ICustomerService customerService;
        private readonly IShiftService shiftService;
        private readonly ISessionService sessionService;
        private readonly IDataChangeNotifier dataNotifier;
        private readonly ITimerFactory timerFactory;
        private SynchronizationContext? uiContext;
        private IAppTimer? availabilityTimer;
        private int syncTickCount;
        private Customer? currentMember;
        public decimal StandardPrice => CurrentShowtime.BasePrice;
        public decimal VipPrice => SeatLayout.SeatPrice(CurrentShowtime.BasePrice, SeatType.Vip);
        public decimal CouplePrice => SeatLayout.SeatPrice(CurrentShowtime.BasePrice, SeatType.Couple) * 2;
        public ObservableCollection<MovieShowtimes> Movies { get; } = new();
        public int ShowtimeCount => Movies.Sum(m => m.Showtimes.Count);

        private ShowtimeOption currentShowtime = new();
        private long showtimeSelectionVersion;
        public ShowtimeOption CurrentShowtime
        {
            get => currentShowtime;
            set
            {
                if (ReferenceEquals(currentShowtime, value)) return;
                showtimeSelectionVersion++;
                SetProperty(ref currentShowtime, value);
            }
        }

        public ObservableCollection<SeatRowItem> Rows { get; } = new ObservableCollection<SeatRowItem>();
        public int TotalSeats { get; private set; }

        // Ghế trong đơn, theo thứ tự bấm
        public ObservableCollection<SeatItem> SelectedSeats { get; } = new ObservableCollection<SeatItem>();

        private int selectedCount;
        public int SelectedCount { get => selectedCount; set => SetProperty(ref selectedCount, value); }

        private decimal total;
        public decimal Total { get => total; set => SetProperty(ref total, value); }

        public decimal GrossTotal => SelectedSeats.Sum(s => s.Price);
        public int MemberBalance => IsMemberFound ? currentMember?.Points ?? 0 : 0;
        public int MaxRedeemPoints => Math.Max(0, Math.Min(MemberBalance, (int)decimal.Floor(GrossTotal / 1000m)));
        private string redeemPointsText = "0";
        public string RedeemPointsText
        {
            get => redeemPointsText;
            set
            {
                if (SetProperty(ref redeemPointsText, value))
                    UpdateSummary();
            }
        }
        public bool IsRedemptionValid => int.TryParse(RedeemPointsText, out int points) && points >= 0 && points <= MaxRedeemPoints;
        public int PointsUsed => IsMemberFound && IsRedemptionValid ? int.Parse(RedeemPointsText) : 0;
        public decimal DiscountAmount => PointsUsed * 1000m;
        public string RedemptionHint => IsRedemptionValid
            ? $"Có {MemberBalance} điểm · Dùng tối đa {MaxRedeemPoints} điểm (không vượt tiền vé)"
            : $"Nhập số nguyên từ 0 đến {MaxRedeemPoints} điểm.";

        // Chỉ cộng điểm cho khách thành viên; quy tắc theo loại ghế nằm ở TicketRewards.
        private string pointsText = "—";
        public string PointsText { get => pointsText; set => SetProperty(ref pointsText, value); }

        // ----- Khách thành viên -----
        private string memberPhone = "";
        public string MemberPhone
        {
            get => memberPhone;
            set
            {
                if (SetProperty(ref memberPhone, value))
                {
                    memberSearchVersion++;
                    MemberText = "";      // gõ số khác thì bỏ kết quả tìm cũ & vô hiệu hóa lượt tìm đang chờ
                    IsMemberFound = false;
                    currentMember = null;
                }
            }
        }

        private string memberText = "";
        public string MemberText { get => memberText; set => SetProperty(ref memberText, value); }

        private bool isMemberFound;
        public bool IsMemberFound
        {
            get => isMemberFound;
            set
            {
                if (SetProperty(ref isMemberFound, value))
                {
                    RedeemPointsText = "0";
                    UpdateSummary();
                }
            }
        }

        // ----- Phương thức thanh toán -----
        // 3 cờ Is... để RadioButton Binding vào; gán true cho cờ nào thì đổi phương thức sang cái đó.
        private PaymentMethod method = PaymentMethod.Cash;
        public PaymentMethod Method
        {
            get => method;
            set
            {
                if (SetProperty(ref method, value))
                {
                    OnPropertyChanged(nameof(IsCash));
                    OnPropertyChanged(nameof(IsTransfer));
                    OnPropertyChanged(nameof(IsCard));
                    OnPropertyChanged(nameof(CanPay));
                    RefreshTicket();
                }
            }
        }
        public bool IsCash { get => Method == PaymentMethod.Cash; set { if (value) Method = PaymentMethod.Cash; } }
        public bool IsTransfer { get => Method == PaymentMethod.Transfer; set { if (value) Method = PaymentMethod.Transfer; } }
        public bool IsCard { get => Method == PaymentMethod.Card; set { if (value) Method = PaymentMethod.Card; } }

        // ----- Thu tiền -----
        private string cashText = "";
        public string CashText
        {
            get => cashText;
            set
            {
                if (SetProperty(ref cashText, value))
                    UpdateChange();
            }
        }

        private decimal cash;
        public decimal Cash
        {
            get => cash;
            set
            {
                if (SetProperty(ref cash, value))
                    OnPropertyChanged(nameof(CanPay));
            }
        }

        private string changeText = "0 đ";
        public string ChangeText { get => changeText; set => SetProperty(ref changeText, value); }

        private bool isCashShort;
        public bool IsCashShort { get => isCashShort; set => SetProperty(ref isCashShort, value); }

        // ----- Thông báo cuối cột phải -----
        private string message = "";
        public string Message { get => message; set => SetProperty(ref message, value); }

        private bool isMessageError;
        public bool IsMessageError { get => isMessageError; set => SetProperty(ref isMessageError, value); }

        public ICommand SelectShowtimeCommand { get; }
        public ICommand ToggleSeatCommand { get; }
        public ICommand ClearCommand { get; }
        public ICommand FindMemberCommand { get; }
        public ICommand SetCashCommand { get; }
        public ICommand PayCommand { get; }
        public ICommand ReloadCommand { get; }
        public ICommand CheckoutCommand { get; }

        // View đăng ký sự kiện này để mở hộp thoại in. ViewModel không biết gì về PrintDialog.
        public event EventHandler<PrintableTicket>? PrintRequested;

        private const string ShiftClosedNotice = "Ca hôm nay đã chốt hoặc đã bàn giao, không thể bán thêm vé.";
        private bool isShiftClosed;
        public bool IsShiftClosed
        {
            get => isShiftClosed;
            private set
            {
                if (SetProperty(ref isShiftClosed, value))
                {
                    OnPropertyChanged(nameof(CanPay));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        private bool isBusy;
        public bool IsBusy
        {
            get => isBusy;
            private set
            {
                if (SetProperty(ref isBusy, value))
                {
                    OnPropertyChanged(nameof(CanPay));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }
        private long memberSearchVersion;

        private PrintableTicket? previewTicket;
        public PrintableTicket? PreviewTicket
        {
            get => previewTicket;
            private set
            {
                if (SetProperty(ref previewTicket, value))
                    OnPropertyChanged(nameof(IsPaidTicket));
            }
        }
        public bool IsCashValid => string.IsNullOrWhiteSpace(CashText) || Format.TryParseMoney(CashText) != null;

        public bool IsPaidTicket => PreviewTicket?.Sale != null;
        public bool CanPay => !IsBusy && !IsShiftClosed && CurrentShowtime.CanSell && SelectedCount > 0 && IsRedemptionValid
            && (Method != PaymentMethod.Cash || (IsCashValid && Cash >= Total));
        // Đang xem vé của đơn đã thanh toán và chưa bị hủy
        private bool CanPrint => PreviewTicket is { Sale: { IsCancelled: false } };

        public SeatMapViewModel(
            IBookingService bookingService,
            ICustomerService customerService,
            IShiftService shiftService,
            ISessionService sessionService,
            IDataChangeNotifier dataNotifier,
            ITimerFactory timerFactory)
        {
            this.bookingService = bookingService ?? throw new ArgumentNullException(nameof(bookingService));
            this.customerService = customerService ?? throw new ArgumentNullException(nameof(customerService));
            this.shiftService = shiftService ?? throw new ArgumentNullException(nameof(shiftService));
            this.sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
            this.dataNotifier = dataNotifier ?? throw new ArgumentNullException(nameof(dataNotifier));
            this.timerFactory = timerFactory ?? throw new ArgumentNullException(nameof(timerFactory));

            SelectShowtimeCommand = new AsyncRelayCommand(
                p => p is ShowtimeOption option ? SelectShowtimeAsync(option) : Task.CompletedTask,
                _ => !IsBusy);

            // CommandParameter là chính ô ghế được bấm (trên sơ đồ hoặc trong danh sách đơn)
            ToggleSeatCommand = new RelayCommand(p =>
            {
                if (IsBusy || p is not SeatItem seat || seat.IsSold || seat.IsAisle) return;
                if (IsShiftClosed)
                {
                    ShowMessage(ShiftClosedNotice, true);
                    return;
                }
                if (!CurrentShowtime.CanSell)
                {
                    ShowMessage("Suất đã bắt đầu, chuyển sang ngày khác hoặc không còn mở bán. Hãy chọn suất khác.", true);
                    return;
                }
                seat.IsSelected = !seat.IsSelected;
                if (seat.IsSelected) SelectedSeats.Add(seat);
                else SelectedSeats.Remove(seat);
                Message = "";
                UpdateSummary();
            });

            ClearCommand = new RelayCommand(_ => ResetOrder(),
                _ => !IsBusy && (IsPaidTicket || SelectedCount > 0 || CashText != "" || MemberPhone != ""));

            FindMemberCommand = new AsyncRelayCommand(_ => FindMemberAsync());

            // Tham số: "exact" = vừa đủ tổng tiền, còn lại là số tiền (vd "200000")
            SetCashCommand = new RelayCommand(p =>
            {
                decimal amount = p as string == "exact" ? Total : decimal.Parse((string)p!, CultureInfo.InvariantCulture);
                CashText = amount.ToString("N0", Format.Vi);
            }, p => !IsBusy && (p as string != "exact" || SelectedCount > 0));

            // Tiền mặt phải đưa đủ; chuyển khoản / thẻ thì nhân viên bấm sau khi đã nhận tiền
            PayCommand = new AsyncRelayCommand(_ => PayAsync(), _ => CanPay);
            // Nút cuối cột phải: đã thanh toán thì In vé, chưa thì Thanh toán
            CheckoutCommand = new AsyncRelayCommand(_ => CheckoutAsync(), _ => !IsBusy && (CanPrint || CanPay));
            ReloadCommand = new AsyncRelayCommand(_ => LoadShowtimesAsync(), _ => !IsBusy);
            _ = LoadShowtimesAsync();
        }

        private IEnumerable<SeatItem> AllSeats() => Rows.SelectMany(r => r.Seats).Where(s => !s.IsAisle);

        private DateTime lastAvailabilityCheck = DateTime.Now;

        public void Activate()
        {
            uiContext ??= SynchronizationContext.Current;
            dataNotifier.RoomsChanged -= OnExternalDataChanged;
            dataNotifier.BookingsChanged -= OnExternalDataChanged;
            dataNotifier.RoomsChanged += OnExternalDataChanged;
            dataNotifier.BookingsChanged += OnExternalDataChanged;

            if (availabilityTimer == null)
            {
                availabilityTimer = timerFactory.Create(TimeSpan.FromSeconds(1));
                availabilityTimer.Tick += async (_, _) =>
                {
                    RefreshShowtimeAvailability();
                    syncTickCount++;
                    if (syncTickCount % 3 == 0)
                        await SyncFromDatabaseAsync();
                };
            }

            RefreshShowtimeAvailability();
            availabilityTimer.Start();
        }

        public void Deactivate()
        {
            availabilityTimer?.Stop();
            dataNotifier.RoomsChanged -= OnExternalDataChanged;
            dataNotifier.BookingsChanged -= OnExternalDataChanged;
        }

        private void OnExternalDataChanged()
        {
            if (uiContext != null)
                uiContext.Post(async _ => await SyncFromDatabaseAsync(), null);
            else
                _ = SyncFromDatabaseAsync();
        }

        internal void RefreshShowtimeAvailability()
        {
            DateTime now = DateTime.Now;
            foreach (var show in Movies.SelectMany(m => m.Showtimes))
            {
                if (show.GetStatusBadge(lastAvailabilityCheck) != show.GetStatusBadge(now))
                {
                    show.NotifyAvailabilityChanged();
                    if (show == CurrentShowtime)
                        OnPropertyChanged(nameof(CanPay));
                }
            }
            lastAvailabilityCheck = now;
        }

        private bool QueryIsShiftClosed()
        {
            if (sessionService.CurrentUser is not { IsAdmin: false } user) return false;
            return shiftService.GetForStaff(DateTime.Today, user.Username) != null;
        }

        private bool isSyncing;

        internal async Task SyncFromDatabaseAsync()
        {
            if (isSyncing || IsBusy) return;
            isSyncing = true;
            try
            {
                long selectionVersion = showtimeSelectionVersion;
                int currentShowId = CurrentShowtime.ShowtimeID;
                int currentRoomId = CurrentShowtime.RoomID;

                // Chạy song song 2 truy vấn độc lập: danh sách suất hôm nay & trạng thái chốt ca
                var showtimesTask = Task.Run(() => bookingService.GetTodayShowtimes());
                var shiftTask = Task.Run(QueryIsShiftClosed);
                await Task.WhenAll(showtimesTask, shiftTask);

                var latestMovies = MovieShowtimes.GroupFrom(showtimesTask.Result);
                bool shiftClosed = shiftTask.Result;
                var latestCurrent = latestMovies.SelectMany(m => m.Showtimes)
                    .FirstOrDefault(s => s.ShowtimeID == currentShowId);
                int seatRoomId = latestCurrent?.RoomID ?? currentRoomId;

                List<Seat>? latestSeats = null;
                HashSet<int>? latestSoldIds = null;
                if (currentShowId > 0 && seatRoomId > 0)
                {
                    // Chạy song song 2 truy vấn độc lập: sơ đồ ghế vật lý & danh sách ghế đã bán
                    var seatsTask = Task.Run(() => bookingService.GetSeats(seatRoomId));
                    var soldTask = Task.Run(() => bookingService.GetSoldSeatIds(currentShowId));
                    await Task.WhenAll(seatsTask, soldTask);
                    latestSeats = seatsTask.Result;
                    latestSoldIds = soldTask.Result;
                }

                // Bỏ kết quả cũ cả khi người dùng đổi suất hoặc đang thanh toán.
                if (selectionVersion != showtimeSelectionVersion || IsBusy) return;

                // 0. Đồng bộ trạng thái chốt ca của nhân viên hiện tại
                bool wasShiftClosed = IsShiftClosed;
                IsShiftClosed = shiftClosed;
                if (shiftClosed && !wasShiftClosed)
                {
                    if (!IsPaidTicket && SelectedSeats.Count > 0)
                    {
                        foreach (var s in SelectedSeats) s.IsSelected = false;
                        SelectedSeats.Clear();
                        UpdateSummary();
                    }
                    ShowMessage(ShiftClosedNotice, true);
                }
                else if (!shiftClosed && wasShiftClosed && Message == ShiftClosedNotice)
                {
                    Message = "";
                }

                // 1. Đồng bộ danh sách phim & suất chiếu hôm nay (poster, thể loại, độ tuổi, giá, giờ, phòng, định dạng, ghế trống...)
                var oldMovie = Movies.FirstOrDefault(m => m.Showtimes.Contains(CurrentShowtime));
                int oldMovieId = oldMovie?.MovieID ?? 0;
                string oldMovieTitle = CurrentShowtime.MovieTitle;
                int oldRoomId = CurrentShowtime.RoomID;
                decimal oldBasePrice = CurrentShowtime.BasePrice;
                DateTime oldStartTime = CurrentShowtime.StartTime;
                int oldDurationMin = CurrentShowtime.DurationMin;
                string oldRoomName = CurrentShowtime.RoomName;
                string oldShowFormat = CurrentShowtime.ShowFormat;
                string oldAudioType = CurrentShowtime.AudioType;
                string oldAgeRating = oldMovie?.AgeRating ?? "";

                var currentFlat = Movies.SelectMany(m => m.Showtimes).ToList();
                var currentIds = currentFlat.Select(s => s.ShowtimeID).ToList();
                var latestFlat = latestMovies.SelectMany(m => m.Showtimes).ToList();
                var latestIds = latestFlat.Select(s => s.ShowtimeID).ToList();
                var lookup = latestFlat.ToDictionary(s => s.ShowtimeID);

                bool sameStructure = currentIds.SequenceEqual(latestIds)
                    && Movies.Select(m => m.MovieID).SequenceEqual(latestMovies.Select(m => m.MovieID))
                    && currentFlat.All(existing =>
                        lookup.TryGetValue(existing.ShowtimeID, out var src)
                        && existing.MovieTitle == src.MovieTitle);

                if (sameStructure)
                {
                    var movieLookup = latestMovies.ToDictionary(m => m.MovieID);
                    foreach (var existingMovie in Movies)
                    {
                        if (movieLookup.TryGetValue(existingMovie.MovieID, out var srcMovie))
                        {
                            existingMovie.Title = srcMovie.Title;
                            existingMovie.AgeRating = srcMovie.AgeRating;
                            existingMovie.Genre = srcMovie.Genre;
                            existingMovie.DurationMin = srcMovie.DurationMin;
                            existingMovie.PosterPath = srcMovie.PosterPath;
                        }
                    }
                    foreach (var existing in currentFlat)
                    {
                        var src = lookup[existing.ShowtimeID];
                        existing.MovieID = src.MovieID;
                        existing.RoomID = src.RoomID;
                        existing.RoomName = src.RoomName;
                        existing.StartTime = src.StartTime;
                        existing.DurationMin = src.DurationMin;
                        existing.BasePrice = src.BasePrice;
                        existing.ShowFormat = src.ShowFormat;
                        existing.AudioType = src.AudioType;
                        existing.FreeSeats = src.FreeSeats;
                    }
                }
                else
                {
                    Movies.Clear();
                    foreach (var m in latestMovies) Movies.Add(m);
                    var restored = latestFlat.FirstOrDefault(s => s.ShowtimeID == currentShowId);
                    if (restored != null)
                    {
                        restored.IsCurrent = true;
                        var parent = Movies.FirstOrDefault(m => m.Showtimes.Contains(restored));
                        if (parent != null) parent.IsCurrent = true;
                        CurrentShowtime = restored;
                    }
                    else if (currentShowId > 0)
                    {
                        // Suất đang chọn đã bị chuyển sang ngày khác, bị hủy hoặc phim ngừng chiếu -> xóa sơ đồ và chặn thanh toán ngay
                        Rows.Clear();
                        TotalSeats = 0;
                        CurrentShowtime = new ShowtimeOption();
                        OnPropertyChanged(nameof(TotalSeats));
                        OnPropertyChanged(nameof(StandardPrice));
                        OnPropertyChanged(nameof(VipPrice));
                        OnPropertyChanged(nameof(CouplePrice));
                        OnPropertyChanged(nameof(ShowtimeCount));
                        if (!IsPaidTicket)
                        {
                            foreach (var s in SelectedSeats) s.IsSelected = false;
                            SelectedSeats.Clear();
                            UpdateSummary();
                            ShowMessage("Suất chiếu đang chọn đã chuyển sang ngày khác hoặc không còn mở bán hôm nay. Vui lòng chọn suất khác.", true);
                        }
                        OnPropertyChanged(nameof(CanPay));
                        CommandManager.InvalidateRequerySuggested();
                        return;
                    }
                    else
                    {
                        var first = latestFlat.FirstOrDefault(s => s.CanSell);
                        if (first != null)
                        {
                            await SelectShowtimeAsync(first);
                            OnPropertyChanged(nameof(ShowtimeCount));
                            return;
                        }
                    }
                    OnPropertyChanged(nameof(ShowtimeCount));
                }

                var currentMovie = Movies.FirstOrDefault(m => m.Showtimes.Contains(CurrentShowtime));
                int newMovieId = currentMovie?.MovieID ?? 0;
                string newAgeRating = currentMovie?.AgeRating ?? "";
                bool movieChanged = currentShowId > 0
                    && CurrentShowtime.ShowtimeID == currentShowId
                    && newMovieId != oldMovieId;
                bool startTimeChanged = currentShowId > 0
                    && CurrentShowtime.ShowtimeID == currentShowId
                    && CurrentShowtime.StartTime != oldStartTime;
                bool formatOrAudioChanged = currentShowId > 0
                    && CurrentShowtime.ShowtimeID == currentShowId
                    && (!string.Equals(CurrentShowtime.ShowFormat.Trim(), oldShowFormat.Trim(), StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(CurrentShowtime.AudioType.Trim(), oldAudioType.Trim(), StringComparison.OrdinalIgnoreCase));
                bool priceOrRoomChanged = currentShowId > 0
                    && CurrentShowtime.ShowtimeID == currentShowId
                    && (CurrentShowtime.BasePrice != oldBasePrice || CurrentShowtime.RoomID != oldRoomId);
                bool metaChanged = currentShowId > 0
                    && CurrentShowtime.ShowtimeID == currentShowId
                    && (CurrentShowtime.DurationMin != oldDurationMin
                        || CurrentShowtime.RoomName != oldRoomName
                        || CurrentShowtime.MovieTitle != oldMovieTitle
                        || newAgeRating != oldAgeRating);

                if (priceOrRoomChanged)
                {
                    OnPropertyChanged(nameof(StandardPrice));
                    OnPropertyChanged(nameof(VipPrice));
                    OnPropertyChanged(nameof(CouplePrice));
                }

                // 2. Đồng bộ sơ đồ ghế (ghế đã bán / chưa bán & thay đổi giá / cấu trúc phòng từ Admin)
                if (currentShowId > 0 && latestSeats != null && latestSoldIds != null)
                {
                    var currentSeatIds = AllSeats().SelectMany(s => s.SeatIDs).ToList();
                    var latestSeatIds = latestSeats.Select(s => s.SeatID).ToList();

                    if (priceOrRoomChanged || !currentSeatIds.SequenceEqual(latestSeatIds))
                    {
                        // Cấu trúc ghế phòng chiếu hoặc giá/phòng suất vừa được Admin cập nhật -> dựng lại sơ đồ ghế
                        Rows.Clear();
                        var rebuilt = SeatMapBuilder.BuildSeatRows(latestSeats, CurrentShowtime.BasePrice, latestSoldIds);
                        foreach (var row in rebuilt) Rows.Add(row);
                        TotalSeats = latestSeats.Count;
                        OnPropertyChanged(nameof(TotalSeats));

                        if (!IsPaidTicket && SelectedSeats.Count > 0)
                        {
                            foreach (var s in SelectedSeats) s.IsSelected = false;
                            SelectedSeats.Clear();
                            UpdateSummary();
                            ShowMessage(movieChanged
                                ? "Suất chiếu vừa được đổi sang phim khác, vui lòng xác nhận lại với khách và chọn lại ghế."
                                : startTimeChanged
                                ? "Giờ chiếu của suất vừa thay đổi, vui lòng xác nhận lại với khách và chọn lại ghế."
                                : formatOrAudioChanged
                                ? "Định dạng hoặc âm thanh của suất vừa thay đổi, vui lòng xác nhận lại với khách và chọn lại ghế."
                                : priceOrRoomChanged
                                ? "Thông tin suất chiếu (giá/phòng) vừa được cập nhật, vui lòng chọn lại ghế."
                                : "Sơ đồ ghế của phòng vừa được cập nhật, vui lòng chọn lại ghế.", true);
                        }
                    }
                    else
                    {
                        bool deselectedAny = false;
                        foreach (var seat in AllSeats())
                        {
                            bool soldNow = seat.SeatIDs.Any(latestSoldIds.Contains);
                            seat.IsSold = soldNow;
                            if (soldNow && seat.IsSelected && !IsPaidTicket)
                            {
                                seat.IsSelected = false;
                                SelectedSeats.Remove(seat);
                                deselectedAny = true;
                            }
                        }
                        if ((movieChanged || startTimeChanged || formatOrAudioChanged) && !IsPaidTicket && SelectedSeats.Count > 0)
                        {
                            foreach (var s in SelectedSeats) s.IsSelected = false;
                            SelectedSeats.Clear();
                            UpdateSummary();
                            ShowMessage(movieChanged
                                ? "Suất chiếu vừa được đổi sang phim khác, vui lòng xác nhận lại với khách và chọn lại ghế."
                                : startTimeChanged
                                ? "Giờ chiếu của suất vừa thay đổi, vui lòng xác nhận lại với khách và chọn lại ghế."
                                : "Định dạng hoặc âm thanh của suất vừa thay đổi, vui lòng xác nhận lại với khách và chọn lại ghế.", true);
                        }
                        else if (deselectedAny)
                        {
                            UpdateSummary();
                            ShowMessage("Một số ghế bạn đang chọn vừa được bán ở nơi khác.", true);
                        }
                    }

                    if (!movieChanged && !startTimeChanged && !formatOrAudioChanged && !priceOrRoomChanged && metaChanged && !IsPaidTicket)
                        RefreshTicket();

                    CurrentShowtime.FreeSeats = AllSeats().Where(s => !s.IsSold).Sum(s => s.SeatIDs.Count);
                    OnPropertyChanged(nameof(CanPay));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
            catch
            {
                // Bỏ qua lỗi thoáng qua khi đồng bộ nền
            }
            finally
            {
                isSyncing = false;
            }
        }

        internal async Task LoadShowtimesAsync()
        {
            if (IsBusy) return;
            IsBusy = true;
            ResetOrder();
            Rows.Clear();
            Movies.Clear();
            TotalSeats = 0;
            CurrentShowtime = new ShowtimeOption();
            OnPropertyChanged(nameof(ShowtimeCount));
            OnPropertyChanged(nameof(TotalSeats));

            ShowtimeOption? first = null;
            try
            {
                // Chạy song song: tải suất hôm nay & kiểm tra trạng thái chốt ca
                var showtimesTask = Task.Run(() => bookingService.GetTodayShowtimes());
                var shiftTask = Task.Run(QueryIsShiftClosed);
                await Task.WhenAll(showtimesTask, shiftTask);

                IsShiftClosed = shiftTask.Result;
                foreach (var movie in MovieShowtimes.GroupFrom(showtimesTask.Result)) Movies.Add(movie);
                first = Movies.SelectMany(m => m.Showtimes).FirstOrDefault(s => s.CanSell);
                if (first == null)
                {
                    if (IsShiftClosed) ShowMessage(ShiftClosedNotice, true);
                    else ShowMessage("Không có suất còn mở bán hôm nay. Kiểm tra lịch chiếu hoặc bấm Tải lại.", false);
                }
            }
            catch (Exception ex)
            {
                ShowMessage("Không tải được suất chiếu từ SQL Server: " + ex.Message, true);
            }
            finally
            {
                OnPropertyChanged(nameof(ShowtimeCount));
                OnPropertyChanged(nameof(TotalSeats));
                IsBusy = false;
            }

            if (first != null)
                await SelectShowtimeAsync(first);
        }

        private async Task LoadSeatMapAsync(int roomId, int showtimeId, decimal basePrice, long expectedVersion)
        {
            // Chạy song song: lấy sơ đồ ghế vật lý & danh sách ghế đã bán
            var seatsTask = Task.Run(() => bookingService.GetSeats(roomId));
            var soldTask = Task.Run(() => bookingService.GetSoldSeatIds(showtimeId));
            await Task.WhenAll(seatsTask, soldTask);

            if (expectedVersion != showtimeSelectionVersion) return;

            var seats = seatsTask.Result;
            var sold = soldTask.Result;
            var rows = SeatMapBuilder.BuildSeatRows(seats, basePrice, sold);
            Rows.Clear();
            foreach (var row in rows) Rows.Add(row);
            TotalSeats = seats.Count;
            CurrentShowtime.FreeSeats = rows.SelectMany(r => r.Seats).Where(s => !s.IsAisle && !s.IsSold).Sum(s => s.SeatIDs.Count);
            OnPropertyChanged(nameof(TotalSeats));
        }

        // Đổi suất: bỏ đơn đang làm dở và tải song song sơ đồ ghế + ghế đã bán ở luồng nền.
        internal async Task SelectShowtimeAsync(ShowtimeOption option)
        {
            if (option == CurrentShowtime) return;
            if (!option.CanSell)
            {
                ShowMessage("Suất đã bắt đầu hoặc hết vé. Hãy tải lại danh sách.", true);
                return;
            }
            foreach (MovieShowtimes movie in Movies)
            {
                foreach (ShowtimeOption show in movie.Showtimes) show.IsCurrent = show == option;
                movie.IsCurrent = movie.Showtimes.Contains(option);
            }
            CurrentShowtime = option;
            long version = showtimeSelectionVersion;
            ResetOrder();
            Rows.Clear();
            OnPropertyChanged(nameof(StandardPrice));
            OnPropertyChanged(nameof(VipPrice));
            OnPropertyChanged(nameof(CouplePrice));
            try
            {
                await LoadSeatMapAsync(option.RoomID, option.ShowtimeID, option.BasePrice, version);
                if (version == showtimeSelectionVersion && IsShiftClosed)
                    ShowMessage(ShiftClosedNotice, true);
            }
            catch (Exception ex)
            {
                if (version == showtimeSelectionVersion)
                    ShowMessage("Không tải được sơ đồ ghế: " + ex.Message, true);
            }
        }

        // Tra cứu thành viên ở luồng nền để nhân viên vẫn bấm chọn ghế mượt trên UI.
        private async Task FindMemberAsync()
        {
            long version = ++memberSearchVersion;
            IsMemberFound = false;
            currentMember = null;
            string phone = MemberPhone.Trim();
            if (phone.Length is < 9 or > 15 || !phone.All(char.IsDigit))
            {
                MemberText = "Nhập số điện thoại hợp lệ (9–15 chữ số).";
                return;
            }
            MemberText = "Đang tìm thành viên…";
            try
            {
                var found = await Task.Run(() => customerService.FindByPhone(phone));
                if (version != memberSearchVersion || MemberPhone.Trim() != phone) return;
                currentMember = found;
                IsMemberFound = currentMember != null;
                MemberText = currentMember == null ? "Không tìm thấy thành viên, có thể bán như khách vãng lai."
                    : $"{currentMember.FullName} · {currentMember.Points} điểm";
            }
            catch (Exception ex)
            {
                if (version == memberSearchVersion && MemberPhone.Trim() == phone)
                    MemberText = "Không tìm được khách từ SQL Server: " + ex.Message;
            }
        }

        // Thay cho Checkout_Click ở code-behind
        private async Task CheckoutAsync()
        {
            if (CanPrint) await RequestPrintAsync(PreviewTicket!);
            else if (CanPay) await PayAsync();
        }

        private async Task RequestPrintAsync(PrintableTicket ticket)
        {
            int bookingId = ticket.Sale!.BookingID;
            bool paid;
            try
            {
                paid = await Task.Run(() => bookingService.IsBookingPaid(bookingId));
            }
            catch (Exception ex)
            {
                ShowMessage("Không kiểm tra được đơn trên SQL Server: " + ex.Message, true);
                return;
            }
            if (!paid)
            {
                ShowMessage("Đơn đã hủy hoặc không còn hợp lệ để in.", true);
                return;
            }
            PrintRequested?.Invoke(this, ticket);
        }

        // Kiểm tra bất đồng bộ trên CSDL đơn còn ở trạng thái Paid không (tránh đứng giao diện lúc in vé).
        // View gọi lại hàm này sau khi người dùng chọn xong máy in.
        public async Task<bool> IsStillPaidAsync(PrintableTicket ticket)
        {
            if (ticket.Sale == null) return false;
            int bookingId = ticket.Sale.BookingID;
            try
            {
                if (await Task.Run(() => bookingService.IsBookingPaid(bookingId)))
                    return true;
                ShowMessage("Đơn đã hủy hoặc không còn hợp lệ để in.", true);
            }
            catch (Exception ex)
            {
                ShowMessage("Không kiểm tra được đơn trên SQL Server: " + ex.Message, true);
            }
            return false;
        }

        public void ReportPrintError() =>
            ShowMessage("Không gửi được vé đến máy in. Hãy kiểm tra máy in và thử lại.", true);

        private async Task PayAsync()
        {
            UpdateSummary();
            if (IsBusy) return;
            if (IsShiftClosed) { ShowMessage(ShiftClosedNotice, true); return; }
            if (!CanPay) { ShowMessage("Kiểm tra suất chiếu, tiền thanh toán và số điểm sử dụng.", true); return; }
            if (sessionService.CurrentUser is not { IsAdmin: false } user)
            {
                ShowMessage("Cần đăng nhập tài khoản nhân viên để thanh toán.", true);
                return;
            }

            // Chụp toàn bộ dữ liệu đơn (kèm phim, giờ chiếu, định dạng, âm thanh đang xác nhận với khách) trên UI thread trước khi đẩy sang luồng nền
            int accountId = user.AccountID;
            int showtimeId = CurrentShowtime.ShowtimeID;
            int roomId = CurrentShowtime.RoomID;
            decimal basePrice = CurrentShowtime.BasePrice;
            int expectedMovieId = CurrentShowtime.MovieID > 0
                ? CurrentShowtime.MovieID
                : Movies.FirstOrDefault(m => m.Showtimes.Contains(CurrentShowtime))?.MovieID ?? 0;
            DateTime expectedShowStart = CurrentShowtime.StartTime;
            string expectedShowFormat = CurrentShowtime.ShowFormat ?? "";
            string expectedAudioType = CurrentShowtime.AudioType ?? "";
            if (expectedMovieId <= 0 || expectedShowStart == default)
            {
                ShowMessage("Thông tin phim hoặc giờ chiếu chưa hợp lệ. Hãy tải lại danh sách và chọn lại suất.", true);
                return;
            }
            long version = showtimeSelectionVersion;
            int? customerId = IsMemberFound ? currentMember?.CustomerID : null;
            PaymentMethod method = Method;
            decimal cash = Cash;
            int pointsUsed = PointsUsed;
            var quotes = SelectedSeats.SelectMany(s => s.SeatIDs
                .Select(id => new SeatQuote(id, s.Price / s.SeatIDs.Count))).ToArray();

            memberSearchVersion++;
            IsBusy = true;
            ShowMessage("Đang lưu đơn thanh toán…", false);
            Booking sale;
            try
            {
                // Transaction ghi đơn chạy tuần tự ở luồng nền: UI không treo và không bấm đúp được
                sale = await Task.Run(() => bookingService.CreateBooking(accountId, showtimeId,
                    customerId, method, cash, pointsUsed, quotes,
                    expectedMovieId, expectedShowStart, expectedShowFormat, expectedAudioType));
            }
            catch (Exception ex)
            {
                foreach (var seat in SelectedSeats) seat.IsSelected = false;
                SelectedSeats.Clear();
                UpdateSummary();
                IsBusy = false;
                try { await SyncFromDatabaseAsync(); } catch { /* Giữ lỗi lưu đơn làm thông báo chính. */ }
                string text = ex is PaymentPersistenceException
                    ? ex.Message
                    : "Chưa thanh toán: " + ex.Message;
                ShowMessage(text, true);
                return;
            }

            try
            {
                var paidTicket = CreateTicket(sale);
                ResetOrder();
                PreviewTicket = paidTicket;
                string message = $"Đã lưu đơn {sale.BookingID} vào SQL Server: {Format.Money(sale.TotalAmount)}.";
                bool reloadFailed = false;
                try
                {
                    await LoadSeatMapAsync(roomId, showtimeId, basePrice, version);
                }
                catch
                {
                    reloadFailed = true;
                    message += " Tuy nhiên chưa tải lại được sơ đồ ghế mới; bấm Tải lại khi kết nối ổn định.";
                }
                ShowMessage(message, reloadFailed);
            }
            finally
            {
                IsBusy = false;
            }
        }

        // Xóa đơn đang làm: bỏ chọn ghế, tiền khách đưa, khách thành viên, về lại tiền mặt.
        private void ResetOrder()
        {
            memberSearchVersion++;
            foreach (SeatItem s in SelectedSeats) s.IsSelected = false;
            SelectedSeats.Clear();
            RedeemPointsText = "0";
            CashText = "";
            MemberPhone = "";
            MemberText = "";
            currentMember = null;
            IsMemberFound = false;
            Method = PaymentMethod.Cash;
            Message = "";
            UpdateSummary();
        }

        private void UpdateSummary()
        {
            SelectedCount = SelectedSeats.Sum(s => s.SeatIDs.Count);
            Total = GrossTotal - DiscountAmount;
            OnPropertyChanged(nameof(MemberBalance));
            OnPropertyChanged(nameof(MaxRedeemPoints));
            OnPropertyChanged(nameof(RedemptionHint));
            OnPropertyChanged(nameof(IsRedemptionValid));

            UpdatePoints();
            UpdateChange();
            OnPropertyChanged(nameof(CanPay));
            PreviewTicket = SelectedCount > 0 ? CreateTicket() : null;
        }

        private void RefreshTicket()
        {
            if (SelectedCount > 0)
                PreviewTicket = CreateTicket();
        }

        private PrintableTicket CreateTicket(Booking? sale = null)
        {
            if (sale != null)
            {
                var showFromDb = new ShowtimeOption
                {
                    ShowtimeID = CurrentShowtime.ShowtimeID,
                    RoomID = CurrentShowtime.RoomID,
                    StartTime = sale.ShowStart,
                    BasePrice = CurrentShowtime.BasePrice,
                    ShowFormat = sale.ShowFormat,
                    AudioType = sale.AudioType,
                    MovieTitle = sale.MovieTitle,
                    DurationMin = sale.DurationMin,
                    RoomName = sale.RoomName,
                };
                var paidSeats = sale.Seats.Select(s => new TicketSeat(s.Label, s.Type, s.Price)).ToArray();
                return new PrintableTicket(showFromDb, sale.AgeRating, sale.StaffName,
                    sale.PaymentMethod ?? Method, sale.CustomerID.HasValue, sale.PointsUsed, paidSeats, sale);
            }

            string ageRating = Movies.FirstOrDefault(m => m.Showtimes.Contains(CurrentShowtime))?.AgeRating ?? "";
            string staffName = sessionService.CurrentUser?.FullName ?? "Quản trị viên";
            return new PrintableTicket(CurrentShowtime, ageRating, staffName, Method, IsMemberFound, PointsUsed,
                SelectedSeats.Select(s => new TicketSeat(s.Label, s.Type, s.Price)).ToArray(), null);
        }

        private void UpdatePoints()
        {
            PointsText = IsMemberFound
                ? $"+{TicketRewards.Calculate(SelectedSeats.Select(s => (s.Type, s.Price)), DiscountAmount)} điểm" : "—";
        }

        // Tiền khách đưa phải là số nguyên không âm hợp lệ (vd "200.000" hay "200000").
        private void UpdateChange()
        {
            decimal? parsed = Format.TryParseMoney(CashText);
            bool hasText = !string.IsNullOrWhiteSpace(CashText);
            Cash = parsed ?? 0;
            if (hasText && parsed == null)
            {
                IsCashShort = true;
                ChangeText = "Số tiền không hợp lệ";
            }
            else
            {
                IsCashShort = Cash > 0 && Cash < Total;
                ChangeText = IsCashShort ? "Còn thiếu " + Format.Money(Total - Cash) : Format.Money(Math.Max(0, Cash - Total));
            }
            OnPropertyChanged(nameof(IsCashValid));
            OnPropertyChanged(nameof(CanPay));
        }

        private void ShowMessage(string text, bool isError)
        {
            IsMessageError = isError;
            Message = text;
        }
    }
}
