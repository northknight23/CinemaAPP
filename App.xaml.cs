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


        public static LoginViewModel CreateLoginViewModel()
        {
            return new LoginViewModel(timerFactory, windowService, sessionService);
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
                ? new DashboardViewModel(timerFactory)
                : new StaffDashboardViewModel(timerFactory),
            "Tickets" => new SeatMapDemoViewModel(bookingService, dataNotifier, timerFactory),
            "Transactions" => new TransactionsViewModel(),
            "MyShift" => new MyShiftViewModel(),
            "Customers" => new CustomerManagementViewModel(),
            "Movies" => new MovieManagementViewModel(movieService, dialogService),
            "Rooms" => new RoomManagementViewModel(roomService, dataNotifier, timerFactory),
            "Showtimes" => new ShowtimeManagementViewModel(),
            "Accounts" => new AccountManagementViewModel(),
            "Revenue" => new RevenueViewModel(),
            _ => null
        };
    }
}
