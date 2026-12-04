using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CinemaAPP.Helpers;
using CinemaAPP.Services;
using CinemaAPP.Models;
using Microsoft.Data.SqlClient;

namespace CinemaAPP.ViewModels
{
    // POS đọc và lưu dữ liệu thật qua BookingService; chỉ cho in sau khi transaction thành công.
    public class SeatMapDemoViewModel : ObservableObject, IActivatable
    {
        private readonly BookingService bookingService;
        private readonly CustomerService customerService = new();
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
                    MemberText = "";      // gõ số khác thì bỏ kết quả tìm cũ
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

        private readonly ShiftService shiftService = new();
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
        public bool IsPaidTicket => PreviewTicket?.Sale != null;
        public bool CanPay => !IsShiftClosed && CurrentShowtime.CanSell && SelectedCount > 0 && IsRedemptionValid && (Method != PaymentMethod.Cash || Cash >= Total);
        // Đang xem vé của đơn đã thanh toán và chưa bị hủy
        private bool CanPrint => PreviewTicket is { Sale: { IsCancelled: false } };

        public SeatMapDemoViewModel()
            : this(new BookingService(), DataChangeNotifier.Default, DispatcherTimerFactory.Default)
        {
        }

        public SeatMapDemoViewModel(
            BookingService bookingService,
            IDataChangeNotifier dataNotifier,
            ITimerFactory timerFactory)
        {
            this.bookingService = bookingService;
            this.dataNotifier = dataNotifier;
            this.timerFactory = timerFactory;

            SelectShowtimeCommand = new RelayCommand(p =>
            {
                if (p is ShowtimeOption option) SelectShowtime(option);
            });

            // CommandParameter là chính ô ghế được bấm (trên sơ đồ hoặc trong danh sách đơn)
            ToggleSeatCommand = new RelayCommand(p =>
            {
                if (p is not SeatItem seat || seat.IsSold || seat.IsAisle) return;
                if (IsShiftClosed)
                {
                    ShowMessage(ShiftClosedNotice, true);
                    return;
                }
                if (CurrentShowtime.StartTime <= DateTime.Now)
                {
                    ShowMessage("Suất đã bắt đầu, hãy chọn suất khác.", true);
                    return;
                }
                seat.IsSelected = !seat.IsSelected;
                if (seat.IsSelected) SelectedSeats.Add(seat);
                else SelectedSeats.Remove(seat);
                Message = "";
                UpdateSummary();
            });

            ClearCommand = new RelayCommand(_ => ResetOrder(), _ => IsPaidTicket || SelectedCount > 0 || CashText != "" || MemberPhone != "");

            FindMemberCommand = new RelayCommand(_ => FindMember());

            // Tham số: "exact" = vừa đủ tổng tiền, còn lại là số tiền (vd "200000")
            SetCashCommand = new RelayCommand(p =>
            {
                decimal amount = p as string == "exact" ? Total : decimal.Parse((string)p!, CultureInfo.InvariantCulture);
                CashText = amount.ToString("N0", Format.Vi);
            }, p => p as string != "exact" || SelectedCount > 0);

            // Tiền mặt phải đưa đủ; chuyển khoản / thẻ thì nhân viên bấm sau khi đã nhận tiền
            PayCommand = new RelayCommand(_ => Pay(), _ => CanPay);
            // Nút cuối cột phải: đã thanh toán thì In vé, chưa thì Thanh toán
            CheckoutCommand = new RelayCommand(_ => Checkout(), _ => CanPrint || CanPay);
            ReloadCommand = new RelayCommand(_ => LoadShowtimes());
            LoadShowtimes();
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
            if (AppSession.CurrentUser is not { IsAdmin: false } user) return false;
            return shiftService.GetForStaff(DateTime.Today, user.Username) != null;
        }

        private bool isSyncing;

        internal async Task SyncFromDatabaseAsync()
        {
            if (isSyncing) return;
            isSyncing = true;
            try
            {
                long selectionVersion = showtimeSelectionVersion;
                int currentShowId = CurrentShowtime.ShowtimeID;
                int currentRoomId = CurrentShowtime.RoomID;

                var (latestMovies, latestSeats, latestSoldIds, shiftClosed) = await Task.Run(() =>
                {
                    var mList = MovieShowtimes.GroupFrom(bookingService.GetTodayShowtimes());
                    var latestCurrent = mList.SelectMany(m => m.Showtimes)
                        .FirstOrDefault(s => s.ShowtimeID == currentShowId);
                    int seatRoomId = latestCurrent?.RoomID ?? currentRoomId;

                    List<Seat>? seats = null;
                    HashSet<int>? sold = null;
                    if (currentShowId > 0 && seatRoomId > 0)
                    {
                        seats = bookingService.GetSeats(seatRoomId);
                        sold = bookingService.GetSoldSeatIds(currentShowId);
                    }
                    bool closed = QueryIsShiftClosed();
                    return (mList, seats, sold, closed);
                });

                // Bỏ kết quả cũ cả khi người dùng đổi suất rồi quay lại suất ban đầu.
                if (selectionVersion != showtimeSelectionVersion) return;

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

                // 1. Đồng bộ danh sách phim & suất chiếu hôm nay (giá, giờ, phòng, định dạng, ghế trống...)
                int oldRoomId = CurrentShowtime.RoomID;
                decimal oldBasePrice = CurrentShowtime.BasePrice;
                DateTime oldStartTime = CurrentShowtime.StartTime;
                int oldDurationMin = CurrentShowtime.DurationMin;
                string oldRoomName = CurrentShowtime.RoomName;
                string oldShowFormat = CurrentShowtime.ShowFormat;
                string oldAudioType = CurrentShowtime.AudioType;

                var currentFlat = Movies.SelectMany(m => m.Showtimes).ToList();
                var currentIds = currentFlat.Select(s => s.ShowtimeID).ToList();
                var latestFlat = latestMovies.SelectMany(m => m.Showtimes).ToList();
                var latestIds = latestFlat.Select(s => s.ShowtimeID).ToList();
                var lookup = latestFlat.ToDictionary(s => s.ShowtimeID);

                bool sameStructure = currentIds.SequenceEqual(latestIds)
                    && currentFlat.All(existing =>
                        lookup.TryGetValue(existing.ShowtimeID, out var src)
                        && existing.MovieTitle == src.MovieTitle);

                if (sameStructure)
                {
                    foreach (var existing in currentFlat)
                    {
                        var src = lookup[existing.ShowtimeID];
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
                    else if (currentShowId == 0)
                    {
                        var first = latestFlat.FirstOrDefault(s => s.CanSell);
                        if (first != null)
                        {
                            SelectShowtime(first);
                            OnPropertyChanged(nameof(ShowtimeCount));
                            return;
                        }
                    }
                    OnPropertyChanged(nameof(ShowtimeCount));
                }

                bool priceOrRoomChanged = currentShowId > 0
                    && CurrentShowtime.ShowtimeID == currentShowId
                    && (CurrentShowtime.BasePrice != oldBasePrice || CurrentShowtime.RoomID != oldRoomId);
                bool metaChanged = currentShowId > 0
                    && CurrentShowtime.ShowtimeID == currentShowId
                    && (CurrentShowtime.StartTime != oldStartTime
                        || CurrentShowtime.DurationMin != oldDurationMin
                        || CurrentShowtime.RoomName != oldRoomName
                        || CurrentShowtime.ShowFormat != oldShowFormat
                        || CurrentShowtime.AudioType != oldAudioType);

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
                            ShowMessage(priceOrRoomChanged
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
                        if (deselectedAny)
                        {
                            UpdateSummary();
                            ShowMessage("Một số ghế bạn đang chọn vừa được bán ở nơi khác.", true);
                        }
                    }

                    if (!priceOrRoomChanged && metaChanged && !IsPaidTicket)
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

        private void LoadShowtimes()
        {
            ResetOrder();
            Rows.Clear();
            Movies.Clear();
            TotalSeats = 0;
            CurrentShowtime = new ShowtimeOption();
            try
            {
                IsShiftClosed = QueryIsShiftClosed();
                foreach (var movie in MovieShowtimes.GroupFrom(bookingService.GetTodayShowtimes())) Movies.Add(movie);
                var first = Movies.SelectMany(m => m.Showtimes).FirstOrDefault(s => s.CanSell);
                if (first != null) SelectShowtime(first);
                else if (IsShiftClosed) ShowMessage(ShiftClosedNotice, true);
                else ShowMessage("Không có suất còn mở bán hôm nay. Kiểm tra lịch chiếu hoặc bấm Tải lại.", false);
            }
            catch (Exception ex)
            {
                ShowMessage("Không tải được suất chiếu từ SQL Server: " + ex.Message, true);
            }
            OnPropertyChanged(nameof(ShowtimeCount));
            OnPropertyChanged(nameof(TotalSeats));
        }

        private void LoadSeatMap()
        {
            Rows.Clear();
            var seats = bookingService.GetSeats(CurrentShowtime.RoomID);
            var sold = bookingService.GetSoldSeatIds(CurrentShowtime.ShowtimeID);
            var rows = SeatMapBuilder.BuildSeatRows(seats, CurrentShowtime.BasePrice, sold);
            foreach (var row in rows) Rows.Add(row);
            TotalSeats = seats.Count;
            CurrentShowtime.FreeSeats = rows.SelectMany(r => r.Seats).Where(s => !s.IsAisle && !s.IsSold).Sum(s => s.SeatIDs.Count);
            OnPropertyChanged(nameof(TotalSeats));
        }

        // Đổi suất: bỏ đơn đang làm dở và tô lại ghế đã bán của suất mới.
        private void SelectShowtime(ShowtimeOption option)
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
            ResetOrder();
            OnPropertyChanged(nameof(StandardPrice));
            OnPropertyChanged(nameof(VipPrice));
            OnPropertyChanged(nameof(CouplePrice));
            try
            {
                LoadSeatMap();
                if (IsShiftClosed) ShowMessage(ShiftClosedNotice, true);
            }
            catch (Exception ex) { ShowMessage("Không tải được sơ đồ ghế: " + ex.Message, true); }
        }

        private void FindMember()
        {
            IsMemberFound = false;
            currentMember = null;
            string phone = MemberPhone.Trim();
            if (phone.Length is < 9 or > 15 || !phone.All(char.IsDigit))
            {
                MemberText = "Nhập số điện thoại hợp lệ (9–15 chữ số).";
                return;
            }
            try
            {
                currentMember = customerService.FindByPhone(phone);
                IsMemberFound = currentMember != null;
                MemberText = currentMember == null ? "Không tìm thấy thành viên, có thể bán như khách vãng lai."
                    : $"{currentMember.FullName} · {currentMember.Points} điểm";
            }
            catch (Exception ex) { MemberText = "Không tìm được khách từ SQL Server: " + ex.Message; }
        }

        // Thay cho Checkout_Click ở code-behind
        private void Checkout()
        {
            if (CanPrint) RequestPrint(PreviewTicket!);
            else if (CanPay) Pay();
        }

        private void RequestPrint(PrintableTicket ticket)
        {
            if (IsStillPaid(ticket))
                PrintRequested?.Invoke(this, ticket);
        }

        // Kiểm tra trên CSDL đơn còn ở trạng thái Paid không.
        // View gọi lại hàm này một lần nữa sau khi người dùng chọn xong máy in.
        public bool IsStillPaid(PrintableTicket ticket)
        {
            try
            {
                if (bookingService.IsBookingPaid(ticket.Sale!.BookingID)) return true;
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

        private void Pay()
        {
            UpdateSummary();
            if (IsShiftClosed) { ShowMessage(ShiftClosedNotice, true); return; }
            if (!CanPay) { ShowMessage("Kiểm tra suất chiếu, tiền thanh toán và số điểm sử dụng.", true); return; }
            if (AppSession.CurrentUser is not { IsAdmin: false } user)
            {
                ShowMessage("Cần đăng nhập tài khoản nhân viên để thanh toán.", true);
                return;
            }
            Booking sale;
            try
            {
                var quotes = SelectedSeats.SelectMany(s => s.SeatIDs
                    .Select(id => new SeatQuote(id, s.Price / s.SeatIDs.Count))).ToArray();
                sale = bookingService.CreateBooking(user.AccountID, CurrentShowtime.ShowtimeID,
                    IsMemberFound ? currentMember?.CustomerID : null, Method, Cash, PointsUsed, quotes);
            }
            catch (Exception ex)
            {
                foreach (var seat in SelectedSeats) seat.IsSelected = false;
                SelectedSeats.Clear();
                UpdateSummary();
                try { IsShiftClosed = QueryIsShiftClosed(); } catch { }
                try { LoadSeatMap(); } catch { /* Giữ lỗi lưu đơn làm thông báo chính. */ }
                string status = ex is SqlException
                    ? "Chưa xác nhận được thanh toán. Hãy kiểm tra lịch sử giao dịch trước khi thử lại: "
                    : "Chưa thanh toán: ";
                ShowMessage(status + ex.Message, true);
                return;
            }

            var paidTicket = CreateTicket(sale);
            ResetOrder();
            PreviewTicket = paidTicket;
            string message = $"Đã lưu đơn {sale.BookingID} vào SQL Server: {Format.Money(sale.TotalAmount)}.";
            try { LoadSeatMap(); }
            catch { message += " Chưa tải lại được ghế; bấm Tải lại khi kết nối ổn định."; }
            ShowMessage(message, false);
        }

        // Xóa đơn đang làm: bỏ chọn ghế, tiền khách đưa, khách thành viên, về lại tiền mặt.
        private void ResetOrder()
        {
            foreach (SeatItem s in SelectedSeats) s.IsSelected = false;
            SelectedSeats.Clear();
            RedeemPointsText = "0";
            CashText = "";
            MemberPhone = "";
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
            string staffName = AppSession.CurrentUser?.FullName ?? "Quản trị viên";
            return new PrintableTicket(CurrentShowtime, ageRating, staffName, Method, IsMemberFound, PointsUsed,
                SelectedSeats.Select(s => new TicketSeat(s.Label, s.Type, s.Price)).ToArray(), null);
        }

        private void UpdatePoints()
        {
            PointsText = IsMemberFound
                ? $"+{TicketRewards.Calculate(SelectedSeats.Select(s => (s.Type, s.Price)), DiscountAmount)} điểm" : "—";
        }

        // Tiền khách đưa chỉ lấy các chữ số (gõ "200.000" hay "200000" đều được).
        private void UpdateChange()
        {
            Cash = Format.TryParseMoney(CashText) ?? 0;
            IsCashShort = Cash > 0 && Cash < Total;
            ChangeText = IsCashShort ? "Còn thiếu " + Format.Money(Total - Cash) : Format.Money(Math.Max(0, Cash - Total));
        }

        private void ShowMessage(string text, bool isError)
        {
            IsMessageError = isError;
            Message = text;
        }
    }
}
