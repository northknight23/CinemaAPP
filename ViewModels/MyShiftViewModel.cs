using System.Collections.ObjectModel;
using System.Windows.Input;
using CinemaAPP.Helpers;
using CinemaAPP.Models;
using CinemaAPP.Services;

namespace CinemaAPP.ViewModels
{
    // Một dòng "Vé theo suất chiếu" ở tab Chốt ca
    public record ShowSummary(string MovieTitle, string ShowText, int Tickets, decimal Revenue)
    {
        public string RevenueText => Revenue.ToString("N0", Format.Vi);
    }

    // Một dòng "Theo phương thức thanh toán" (có Method + MethodText nên dùng lại chip MethodChip)
    public record MethodSummary(PaymentMethod? Method, int Orders, decimal Amount)
    {
        public string MethodText => SaleRecord.MethodName(Method);
        public string OrdersText => $"{Orders} đơn";
        public string AmountText => Format.Money(Amount);
    }

    // Màn HÓA ĐƠN CA (chỉ Nhân viên): hóa đơn của chính mình trong ca hôm nay, hỗ trợ khách hủy vé, nộp chốt ca.
    // Quản trị viên xem và xác nhận bàn giao ở màn Giao dịch & Đối soát.
    // Hóa đơn và báo cáo chốt ca đều đọc / ghi trực tiếp trên SQL Server.
    public class MyShiftViewModel : ObservableObject
    {
        private enum ShiftLoadState { Loading, Loaded, Failed }

        private readonly IBookingService bookingService;
        private readonly IShiftService shiftService;
        private readonly ISessionService sessionService;
        private List<SaleRecord> cachedSales = new();
        private long loadVersion;
        private ShiftLoadState loadState = ShiftLoadState.Loading;
        private bool isShowingLoadError;

        private bool isBusy;
        public bool IsBusy
        {
            get => isBusy;
            private set
            {
                if (SetProperty(ref isBusy, value))
                    CommandManager.InvalidateRequerySuggested();
            }
        }

        private ShiftHandover? currentShift; //null = ca dang mo
        public const string AllMethods = "Tất cả thanh toán";

        // Người đang đăng nhập (cùng cách lấy với màn Bán vé để thấy đúng đơn mình vừa bán)
        public string StaffName { get; }
        public string StaffUsername { get; }
        public DateTime ShiftDay { get; } = DateTime.Today;

        public string ShiftTitle => $"Ca hôm nay · {ShiftDay:dd/MM/yyyy}";
        public string ShiftSubText => $"{StaffName} · {StaffUsername}";

        // Trạng thái ca: Loading = đang tải; Error = tải lỗi; Open = đang bán; Pending = đã nộp chốt ca; Done = đã bàn giao
        public string ShiftStatusKind => loadState switch
        {
            ShiftLoadState.Loading => "Loading",
            ShiftLoadState.Failed => "Error",
            _ => currentShift?.IsConfirmed == true ? "Done"
                : currentShift?.IsReported == true ? "Pending" : "Open",
        };
        public string ShiftStatusText => ShiftStatusKind switch
        {
            "Loading" => "Đang tải…",
            "Error" => "Chưa tải được",
            "Done" => "Đã bàn giao",
            "Pending" => "Đã chốt · chờ xác nhận",
            _ => "Đang mở",
        };
        public bool IsShiftOpen => loadState == ShiftLoadState.Loaded && ShiftStatusKind == "Open";
        public bool IsLoadFailed => loadState == ShiftLoadState.Failed;

        // ================= Tab =================
        private bool isListTab = true;
        public bool IsListTab
        {
            get => isListTab;
            set
            {
                if (SetProperty(ref isListTab, value))
                {
                    OnPropertyChanged(nameof(IsCloseTab));
                    if (!isShowingLoadError) Message = "";
                }
            }
        }
        public bool IsCloseTab { get => !IsListTab; set { if (value) IsListTab = false; } }

        // ================= Bộ lọc =================
        public List<string> MethodOptions { get; } = new() { AllMethods, "Tiền mặt", "Chuyển khoản", "Thẻ" };

        private string selectedMethod = AllMethods;
        public string SelectedMethod { get => selectedMethod; set { if (SetProperty(ref selectedMethod, value)) ApplyFilters(); } }

        private string searchText = "";
        public string SearchText { get => searchText; set { if (SetProperty(ref searchText, value)) ApplyFilters(); } }

        // ================= 4 ô số (cả ca, không theo bộ lọc) =================
        private string ordersText = "0", ticketsText = "0", revenueText = "0 đ", cancelledText = "0", refundText = "";
        public string OrdersText { get => ordersText; private set => SetProperty(ref ordersText, value); }
        public string TicketsText { get => ticketsText; private set => SetProperty(ref ticketsText, value); }
        public string RevenueText { get => revenueText; private set => SetProperty(ref revenueText, value); }
        public string CancelledText { get => cancelledText; private set => SetProperty(ref cancelledText, value); }
        public string RefundText { get => refundText; private set => SetProperty(ref refundText, value); }

        // ================= Tab 1: Hóa đơn trong ca =================
        public ObservableCollection<SaleRecord> Invoices { get; } = new ObservableCollection<SaleRecord>();

        private bool isEmpty;
        public bool IsEmpty { get => isEmpty; private set => SetProperty(ref isEmpty, value); }

        private SaleRecord? selectedSale;
        public SaleRecord? SelectedSale
        {
            get => selectedSale;
            set
            {
                if (SetProperty(ref selectedSale, value))
                {
                    SelectedReason = null;
                    CancelNote = "";
                    IsConfirmingCancel = false;
                    RaiseCancelState();
                }
            }
        }
        public bool HasSelection => SelectedSale != null;

        // Hủy vé hỗ trợ khách: chọn lý do (+ ghi chú) → bấm Hủy → xác nhận lần nữa
        public IReadOnlyList<string> CancelReasons => Booking.CancelReasons;

        private string? selectedReason;
        public string? SelectedReason
        {
            get => selectedReason;
            set
            {
                if (SetProperty(ref selectedReason, value))
                    CommandManager.InvalidateRequerySuggested();   // bật nút Hủy ngay khi chọn lý do
            }
        }

        private string cancelNote = "";
        public string CancelNote { get => cancelNote; set => SetProperty(ref cancelNote, value); }

        private bool isConfirmingCancel;
        public bool IsConfirmingCancel
        {
            get => isConfirmingCancel;
            set
            {
                if (SetProperty(ref isConfirmingCancel, value))
                    CommandManager.InvalidateRequerySuggested();
            }
        }

        // Nhân viên chỉ hủy được đơn của mình, khi suất chưa chiếu và ca chưa chốt. Ngoài ra phải nhờ Quản trị viên.
        public bool CanCancel => CancelBlockedText == "" && SelectedSale is { IsCancelled: false };
        public string CancelBlockedText
        {
            get
            {
                if (SelectedSale == null || SelectedSale.IsCancelled) return "";
                if (loadState != ShiftLoadState.Loaded) return "Chưa tải được trạng thái ca nên tạm khóa hủy vé. Hãy bấm Tải lại.";
                if (!IsShiftOpen) return "Ca đã chốt nên không hủy được nữa. Cần hủy thì báo Quản trị viên.";
                if (SelectedSale.ShowStart <= DateTime.Now) return "Suất chiếu đã bắt đầu nên không hủy được. Cần hủy thì báo Quản trị viên.";
                return "";
            }
        }

        public string CancelSeatsText => SelectedSale?.CancelSeatsText ?? "";
        public string CancelRefundAmountText => SelectedSale?.AmountText ?? "";
        public string CancelRefundMethodText => SelectedSale?.GetCancelMethodLabel(includeCashDrawer: true) ?? "";
        public PaymentMethod SelectedCancelMethod => SelectedSale?.Method ?? PaymentMethod.Cash;
        public string CancelPointsImpactText => SelectedSale?.CancelPointsImpactText ?? "";
        public bool HasCancelPointsImpact => SelectedSale?.HasCancelPointsImpact ?? false;

        // ================= Tab 2: Chốt ca =================
        public ObservableCollection<ShowSummary> ShowRows { get; } = new ObservableCollection<ShowSummary>();
        public ObservableCollection<MethodSummary> MethodRows { get; } = new ObservableCollection<MethodSummary>();
        public ObservableCollection<SaleRecord> CancelledSales { get; } = new ObservableCollection<SaleRecord>();

        private decimal systemCash;
        private string systemCashText = "0 đ", totalTicketsText = "0", totalRevenueText = "0";
        public string SystemCashText { get => systemCashText; private set => SetProperty(ref systemCashText, value); }
        public string TotalTicketsText { get => totalTicketsText; private set => SetProperty(ref totalTicketsText, value); }
        public string TotalRevenueText { get => totalRevenueText; private set => SetProperty(ref totalRevenueText, value); }

        private string countedCashText = "";
        public string CountedCashText
        {
            get => countedCashText;
            set
            {
                if (SetProperty(ref countedCashText, value))
                    UpdateDiff();
            }
        }

        private string shiftNote = "";
        public string ShiftNote { get => shiftNote; set => SetProperty(ref shiftNote, value); }

        private string diffText = "—", diffLabel = "Chênh lệch", diffKind = "";
        public string DiffText { get => diffText; private set => SetProperty(ref diffText, value); }
        public string DiffLabel { get => diffLabel; private set => SetProperty(ref diffLabel, value); }
        public string DiffKind { get => diffKind; private set => SetProperty(ref diffKind, value); }   // "", Even, Short, Over

        public string CloseStatusText => loadState == ShiftLoadState.Loading
            ? "Đang tải dữ liệu ca hôm nay từ SQL Server…"
            : loadState == ShiftLoadState.Failed
            ? "Không tải được trạng thái ca từ SQL Server. Hãy bấm Tải lại trước khi nộp chốt ca."
            : currentShift is { IsConfirmed: true } s
            ? $"Đã bàn giao lúc {s.ConfirmedAt:HH:mm} · xác nhận bởi {s.ConfirmedByName}"
            : currentShift is { IsReported: true } r
            ? $"Đã nộp chốt ca lúc {r.ReportedAt:HH:mm}. Chờ Quản trị viên đếm két và xác nhận." : "";

        // ================= Thông báo =================
        private string message = "";
        public string Message { get => message; set => SetProperty(ref message, value); }

        private bool isMessageError;
        public bool IsMessageError { get => isMessageError; set => SetProperty(ref isMessageError, value); }

        public ICommand AskCancelCommand { get; }
        public ICommand ConfirmCancelCommand { get; }
        public ICommand BackCommand { get; }
        public ICommand SubmitShiftCommand { get; }
        public ICommand ReloadCommand { get; }

        public MyShiftViewModel(
            IBookingService bookingService,
            IShiftService shiftService,
            ISessionService sessionService)
        {
            this.bookingService = bookingService ?? throw new ArgumentNullException(nameof(bookingService));
            this.shiftService = shiftService ?? throw new ArgumentNullException(nameof(shiftService));
            this.sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
            StaffName = this.sessionService.CurrentUser?.FullName ?? "Quản trị viên";
            StaffUsername = this.sessionService.CurrentUser?.Username ?? "admin";

            AskCancelCommand = new RelayCommand(_ => IsConfirmingCancel = true, _ => !IsBusy && CanCancel && SelectedReason != null);
            ConfirmCancelCommand = new AsyncRelayCommand(_ => CancelSelectedAsync(), _ => !IsBusy && CanCancel && SelectedReason != null);
            BackCommand = new RelayCommand(_ => IsConfirmingCancel = false);
            SubmitShiftCommand = new AsyncRelayCommand(_ => SubmitShiftAsync(), _ => !IsBusy && IsShiftOpen && Format.TryParseMoney(CountedCashText) != null);
            ReloadCommand = new AsyncRelayCommand(_ => RefreshAsync(), _ => !IsBusy);

            _ = RefreshAsync();
        }

        internal async Task<(bool Ok, string? Error)> RefreshAsync()
        {
            long version = ++loadVersion;
            DateTime day = ShiftDay;
            string username = StaffUsername;
            loadState = ShiftLoadState.Loading;
            NotifyShiftState();
            UpdateDiff();

            List<SaleRecord> stored;
            ShiftHandover? shift;
            try
            {
                // Chạy song song 2 truy vấn độc lập: hóa đơn hôm nay & trạng thái chốt ca của nhân viên
                var salesTask = Task.Run(() => bookingService.GetSales(day, day.AddDays(1))
                    .Select(b => new SaleRecord(b)).ToList());
                var shiftTask = Task.Run(() => shiftService.GetForStaff(day, username));

                await Task.WhenAll(salesTask, shiftTask);
                if (version != loadVersion) return (false, null);

                stored = salesTask.Result;
                shift = shiftTask.Result;
            }
            catch (Exception ex)
            {
                if (version != loadVersion) return (false, null);
                loadState = ShiftLoadState.Failed;
                cachedSales = new List<SaleRecord>();
                currentShift = null;
                ClearSummary();
                isShowingLoadError = true;
                IsMessageError = true; Message = "Không tải được dữ liệu ca từ SQL Server: " + ex.Message;
                return (false, ex.Message);
            }

            bool justConfirmed = shift?.IsConfirmed == true && currentShift?.IsConfirmed != true;
            loadState = ShiftLoadState.Loaded;
            cachedSales = stored;
            currentShift = shift;
            if (currentShift != null)
            {
                // Đã bàn giao thì lấy số Quản trị viên xác nhận, chưa thì lấy số nhân viên báo
                decimal savedCash = currentShift.ConfirmedCash ?? currentShift.ReportedCash ?? 0;
                string savedNote = currentShift.ConfirmNote ?? currentShift.ReportNote ?? "";
                countedCashText = savedCash.ToString("N0", Format.Vi);
                shiftNote = savedNote;
                OnPropertyChanged(nameof(CountedCashText));
                OnPropertyChanged(nameof(ShiftNote));
            }
            if (isShowingLoadError || justConfirmed)
            {
                isShowingLoadError = false;
                IsMessageError = false;
                Message = "";
            }
            ApplyFilters();
            return (true, null);
        }

        private void NotifyShiftState()
        {
            OnPropertyChanged(nameof(ShiftStatusKind));
            OnPropertyChanged(nameof(ShiftStatusText));
            OnPropertyChanged(nameof(IsShiftOpen));
            OnPropertyChanged(nameof(IsLoadFailed));
            OnPropertyChanged(nameof(CloseStatusText));
            CommandManager.InvalidateRequerySuggested();
        }

        private void ClearSummary()
        {
            Invoices.Clear();
            ShowRows.Clear();
            MethodRows.Clear();
            CancelledSales.Clear();
            SelectedSale = null;
            IsEmpty = true;
            OrdersText = "—";
            TicketsText = "—";
            RevenueText = "—";
            CancelledText = "—";
            RefundText = "";
            systemCash = 0;
            SystemCashText = "—";
            TotalTicketsText = "—";
            TotalRevenueText = "—";
            NotifyShiftState();
            RaiseCancelState();
            UpdateDiff();
        }

        private void ApplyFilters()
        {
            int? keepSale = SelectedSale?.BookingID;
            var mine = cachedSales
                .Where(s => s.StaffUsername == StaffUsername && s.CreatedAt.Date == ShiftDay)
                .ToList();
            var paid = mine.Where(s => !s.IsCancelled).ToList();
            var cancelled = mine.Where(s => s.IsCancelled).ToList();

            OrdersText = Format.Number(paid.Count);
            TicketsText = Format.Number(paid.Sum(s => s.TicketCount));
            RevenueText = Format.Money(paid.Sum(s => s.Total));
            CancelledText = Format.Number(cancelled.Count);
            RefundText = cancelled.Count == 0 ? "" : "· hoàn " + Format.Money(cancelled.Sum(s => s.Total));

            // ---- Tab 1 ----
            string q = SearchText.Trim().TrimStart('#');
            Invoices.Clear();
            foreach (SaleRecord s in mine.OrderByDescending(s => s.CreatedAt))
                if ((SelectedMethod == AllMethods || s.MethodText == SelectedMethod)
                    && (q == "" || s.BookingID.ToString().Contains(q)
                        || (s.CustomerPhone?.Contains(q) ?? false)
                        || (s.CustomerName?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false)))
                    Invoices.Add(s);
            IsEmpty = Invoices.Count == 0;
            SelectedSale = Invoices.FirstOrDefault(s => s.BookingID == keepSale) ?? Invoices.FirstOrDefault();

            // ---- Tab 2 ----
            ShowRows.Clear();
            foreach (var g in paid.GroupBy(s => (s.MovieTitle, s.ShowStart, s.RoomName)).OrderBy(g => g.Key.ShowStart))
                ShowRows.Add(new ShowSummary(g.Key.MovieTitle, g.First().ShowLong, g.Sum(s => s.TicketCount), g.Sum(s => s.Total)));

            MethodRows.Clear();
            foreach (PaymentMethod? m in new PaymentMethod?[] { PaymentMethod.Cash, PaymentMethod.Transfer, PaymentMethod.Card, null })
            {
                var byMethod = paid.Where(s => s.Method == m).ToList();
                MethodRows.Add(new MethodSummary(m, byMethod.Count, byMethod.Sum(s => s.Total)));
            }

            CancelledSales.Clear();
            foreach (SaleRecord s in cancelled.OrderByDescending(s => s.CancelledAt))
                CancelledSales.Add(s);

            systemCash = currentShift?.SystemCash ?? paid.Where(s => s.Method == PaymentMethod.Cash).Sum(s => s.Total);
            SystemCashText = Format.Money(systemCash);
            TotalTicketsText = Format.Number(paid.Sum(s => s.TicketCount));
            TotalRevenueText = paid.Sum(s => s.Total).ToString("N0", Format.Vi);

            NotifyShiftState();
            RaiseCancelState();
            UpdateDiff();
        }

        private void RaiseCancelState()
        {
            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(CanCancel));
            OnPropertyChanged(nameof(CancelBlockedText));
            OnPropertyChanged(nameof(CancelSeatsText));
            OnPropertyChanged(nameof(CancelRefundAmountText));
            OnPropertyChanged(nameof(CancelRefundMethodText));
            OnPropertyChanged(nameof(SelectedCancelMethod));
            OnPropertyChanged(nameof(CancelPointsImpactText));
            OnPropertyChanged(nameof(HasCancelPointsImpact));
            CommandManager.InvalidateRequerySuggested();
        }

        private async Task CancelSelectedAsync()
        {
            if (IsBusy || !CanCancel || SelectedSale == null || SelectedReason == null) return;
            SaleRecord sale = SelectedSale;
            string note = CancelNote.Trim();
            string reason = note == "" ? SelectedReason : $"{SelectedReason} ({note})";
            int actorId = sessionService.CurrentUser?.AccountID ?? 0;

            IsBusy = true;
            try
            {
                await Task.Run(() => bookingService.CancelBooking(sale.BookingID, actorId, reason));
                IsConfirmingCancel = false;
                string pointsRefund = sale.PointsUsed > 0 ? $", hoàn lại {Format.Number(sale.PointsUsed)} điểm đã dùng" : "";
                string successMsg = $"Đã hủy đơn {sale.Code} cho khách: {sale.TicketCount} ghế được mở bán lại, hoàn {sale.AmountText}{pointsRefund}.";
                var (refreshed, refreshError) = await RefreshAsync();
                if (refreshed)
                {
                    isShowingLoadError = false;
                    IsMessageError = false;
                    Message = successMsg;
                }
                else if (refreshError != null)
                {
                    isShowingLoadError = true;
                    IsMessageError = true;
                    Message = $"{successMsg} Tuy nhiên chưa tải lại được dữ liệu ca mới từ SQL Server ({refreshError}). Hãy bấm Tải lại.";
                }
            }
            catch (Exception ex)
            {
                isShowingLoadError = false;
                IsMessageError = true; Message = "Chưa hủy đơn: " + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task SubmitShiftAsync()
        {
            if (IsBusy) return;
            if (!IsShiftOpen)
            {
                IsMessageError = true;
                Message = loadState == ShiftLoadState.Failed
                    ? "Chưa tải được trạng thái ca từ SQL Server. Hãy bấm Tải lại trước khi nộp chốt ca."
                    : "Ca hiện không ở trạng thái mở nên không thể nộp báo cáo chốt ca.";
                return;
            }
            if (sessionService.CurrentUser is not { IsAdmin: false } user)
            {
                isShowingLoadError = false;
                IsMessageError = true;
                Message = "Cần đăng nhập tài khoản nhân viên để nộp báo cáo chốt ca.";
                return;
            }
            if (Format.TryParseMoney(CountedCashText) is not decimal counted)
            {
                isShowingLoadError = false;
                IsMessageError = true;
                Message = "Số tiền mặt đếm thực tế không hợp lệ (chỉ nhập số nguyên không âm).";
                return;
            }
            DateTime day = ShiftDay;
            string note = ShiftNote.Trim();

            IsBusy = true;
            try
            {
                decimal latestSystemCash = await Task.Run(() => shiftService.SubmitShiftReport(day, user.AccountID, counted, note));
                decimal diff = counted - latestSystemCash;
                string successMsg = diff == 0
                    ? $"Đã nộp chốt ca: tiền mặt khớp {Format.Money(counted)}. Chờ Quản trị viên xác nhận."
                    : $"Đã nộp chốt ca, {(diff < 0 ? "thiếu" : "thừa")} {Format.Money(Math.Abs(diff))} so với hệ thống ({Format.Money(latestSystemCash)}). Chờ Quản trị viên xác nhận.";
                var (refreshed, refreshError) = await RefreshAsync();
                if (refreshed)
                {
                    isShowingLoadError = false;
                    IsMessageError = diff != 0;
                    Message = successMsg;
                }
                else if (refreshError != null)
                {
                    isShowingLoadError = true;
                    IsMessageError = true;
                    Message = $"{successMsg} Tuy nhiên chưa tải lại được dữ liệu ca mới từ SQL Server ({refreshError}). Hãy bấm Tải lại.";
                }
            }
            catch (Exception ex)
            {
                isShowingLoadError = false;
                IsMessageError = true;
                Message = "Chưa nộp chốt ca: " + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        // Chênh lệch = tiền đếm thực tế − tiền mặt theo hệ thống
        private void UpdateDiff()
        {
            if (loadState != ShiftLoadState.Loaded)
            {
                DiffKind = "";
                DiffLabel = loadState == ShiftLoadState.Failed ? "Chênh lệch (chưa xác định)" : "Đang tải số hệ thống…";
                DiffText = "—";
                return;
            }
            decimal? counted = Format.TryParseMoney(CountedCashText);
            if (counted == null)
            {
                bool invalid = !string.IsNullOrWhiteSpace(CountedCashText);
                DiffKind = invalid ? "Short" : "";
                DiffLabel = invalid ? "Số tiền không hợp lệ" : "Chênh lệch";
                DiffText = invalid ? "Nhập số ≥ 0" : "—";
                return;
            }
            decimal diff = counted.Value - systemCash;
            DiffKind = diff == 0 ? "Even" : diff < 0 ? "Short" : "Over";
            DiffLabel = diff == 0 ? "Khớp với hệ thống" : diff < 0 ? "Chênh lệch (thiếu)" : "Chênh lệch (thừa)";
            DiffText = diff == 0 ? "0 đ" : (diff < 0 ? "−" : "+") + Format.Money(Math.Abs(diff));
        }
    }
}
