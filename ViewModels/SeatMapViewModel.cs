using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CinemaAPP.Helpers;
using CinemaAPP.Services;
using CinemaAPP.Models;

namespace CinemaAPP.ViewModels
{
    // POS đọc và lưu dữ liệu thật qua các interface dịch vụ (DI từ App.xaml.cs); chỉ cho in sau khi transaction thành công.
    public partial class SeatMapViewModel : ObservableObject, IActivatable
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
        // Phiên của sơ đồ, kể cả khi mã suất không đổi nhưng dữ liệu ghế đã mới hơn.
        private long seatMapVersion;
        public ShowtimeOption CurrentShowtime
        {
            get => currentShowtime;
            set
            {
                if (ReferenceEquals(currentShowtime, value)) return;
                seatMapVersion++;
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
        private bool isLoadError;
        public string Message
        {
            get => !HasSyncWarning ? message
                : message.Length == 0 ? SyncWarning : $"{message}\n{SyncWarning}";
            set => SetProperty(ref message, value);
        }

        private bool isMessageError;
        public bool IsMessageError { get => isMessageError || HasSyncWarning; set => SetProperty(ref isMessageError, value); }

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
                var (movies, shiftClosed) = await ReadScheduleAsync();
                IsShiftClosed = shiftClosed;
                foreach (var movie in movies) Movies.Add(movie);
                first = Movies.SelectMany(m => m.Showtimes).FirstOrDefault(s => s.CanSell);
                if (first == null)
                {
                    ResetSyncFailures();
                    if (IsShiftClosed) ShowMessage(ShiftClosedNotice, true);
                    else ShowMessage("Không có suất còn mở bán hôm nay. Kiểm tra lịch chiếu hoặc bấm Tải lại.", false);
                }
            }
            catch (Exception ex)
            {
                ShowMessage("Không tải được suất chiếu từ SQL Server: " + ex.Message, true, loadError: true);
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
            var (seats, sold) = await ReadSeatMapAsync(roomId, showtimeId);

            if (expectedVersion != seatMapVersion) return;

            RebuildSeatMap(seats, basePrice, sold);
            UpdateFreeSeats();
            ResetSyncFailures();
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
            long version = seatMapVersion;
            ResetOrder();
            Rows.Clear();
            NotifyPrices();
            try
            {
                await LoadSeatMapAsync(option.RoomID, option.ShowtimeID, option.BasePrice, version);
                if (version == seatMapVersion && IsShiftClosed)
                    ShowMessage(ShiftClosedNotice, true);
            }
            catch (Exception ex)
            {
                if (version == seatMapVersion)
                    ShowMessage("Không tải được sơ đồ ghế: " + ex.Message, true, loadError: true);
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
            // Kết quả đồng bộ bắt đầu trước thanh toán không được mở lại ghế vừa bán.
            long version = ++seatMapVersion;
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
                await SyncFromDatabaseAsync();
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

        private void ShowMessage(string text, bool isError, bool loadError = false)
        {
            isLoadError = loadError;
            IsMessageError = isError;
            Message = text;
        }
    }
}
