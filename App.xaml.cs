using System;
using System.Windows;
using CinemaAPP.Helpers;
using CinemaAPP.Services;
using CinemaAPP.ViewModels;

namespace CinemaAPP
{
    public partial class App : Application
    {
        private static readonly IDataChangeNotifier dataNotifier = DataChangeNotifier.Default;
        private static readonly ITimerFactory timerFactory = DispatcherTimerFactory.Default;
        private static readonly IDialogService dialogService = new WpfDialogService();
        private static readonly IWindowService windowService = new WpfWindowService();
        private static readonly ISessionService sessionService = new AppSessionService();

        private static readonly IMovieService movieService = new MovieService();
        private static readonly IRoomService roomService = new RoomService(dataNotifier);
        private static readonly BookingService bookingService = new BookingService(dataNotifier);

        // Service của các màn A (Đăng nhập, Tổng quan, Khách hàng, Tài khoản, Doanh thu).
        // Không giữ trạng thái (mỗi lệnh tự mở kết nối) → dùng chung một bản cho cả app.
        private static readonly IAccountService accountService = new AccountService();
        private static readonly ICustomerService customerService = new CustomerService();
        private static readonly IRevenueService revenueService = new RevenueService();
        private static readonly ShowtimeService showtimeService = new ShowtimeService();
        private static readonly ShiftService shiftService = new ShiftService();

        public static LoginViewModel CreateLoginViewModel()
        {
            return new LoginViewModel(accountService, timerFactory, windowService, sessionService);
        }

        public static MainViewModel CreateMainViewModel()
        {
            return new MainViewModel(
                sessionService,
                windowService,
                timerFactory,
                CreatePageViewModel);
        }

        private static ObservableObject? CreatePageViewModel(string pageId, bool isAdmin) => pageId switch
        {
            "Overview" => isAdmin
                ? new DashboardViewModel(revenueService, showtimeService, bookingService, sessionService, timerFactory)
                : new StaffDashboardViewModel(showtimeService, bookingService, customerService, shiftService, sessionService, timerFactory),
            "Tickets" => new SeatMapDemoViewModel(bookingService, dataNotifier, timerFactory),
            "Transactions" => new TransactionsViewModel(),
            "MyShift" => new MyShiftViewModel(),
            "Customers" => new CustomerManagementViewModel(customerService, sessionService),
            "Movies" => new MovieManagementViewModel(movieService, dialogService),
            "Rooms" => new RoomManagementViewModel(roomService, dataNotifier, timerFactory),
            "Showtimes" => new ShowtimeManagementViewModel(),
            "Accounts" => new AccountManagementViewModel(accountService, sessionService),
            "Revenue" => new RevenueViewModel(revenueService),
            _ => null
        };
    }
}
