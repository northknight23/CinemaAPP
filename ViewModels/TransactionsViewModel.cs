using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using CinemaAPP.Helpers;
using CinemaAPP.Models;
using CinemaAPP.Services;

namespace CinemaAPP.ViewModels
{
    // Khoảng ngày để lọc: [From, To)
    public record DateRange(string Text, DateTime From, DateTime To)
    {
        public bool IsSingleDay => To - From == TimeSpan.FromDays(1);
        public override string ToString() => Text;   // ô chọn ngày hiện Text
    }

    // Một mục chọn nhân viên: phân biệt bằng Username để không gộp nhầm hai nhân viên trùng họ tên.
    public record StaffFilterOption(string? Username, string Label)
    {
        public override string ToString() => Label;
    }

    // Màn GIAO DỊCH & ĐỐI SOÁT (chỉ Quản trị viên): tra cứu đơn đã bán, hủy đơn, đối soát tiền cuối ca.
    // Hóa đơn và bàn giao ca đều đọc / ghi trực tiếp trên SQL Server.
    public class TransactionsViewModel : ObservableObject
    {
        private readonly IBookingService bookingService;
        private readonly IShiftService shiftService;
        private readonly ISessionService sessionService;
        private List<SaleRecord> cachedSales = new();
        private Dictionary<string, ShiftHandover> cachedShiftMap = new(StringComparer.OrdinalIgnoreCase);
        private DateRange? loadedRange;
        private long loadVersion;
        private bool isShowingLoadError;
        private bool isUpdatingStaffOptions;

        private bool isLoading;
        public bool IsLoading
        {
            get => isLoading;
            private set
            {
                if (SetProperty(ref isLoading, value))
                {
                    OnPropertyChanged(nameof(CanEditHandover));
                    OnPropertyChanged(nameof(HandoverDoneText));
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
                    OnPropertyChanged(nameof(CanEditHandover));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public const string AllStaff = "Tất cả nhân viên";
        public const string AllMethods = "Tất cả thanh toán";
        private static readonly StaffFilterOption AllStaffOption = new(null, AllStaff);

        // ================= Tab =================
        private bool isListTab = true;
        public bool IsListTab
        {
            get => isListTab;
            set
            {
                if (SetProperty(ref isListTab, value))
                {
                    OnPropertyChanged(nameof(IsReconTab));
                    if (!isShowingLoadError) Message = "";
                }
            }
        }
        public bool IsReconTab { get => !IsListTab; set { if (value) IsListTab = false; } }

        // ================= Bộ lọc =================
        public List<DateRange> DateOptions { get; }
        public ObservableCollection<StaffFilterOption> StaffOptions { get; } = new() { AllStaffOption };
        public List<string> MethodOptions { get; } = new() { AllMethods, "Tiền mặt", "Chuyển khoản", "Thẻ" };

        private DateRange selectedDate;
        public DateRange SelectedDate
        {
            get => selectedDate;
            set
            {
                if (SetProperty(ref selectedDate, value))
                {
                    // Vô hiệu hóa ngay trạng thái hủy đơn & bàn giao của ngày cũ trong lúc đang tải ngày mới
                    IsConfirmingCancel = false;
                    loadedRange = null;
                    IsLoading = true;
                    _ = RefreshAsync();
                }
            }
        }

        private StaffFilterOption? selectedStaffFilter = AllStaffOption;
        public StaffFilterOption? SelectedStaffFilter
        {
            get => selectedStaffFilter;
            set
            {
                if (isUpdatingStaffOptions || value == null) return;
                if (SetProperty(ref selectedStaffFilter, value)) ApplyFilters();
            }
        }

        private string selectedMethod = AllMethods;
        public string SelectedMethod { get => selectedMethod; set { if (SetProperty(ref selectedMethod, value)) ApplyFilters(); } }

        private string searchText = "";
        public string SearchText { get => searchText; set { if (SetProperty(ref searchText, value)) ApplyFilters(); } }

        // ================= 4 ô số =================
        private string ordersText = "0", ticketsText = "0", revenueText = "0 đ", cancelledText = "0", refundText = "";
        public string OrdersText { get => ordersText; private set => SetProperty(ref ordersText, value); }
        public string TicketsText { get => ticketsText; private set => SetProperty(ref ticketsText, value); }
        public string RevenueText { get => revenueText; private set => SetProperty(ref revenueText, value); }
        public string CancelledText { get => cancelledText; private set => SetProperty(ref cancelledText, value); }
        public string RefundText { get => refundText; private set => SetProperty(ref refundText, value); }

        // ================= Tab 1: Lịch sử giao dịch =================
        public ObservableCollection<SaleRecord> Transactions { get; } = new ObservableCollection<SaleRecord>();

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
                    IsConfirmingCancel = false;
                    OnPropertyChanged(nameof(HasSelection));
                    OnPropertyChanged(nameof(CanShowCancelBox));
                    OnPropertyChanged(nameof(CancelSeatsText));
                    OnPropertyChanged(nameof(CancelRefundAmountText));
                    OnPropertyChanged(nameof(CancelRefundMethodText));
                    OnPropertyChanged(nameof(SelectedCancelMethod));
                    OnPropertyChanged(nameof(CancelPointsImpactText));
                    OnPropertyChanged(nameof(HasCancelPointsImpact));
                }
            }
        }
        public bool HasSelection => SelectedSale != null;

        // Hủy đơn: chọn lý do → bấm Hủy → xác nhận lần nữa (thao tác không hoàn tác được)
        public bool IsAdmin => sessionService.CurrentUser?.IsAdmin == true;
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

        private bool IsRangeSynced => !IsLoading && loadedRange != null && loadedRange == SelectedDate;

        public bool CanShowCancelBox => SelectedSale != null && !SelectedSale.IsCancelled && IsAdmin;

        private bool CanCancelSelected => !IsBusy && IsRangeSynced && CanShowCancelBox
            && SelectedReason != null && SelectedSale != null
            && SelectedSale.CreatedAt >= loadedRange!.From && SelectedSale.CreatedAt < loadedRange.To;

        public string CancelSeatsText => SelectedSale?.CancelSeatsText ?? "";
        public string CancelRefundAmountText => SelectedSale?.AmountText ?? "";
        public string CancelRefundMethodText => SelectedSale?.GetCancelMethodLabel(includeCashDrawer: false) ?? "";
        public PaymentMethod SelectedCancelMethod => SelectedSale?.Method ?? PaymentMethod.Cash;
        public string CancelPointsImpactText => SelectedSale?.CancelPointsImpactText ?? "";
        public bool HasCancelPointsImpact => SelectedSale?.HasCancelPointsImpact ?? false;

        // ================= Tab 2: Đối soát cuối ca =================
        public ObservableCollection<StaffSummary> StaffRows { get; } = new ObservableCollection<StaffSummary>();

        private StaffSummary? selectedStaffRow;
        public StaffSummary? SelectedStaffRow
        {
            get => selectedStaffRow;
            set
            {
                if (SetProperty(ref selectedStaffRow, value))
                {
                    // Chưa bàn giao mà nhân viên đã nộp chốt ca thì điền sẵn số tiền nhân viên báo
                    CountedCashText = (value?.Shift?.ConfirmedCash ?? value?.Shift?.ReportedCash)?.ToString("N0", Format.Vi) ?? "";
                    HandoverNote = value?.Shift?.ConfirmNote ?? value?.Shift?.ReportNote ?? "";
                    OnPropertyChanged(nameof(HasStaffSelection));
                    OnPropertyChanged(nameof(HandoverDoneText));
                    OnPropertyChanged(nameof(CanEditHandover));
                }
            }
        }
        public bool HasStaffSelection => SelectedStaffRow != null;

        // Dòng tổng + thanh cơ cấu thanh toán
        private string totalOrders = "0", totalTickets = "0", totalCash = "0", totalTransfer = "0", totalCard = "0", totalAll = "0";
        public string TotalOrders { get => totalOrders; private set => SetProperty(ref totalOrders, value); }
        public string TotalTickets { get => totalTickets; private set => SetProperty(ref totalTickets, value); }
        public string TotalCash { get => totalCash; private set => SetProperty(ref totalCash, value); }
        public string TotalTransfer { get => totalTransfer; private set => SetProperty(ref totalTransfer, value); }
        public string TotalCard { get => totalCard; private set => SetProperty(ref totalCard, value); }
        public string TotalAll { get => totalAll; private set => SetProperty(ref totalAll, value); }

        private GridLength cashWidth, transferWidth, cardWidth;
        public GridLength CashWidth { get => cashWidth; private set => SetProperty(ref cashWidth, value); }
        public GridLength TransferWidth { get => transferWidth; private set => SetProperty(ref transferWidth, value); }
        public GridLength CardWidth { get => cardWidth; private set => SetProperty(ref cardWidth, value); }

        private string cashPercent = "", transferPercent = "", cardPercent = "";
        public string CashPercent { get => cashPercent; private set => SetProperty(ref cashPercent, value); }
        public string TransferPercent { get => transferPercent; private set => SetProperty(ref transferPercent, value); }
        public string CardPercent { get => cardPercent; private set => SetProperty(ref cardPercent, value); }

        // Bàn giao tiền mặt của nhân viên đang chọn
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

        private string handoverNote = "";
        public string HandoverNote { get => handoverNote; set => SetProperty(ref handoverNote, value); }

        private string diffText = "", diffLabel = "", diffKind = "";
        public string DiffText { get => diffText; private set => SetProperty(ref diffText, value); }
        public string DiffLabel { get => diffLabel; private set => SetProperty(ref diffLabel, value); }
        public string DiffKind { get => diffKind; private set => SetProperty(ref diffKind, value); }   // "", Even, Short, Over

        public bool CanEditHandover => !IsBusy && IsRangeSynced && loadedRange!.IsSingleDay
            && SelectedStaffRow is { IsHandedOver: false, ShiftDate: DateTime rowDate }
            && rowDate == loadedRange.From.Date;
        public string HandoverDoneText => IsLoading
            ? "Đang tải dữ liệu đối soát của ngày đã chọn…"
            : SelectedStaffRow?.Shift is { IsConfirmed: true } s
            ? $"Đã bàn giao lúc {s.ConfirmedAt:HH:mm} · xác nhận bởi {s.ConfirmedByName}"
            : SelectedStaffRow?.Shift is { IsReported: true } r
            ? $"Nhân viên đã nộp chốt ca lúc {r.ReportedAt:HH:mm}. Đếm lại két rồi bấm xác nhận."
            : SelectedDate.IsSingleDay ? "" : "Chọn một ngày cụ thể để bàn giao ca.";

        // ================= Thông báo =================
        private string message = "";
        public string Message { get => message; set => SetProperty(ref message, value); }

        private bool isMessageError;
        public bool IsMessageError { get => isMessageError; set => SetProperty(ref isMessageError, value); }

        public ICommand AskCancelCommand { get; }
        public ICommand ConfirmCancelCommand { get; }
        public ICommand BackCommand { get; }
        public ICommand ConfirmHandoverCommand { get; }
        public ICommand ReloadCommand { get; }

        public TransactionsViewModel(
            IBookingService bookingService,
            IShiftService shiftService,
            ISessionService sessionService)
        {
            this.bookingService = bookingService ?? throw new ArgumentNullException(nameof(bookingService));
            this.shiftService = shiftService ?? throw new ArgumentNullException(nameof(shiftService));
            this.sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
            ReloadCommand = new AsyncRelayCommand(_ => RefreshAsync());
            DateTime today = DateTime.Today;
            DateOptions = new List<DateRange>
            {
                new($"Hôm nay · {today:dd/MM/yyyy}", today, today.AddDays(1)),
                new($"Hôm qua · {today.AddDays(-1):dd/MM/yyyy}", today.AddDays(-1), today),
                new("7 ngày qua", today.AddDays(-6), today.AddDays(1)),
            };
            selectedDate = DateOptions[0];

            AskCancelCommand = new RelayCommand(_ => IsConfirmingCancel = true,
                _ => CanCancelSelected);
            ConfirmCancelCommand = new AsyncRelayCommand(_ => CancelSelectedAsync(),
                _ => CanCancelSelected);
            BackCommand = new RelayCommand(_ => IsConfirmingCancel = false);
            ConfirmHandoverCommand = new AsyncRelayCommand(_ => ConfirmHandoverAsync(),
                _ => !IsBusy && CanEditHandover && Format.TryParseMoney(CountedCashText) != null);

            _ = RefreshAsync(selectDefaultStaff: true);
        }

        internal async Task<(bool Ok, string? Error)> RefreshAsync(bool selectDefaultStaff = false)
        {
            long version = ++loadVersion;
            DateRange range = SelectedDate;
            loadedRange = null;
            IsLoading = true;

            List<SaleRecord> stored;
            Dictionary<string, ShiftHandover> shiftMap = new(StringComparer.OrdinalIgnoreCase);
            try
            {
                // Chạy song song 2 truy vấn độc lập: danh sách hóa đơn & trạng thái bàn giao ca
                var salesTask = Task.Run(() => bookingService.GetSales(range.From, range.To)
                    .Select(b => new SaleRecord(b)).ToList());
                Task<List<ShiftHandover>> shiftsTask = range.IsSingleDay
                    ? Task.Run(() => shiftService.GetByDate(range.From))
                    : Task.FromResult(new List<ShiftHandover>());

                await Task.WhenAll(salesTask, shiftsTask);
                if (version != loadVersion) return (false, null);

                stored = salesTask.Result;
                foreach (var shift in shiftsTask.Result)
                    shiftMap[shift.Username] = shift;
            }
            catch (Exception ex)
            {
                if (version != loadVersion) return (false, null);
                cachedSales = new List<SaleRecord>();
                cachedShiftMap = new Dictionary<string, ShiftHandover>(StringComparer.OrdinalIgnoreCase);
                loadedRange = null;
                ClearSummary();
                IsLoading = false;
                isShowingLoadError = true;
                IsMessageError = true; Message = "Không tải được giao dịch SQL Server: " + ex.Message;
                return (false, ex.Message);
            }

            cachedSales = stored;
            cachedShiftMap = shiftMap;
            loadedRange = range;
            if (isShowingLoadError)
            {
                isShowingLoadError = false;
                IsMessageError = false;
                Message = "";
            }
            IsLoading = false;
            ApplyFilters(selectDefaultStaff);
            return (true, null);
        }

        private void ClearSummary()
        {
            Transactions.Clear();
            StaffRows.Clear();
            SelectedSale = null;
            SelectedStaffRow = null;
            IsConfirmingCancel = false;
            IsEmpty = true;

            OrdersText = "—";
            TicketsText = "—";
            RevenueText = "—";
            CancelledText = "—";
            RefundText = "";

            TotalOrders = "—";
            TotalTickets = "—";
            TotalCash = "—";
            TotalTransfer = "—";
            TotalCard = "—";
            TotalAll = "—";
            CashWidth = new GridLength(0, GridUnitType.Star);
            TransferWidth = new GridLength(0, GridUnitType.Star);
            CardWidth = new GridLength(0, GridUnitType.Star);
            CashPercent = "0%";
            TransferPercent = "0%";
            CardPercent = "0%";

            OnPropertyChanged(nameof(CanEditHandover));
            OnPropertyChanged(nameof(HandoverDoneText));
            UpdateDiff();
        }

        private void ApplyFilters(bool selectDefaultStaff = false)
        {
            if (loadedRange == null || loadedRange != SelectedDate) return;
            DateRange activeRange = loadedRange;
            int? keepSale = SelectedSale?.BookingID;
            string? keepStaff = SelectedStaffRow?.Staff.Username;
            string? keepFilterUsername = SelectedStaffFilter?.Username;
            List<SaleRecord> stored = cachedSales;
            Dictionary<string, ShiftHandover> shiftMap = cachedShiftMap;

            // Gom nhân viên theo Username (không phân biệt hoa/thường); nếu trùng họ tên thì kèm (@username) để phân biệt
            var distinctStaff = stored.Select(s => (Username: s.StaffUsername, FullName: s.StaffName))
                .Concat(shiftMap.Values.Select(s => (Username: s.Username, FullName: s.FullName)))
                .Where(s => !string.IsNullOrWhiteSpace(s.Username))
                .GroupBy(s => s.Username, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(s => s.FullName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(s => s.Username, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var duplicateNames = distinctStaff
                .GroupBy(s => s.FullName, StringComparer.CurrentCultureIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToHashSet(StringComparer.CurrentCultureIgnoreCase);

            var newOptions = new List<StaffFilterOption> { AllStaffOption };
            foreach (var st in distinctStaff)
            {
                string label = duplicateNames.Contains(st.FullName)
                    ? $"{st.FullName} (@{st.Username})"
                    : st.FullName;
                newOptions.Add(new StaffFilterOption(st.Username, label));
            }

            bool staffListChanged = !StaffOptions.SequenceEqual(newOptions);
            var resolvedFilter = keepFilterUsername == null
                ? AllStaffOption
                : newOptions.FirstOrDefault(o => string.Equals(o.Username, keepFilterUsername, StringComparison.OrdinalIgnoreCase))
                  ?? AllStaffOption;

            if (staffListChanged)
            {
                isUpdatingStaffOptions = true;
                try
                {
                    // Tách chọn tạm về null trước khi Clear để WPF BindingExpression luôn nhận chuyển đổi null → resolvedFilter sau khi nạp lại
                    selectedStaffFilter = null;
                    OnPropertyChanged(nameof(SelectedStaffFilter));

                    StaffOptions.Clear();
                    foreach (var opt in newOptions) StaffOptions.Add(opt);

                    selectedStaffFilter = resolvedFilter;
                }
                finally
                {
                    isUpdatingStaffOptions = false;
                }
                OnPropertyChanged(nameof(SelectedStaffFilter));
            }
            else if (!Equals(selectedStaffFilter, resolvedFilter))
            {
                selectedStaffFilter = resolvedFilter;
                OnPropertyChanged(nameof(SelectedStaffFilter));
            }

            string? filterUser = (selectedStaffFilter ?? AllStaffOption).Username;
            var inRange = stored
                .Where(s => s.CreatedAt >= activeRange.From && s.CreatedAt < activeRange.To)
                .Where(s => filterUser == null || string.Equals(s.StaffUsername, filterUser, StringComparison.OrdinalIgnoreCase))
                .ToList();

            // ---- Tab 1 ----
            var byMethod = inRange.Where(s => SelectedMethod == AllMethods || s.MethodText == SelectedMethod).ToList();
            var paid = byMethod.Where(s => !s.IsCancelled).ToList();
            var cancelled = byMethod.Where(s => s.IsCancelled).ToList();
            OrdersText = Format.Number(paid.Count);
            TicketsText = Format.Number(paid.Sum(s => s.TicketCount));
            RevenueText = Format.Money(paid.Sum(s => s.Total));
            CancelledText = Format.Number(cancelled.Count);
            RefundText = cancelled.Count == 0 ? "" : "· hoàn " + Format.Money(cancelled.Sum(s => s.Total));

            string q = SearchText.Trim().TrimStart('#');
            Transactions.Clear();
            foreach (SaleRecord s in byMethod.OrderByDescending(s => s.CreatedAt))
                if (q == "" || s.BookingID.ToString().Contains(q)
                    || (s.CustomerPhone?.Contains(q) ?? false)
                    || (s.CustomerName?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false))
                    Transactions.Add(s);
            IsEmpty = Transactions.Count == 0;
            SelectedSale = Transactions.FirstOrDefault(s => s.BookingID == keepSale) ?? Transactions.FirstOrDefault();

            // ---- Tab 2 ----
            StaffRows.Clear();
            var sellers = inRange.Select(s => new StaffInfo(s.StaffName, s.StaffUsername, "Ca quầy"))
                .Concat(shiftMap.Values.Select(e => new StaffInfo(e.FullName, e.Username, "Ca quầy")))
                .GroupBy(s => s.Username, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                .Where(s => filterUser == null || string.Equals(s.Username, filterUser, StringComparison.OrdinalIgnoreCase));
            foreach (StaffInfo staff in sellers)
            {
                var mine = inRange.Where(s => string.Equals(s.StaffUsername, staff.Username, StringComparison.OrdinalIgnoreCase)).ToList();
                var ok = mine.Where(s => !s.IsCancelled).ToList();
                shiftMap.TryGetValue(staff.Username, out ShiftHandover? staffShift);
                StaffRows.Add(new StaffSummary
                {
                    Staff = staff,
                    Orders = ok.Count,
                    Tickets = ok.Sum(s => s.TicketCount),
                    Cash = ok.Where(s => s.Method == PaymentMethod.Cash).Sum(s => s.Total),
                    Transfer = ok.Where(s => s.Method == PaymentMethod.Transfer).Sum(s => s.Total),
                    Card = ok.Where(s => s.Method == PaymentMethod.Card).Sum(s => s.Total),
                    UnknownAmount = ok.Where(s => s.Method == null).Sum(s => s.Total),
                    CancelledCount = mine.Count(s => s.IsCancelled),
                    CancelledAmount = mine.Where(s => s.IsCancelled).Sum(s => s.Total),
                    Shift = loadedRange?.IsSingleDay == true ? staffShift : null,
                    ShiftDate = loadedRange?.IsSingleDay == true ? loadedRange.From.Date : null,
                });
            }

            decimal cash = StaffRows.Sum(r => r.Cash), transfer = StaffRows.Sum(r => r.Transfer), card = StaffRows.Sum(r => r.Card);
            decimal all = StaffRows.Sum(r => r.Total);
            TotalOrders = Format.Number(StaffRows.Sum(r => r.Orders));
            TotalTickets = Format.Number(StaffRows.Sum(r => r.Tickets));
            TotalCash = cash.ToString("N0", Format.Vi);
            TotalTransfer = transfer.ToString("N0", Format.Vi);
            TotalCard = card.ToString("N0", Format.Vi);
            TotalAll = all.ToString("N0", Format.Vi);
            // Cột thanh cơ cấu dùng độ rộng sao (*) theo số tiền; chưa có đơn thì cả 3 bằng 0, chỉ còn nền xám
            CashWidth = new GridLength((double)cash, GridUnitType.Star);
            TransferWidth = new GridLength((double)transfer, GridUnitType.Star);
            CardWidth = new GridLength((double)card, GridUnitType.Star);
            CashPercent = Percent(cash, all);
            TransferPercent = Percent(transfer, all);
            CardPercent = Percent(card, all);

            SelectedStaffRow = selectDefaultStaff
                ? StaffRows.FirstOrDefault(r => !r.IsHandedOver) ?? StaffRows.FirstOrDefault()
                : StaffRows.FirstOrDefault(r => r.Staff.Username == keepStaff) ?? StaffRows.FirstOrDefault();
            OnPropertyChanged(nameof(CanEditHandover));
            OnPropertyChanged(nameof(HandoverDoneText));
            UpdateDiff();
        }

        private async Task CancelSelectedAsync()
        {
            if (IsBusy) return;
            if (!CanCancelSelected || SelectedSale == null || SelectedReason == null)
            {
                if (!IsRangeSynced)
                {
                    IsConfirmingCancel = false;
                    IsMessageError = true;
                    Message = "Dữ liệu ngày giao dịch đang được tải lại. Hãy chọn lại đơn sau khi tải xong.";
                }
                return;
            }
            SaleRecord sale = SelectedSale;
            string reason = SelectedReason;
            int actorId = sessionService.CurrentUser?.AccountID ?? 0;

            IsBusy = true;
            try
            {
                await Task.Run(() => bookingService.CancelBooking(sale.BookingID, actorId, reason));
                IsConfirmingCancel = false;
                string pointsRefund = sale.PointsUsed > 0 ? $", hoàn lại {Format.Number(sale.PointsUsed)} điểm đã dùng" : "";
                string successMsg = $"Đã hủy đơn {sale.Code}: {sale.TicketCount} ghế được mở bán lại, hoàn {sale.AmountText}{pointsRefund}.";
                var (refreshed, refreshError) = await RefreshAsync();
                OnPropertyChanged(nameof(CanShowCancelBox));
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
                    Message = $"{successMsg} Tuy nhiên chưa tải lại được danh sách mới từ SQL Server ({refreshError}). Hãy bấm Tải lại.";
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

        private async Task ConfirmHandoverAsync()
        {
            if (IsBusy) return;
            if (sessionService.CurrentUser is not { IsAdmin: true } admin)
            {
                isShowingLoadError = false;
                IsMessageError = true;
                Message = "Chỉ Quản trị viên mới được xác nhận bàn giao ca.";
                return;
            }
            if (!CanEditHandover || loadedRange == null || SelectedStaffRow is not { ShiftDate: DateTime shiftDate } row
                || shiftDate != loadedRange.From.Date)
            {
                isShowingLoadError = false;
                IsMessageError = true;
                Message = "Dữ liệu ngày đối soát chưa đồng bộ hoặc không hợp lệ để bàn giao. Hãy chờ tải xong rồi thử lại.";
                return;
            }
            if (Format.TryParseMoney(CountedCashText) is not decimal counted)
            {
                isShowingLoadError = false;
                IsMessageError = true;
                Message = "Số tiền mặt đếm thực tế không hợp lệ (chỉ nhập số nguyên không âm).";
                return;
            }
            string note = HandoverNote.Trim();

            IsBusy = true;
            try
            {
                decimal latestSystemCash = await Task.Run(() => shiftService.ConfirmHandover(shiftDate, row.Staff.Username, admin.AccountID, counted, note));
                decimal diff = counted - latestSystemCash;
                string successMsg = diff == 0
                    ? $"Đã bàn giao ca của {row.Name} ({shiftDate:dd/MM/yyyy}): tiền mặt khớp {Format.Money(counted)}."
                    : $"Đã bàn giao ca của {row.Name} ({shiftDate:dd/MM/yyyy}), {(diff < 0 ? "thiếu" : "thừa")} {Format.Money(Math.Abs(diff))} so với hệ thống ({Format.Money(latestSystemCash)}).";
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
                    Message = $"{successMsg} Tuy nhiên chưa tải lại được dữ liệu đối soát mới từ SQL Server ({refreshError}). Hãy bấm Tải lại.";
                }
            }
            catch (Exception ex)
            {
                isShowingLoadError = false;
                IsMessageError = true;
                Message = "Chưa xác nhận bàn giao: " + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        // Chênh lệch = tiền đếm thực tế − tiền mặt theo hệ thống
        private void UpdateDiff()
        {
            decimal? counted = Format.TryParseMoney(CountedCashText);
            if (SelectedStaffRow == null)
            {
                DiffKind = "";
                DiffLabel = "Chênh lệch";
                DiffText = "—";
                return;
            }
            if (counted == null)
            {
                bool invalid = !string.IsNullOrWhiteSpace(CountedCashText);
                DiffKind = invalid ? "Short" : "";
                DiffLabel = invalid ? "Số tiền không hợp lệ" : "Chênh lệch";
                DiffText = invalid ? "Nhập số ≥ 0" : "—";
                return;
            }
            decimal diff = counted.Value - SelectedStaffRow.Cash;
            DiffKind = diff == 0 ? "Even" : diff < 0 ? "Short" : "Over";
            DiffLabel = diff == 0 ? "Khớp với hệ thống" : diff < 0 ? "Chênh lệch (thiếu)" : "Chênh lệch (thừa)";
            DiffText = diff == 0 ? "0 đ" : (diff < 0 ? "−" : "+") + Format.Money(Math.Abs(diff));
        }

        private static string Percent(decimal part, decimal all) =>
            all == 0 ? "0%" : Math.Round(part * 100 / all).ToString(CultureInfo.InvariantCulture) + "%";
    }
}
