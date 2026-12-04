using System;
using System.Collections.Generic;
using System.Windows.Input;
using CinemaAPP.Helpers;
using CinemaAPP.Models;
using CinemaAPP.Services;

namespace CinemaAPP.ViewModels
{
    public class MainViewModel : ObservableObject
    {
        private readonly ISessionService sessionService;
        private readonly IWindowService windowService;
        private readonly IAppTimer clockTimer;
        private readonly Func<string, bool, ObservableObject?>? pageFactory;
        private readonly Dictionary<string, ObservableObject> cachedPages = new();

        private string currentPageId = "";
        private string currentTime = "";
        private string currentDate = "";
        private bool isAdmin;
        private ObservableObject? currentPage;
        private bool isLogoutConfirmOpen;

        public bool IsAdmin => isAdmin;

        public string UserFullName => sessionService.CurrentUser?.FullName ?? "";

        public string UserRoleSubtext => sessionService.CurrentUser != null
            ? $"{sessionService.CurrentUser.RoleText} · {sessionService.CurrentUser.Username}"
            : "";

        public string UserInitials => sessionService.CurrentUser?.Initials ?? "";

        public string CurrentTime
        {
            get => currentTime;
            private set => SetProperty(ref currentTime, value);
        }

        public string CurrentDate
        {
            get => currentDate;
            private set => SetProperty(ref currentDate, value);
        }

        public string CurrentPageId
        {
            get => currentPageId;
            set
            {
                if (SetProperty(ref currentPageId, value))
                {
                    OnPropertyChanged(nameof(IsOverviewSelected));
                    OnPropertyChanged(nameof(IsTicketsSelected));
                    OnPropertyChanged(nameof(IsTransactionsSelected));
                    OnPropertyChanged(nameof(IsMyShiftSelected));
                    OnPropertyChanged(nameof(IsCustomersSelected));
                    OnPropertyChanged(nameof(IsMoviesSelected));
                    OnPropertyChanged(nameof(IsRoomsSelected));
                    OnPropertyChanged(nameof(IsShowtimesSelected));
                    OnPropertyChanged(nameof(IsAccountsSelected));
                    OnPropertyChanged(nameof(IsRevenueSelected));
                    OnPropertyChanged(nameof(PageBreadcrumb));
                    OnPropertyChanged(nameof(PageHeaderTitle));
                }
            }
        }

        public bool IsOverviewSelected => CurrentPageId == "Overview";
        public bool IsTicketsSelected => CurrentPageId == "Tickets";
        public bool IsTransactionsSelected => CurrentPageId == "Transactions";
        public bool IsMyShiftSelected => CurrentPageId == "MyShift";
        public bool IsCustomersSelected => CurrentPageId == "Customers";
        public bool IsMoviesSelected => CurrentPageId == "Movies";
        public bool IsRoomsSelected => CurrentPageId == "Rooms";
        public bool IsShowtimesSelected => CurrentPageId == "Showtimes";
        public bool IsAccountsSelected => CurrentPageId == "Accounts";
        public bool IsRevenueSelected => CurrentPageId == "Revenue";

        public string PageBreadcrumb => CurrentPageId switch
        {
            "Overview" => "Tổng quan",
            "Tickets" => "Bán hàng",
            "Transactions" => "Bán hàng",
            "MyShift" => "Bán hàng",
            "Customers" => "Bán hàng",
            "Movies" => "Quản lý",
            "Rooms" => "Quản lý",
            "Showtimes" => "Quản lý",
            "Accounts" => "Quản lý",
            "Revenue" => "Báo cáo",
            _ => "UIT Cinema"
        };

        public string PageHeaderTitle => CurrentPageId switch
        {
            "Overview" => IsAdmin ? "Tổng quan hôm nay" : "Ca làm của tôi",
            "Tickets" => "Bán vé & Chọn ghế",
            "Transactions" => "Giao dịch & Đối soát",
            "MyShift" => "Hóa đơn & Chốt ca",
            "Customers" => "Quản lý khách hàng",
            "Movies" => "Quản lý danh sách phim",
            "Rooms" => "Quản lý phòng chiếu",
            "Showtimes" => "Quản lý lịch chiếu",
            "Accounts" => "Quản lý tài khoản hệ thống",
            "Revenue" => "Thống kê & Báo cáo doanh thu",
            _ => "UIT Cinema"
        };

        public ObservableObject? CurrentPage
        {
            get => currentPage;
            set => SetProperty(ref currentPage, value);
        }

        public bool IsLogoutConfirmOpen
        {
            get => isLogoutConfirmOpen;
            set => SetProperty(ref isLogoutConfirmOpen, value);
        }

        // ================= Lệnh =================
        public ICommand SelectPageCommand { get; }
        public ICommand LogoutCommand { get; }
        public ICommand ConfirmLogoutCommand { get; }
        public ICommand CancelLogoutCommand { get; }

        public MainViewModel(
            ISessionService sessionService,
            IWindowService windowService,
            ITimerFactory timerFactory,
            Func<string, bool, ObservableObject?>? pageViewModelFactory)
        {
            this.sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
            this.windowService = windowService ?? throw new ArgumentNullException(nameof(windowService));
            if (timerFactory == null) throw new ArgumentNullException(nameof(timerFactory));
            pageFactory = pageViewModelFactory;

            isAdmin = this.sessionService.CurrentUser != null && this.sessionService.IsAdmin;

            SelectPageCommand = new RelayCommand(p =>
            {
                if (p is string pageId)
                {
                    NavigateTo(pageId);
                }
            });

            LogoutCommand = new RelayCommand(_ =>
            {
                IsLogoutConfirmOpen = true;
            });

            CancelLogoutCommand = new RelayCommand(_ =>
            {
                IsLogoutConfirmOpen = false;
            });

            ConfirmLogoutCommand = new RelayCommand(_ =>
            {
                IsLogoutConfirmOpen = false;
                Shutdown();
                this.sessionService.Logout();
                this.windowService.LogoutToLogin();
            });

            // Đồng hồ thời gian thực
            UpdateClock();
            clockTimer = timerFactory.Create(TimeSpan.FromSeconds(1));
            clockTimer.Tick += (_, _) => UpdateClock();
            clockTimer.Start();

            // Mặc định ở màn Tổng quan khi đã có phiên đăng nhập hợp lệ
            NavigateTo("Overview");
        }

        public void StopTimer()
        {
            clockTimer.Stop();
        }

        public void Shutdown()
        {
            StopTimer();
            if (CurrentPage is IActivatable active)
                active.Deactivate();

            foreach (var page in cachedPages.Values)
            {
                if (!ReferenceEquals(page, CurrentPage) && page is IActivatable activatable)
                    activatable.Deactivate();
            }

            cachedPages.Clear();
        }

        private void NavigateTo(string pageId)
        {
            if (sessionService.CurrentUser == null)
            {
                CurrentPageId = "";
                CurrentPage = null;
                return;
            }

            // Kiểm tra phân quyền đầy đủ theo vai trò
            if (!IsAdmin && pageId is "Transactions" or "Movies" or "Rooms" or "Showtimes" or "Accounts" or "Revenue")
            {
                pageId = "Overview";
            }
            else if (IsAdmin && pageId is "Tickets" or "MyShift")
            {
                pageId = "Overview";
            }

            // Bấm lại đúng tab đang mở thì giữ nguyên màn hiện tại (tránh làm mới mất dữ liệu đang nhập)
            if (pageId == CurrentPageId && CurrentPage != null)
                return;

            if (CurrentPage is IActivatable previous)
                previous.Deactivate();

            CurrentPageId = pageId;

            // Giữ trạng thái màn Bán vé (Tickets) khi nhân viên chuyển tab sang xem ca/khách rồi quay lại
            if (pageId == "Tickets")
            {
                if (!cachedPages.TryGetValue(pageId, out var ticketsPage) && pageFactory != null)
                {
                    ticketsPage = pageFactory(pageId, IsAdmin);
                    if (ticketsPage != null) cachedPages[pageId] = ticketsPage;
                }
                CurrentPage = ticketsPage;
                return;
            }

            CurrentPage = pageFactory?.Invoke(pageId, IsAdmin);
        }

        private void UpdateClock()
        {
            var now = DateTime.Now;
            CurrentTime = now.ToString("HH:mm:ss");

            var dayOfWeek = Format.Vi.DateTimeFormat.GetDayName(now.DayOfWeek);
            dayOfWeek = char.ToUpper(dayOfWeek[0]) + dayOfWeek.Substring(1);
            CurrentDate = $"{dayOfWeek}, {now:dd/MM/yyyy}";
        }
    }
}
