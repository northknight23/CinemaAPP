
using System.Windows.Input;
using CinemaAPP.Helpers;
using CinemaAPP.Models;
using CinemaAPP.Services;

namespace CinemaAPP.ViewModels
{
    public class LoginViewModel : ObservableObject
    {
        private readonly IAccountService accountService;   // nhận từ App.xaml.cs, không tự new
        private readonly IWindowService windowService;     // mở màn chính / thoát app (thay vì View tự làm)
        private readonly ISessionService sessionService;   // ghi người đăng nhập (thay vì gán thẳng AppSession)
        private readonly IAppTimer clock;
        private DateTime now = DateTime.Now;

        // ---------- Dữ liệu hiển thị trên form ----------
        private string username = "";
        public string Username
        {
            get => username;
            set { if (SetProperty(ref username, value)) Message = ""; }   // gõ lại thì ẩn thông báo lỗi
        }

        private string password = "";
        public string Password            // View gán vào đây từ sự kiện PasswordChanged
        {
            get => password;
            set { if (SetProperty(ref password, value)) Message = ""; }
        }

        private bool rememberMe;
        public bool RememberMe { get => rememberMe; set => SetProperty(ref rememberMe, value); }

        private string message = "";
        public string Message
        {
            get => message;
            private set { if (SetProperty(ref message, value)) OnPropertyChanged(nameof(HasMessage)); }
        }
        public bool HasMessage => Message.Length > 0;
        public bool IsIdle => !IsBusy;
        public string LoginButtonText => IsBusy? "Đang đăng nhập…"
            : IsDbChecking? "Đang kiểm tra kết nối…"
            : "Đăng nhập";

        private bool isBusy;
        public bool IsBusy { get => isBusy;
            private set
            {
                if(!SetProperty(ref isBusy,value))return;
                OnPropertyChanged(nameof(IsIdle));
                OnPropertyChanged(nameof(LoginButtonText));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        // ---------- Đồng hồ ----------
        private static readonly string[] Days =
            { "Chủ Nhật", "Thứ Hai", "Thứ Ba", "Thứ Tư", "Thứ Năm", "Thứ Sáu", "Thứ Bảy" };
        public string TimeText => now.ToString("HH':'mm':'ss");
        public string DateText => Days[(int)now.DayOfWeek] + ", " + now.ToString("dd'/'MM'/'yyyy");

        // ---------- Trạng thái kết nối CSDL ----------
        private bool? dbConnected;          // null = đang kiểm tra
        public bool IsDbChecking => dbConnected == null;
        public bool IsDbConnected => dbConnected == true;
        public bool IsDbFailed => dbConnected == false;
        public string DbStatusText => dbConnected switch
        {
            null => "Đang kiểm tra kết nối CSDL…",
            true => "Đã kết nối máy chủ CSDL",
            false => "Không kết nối được máy chủ CSDL"
        };

        // ---------- Lệnh ----------
        public ICommand LoginCommand { get; }
        public ICommand ClearCommand { get; }
        public ICommand ExitCommand { get; }

        // ViewModel không đụng control → báo cho View tự làm
        public event EventHandler? PasswordCleared;   // xóa ô mật khẩu, con trỏ về ô mật khẩu
        public event EventHandler? FormCleared;       // xóa cả form, con trỏ về ô tên

        public LoginViewModel(IAccountService accountService, ITimerFactory timerFactory, IWindowService windowService, ISessionService sessionService)
        {
            this.accountService = accountService ?? throw new ArgumentNullException(nameof(accountService));
            if (timerFactory == null) throw new ArgumentNullException(nameof(timerFactory));
            this.windowService = windowService ?? throw new ArgumentNullException(nameof(windowService));
            this.sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));

            clock = timerFactory.Create(TimeSpan.FromSeconds(1));
            clock.Tick += (s, e) =>
            {
                now = DateTime.Now;
                OnPropertyChanged(nameof(TimeText));
                OnPropertyChanged(nameof(DateText));
            };
            clock.Start();
            LoginCommand = new RelayCommand(async _ => await LoginAsync(), _=> !IsBusy && !IsDbChecking);
            ClearCommand = new RelayCommand(_ => Clear());
            ExitCommand = new RelayCommand(_ =>
            {
                StopClock();
                this.windowService.ExitApp();
            });
            string? saved = RememberedLogin.Load();
            if (saved != null) { username = saved; rememberMe = true; }
            _=CheckDatabaseAsync();
        }

        // Kiểm tra kết nối ở luồng nền để cửa sổ không bị đơ
        private void SetDbStatus(bool? ok)
        {
            dbConnected = ok;
            OnPropertyChanged(nameof(IsDbChecking));
            OnPropertyChanged(nameof(IsDbConnected));
            OnPropertyChanged(nameof(IsDbFailed));
            OnPropertyChanged(nameof(DbStatusText));
            OnPropertyChanged(nameof(LoginButtonText));
            CommandManager.InvalidateRequerySuggested();
        }

        private async Task CheckDatabaseAsync()
        {
            bool ok;
            try
            {
                ok = await Task.Run(() => accountService.CanConnect());
            }
            catch (Exception)
            {
                ok = false;
            }
            SetDbStatus(ok);
        }

        private async Task LoginAsync()
        {
            if (IsBusy||IsDbChecking) return;
            string user = Username.Trim();
            string pass = Password;
            if (user.Length == 0 || pass.Length == 0)
            {
                Message = "Vui lòng nhập tên đăng nhập và mật khẩu.";
                return;
            }
            IsBusy = true;
            Account? account;
            try
            {
                account = await Task.Run(() => accountService.Login(user, pass));
                SetDbStatus(true);
            }
            catch (Exception)
            {
                SetDbStatus(false);
                Message = "Không kết nối được cơ sở dữ liệu. Kiểm tra SQL Server rồi thử lại.";
                return;
            }
            finally
            {
                IsBusy = false;
            }
            //khi sai mật khẩu
            if (account == null)
            {
                Password = "";                                // xóa mật khẩu, giữ tên
                PasswordCleared?.Invoke(this, EventArgs.Empty);
                Message = "Sai tên đăng nhập hoặc mật khẩu."; // đặt SAU khi xóa mật khẩu
                return;
            }
            //khi tài khoản bị khóa
            if (!account.IsActive)
            {
                Password = "";                                // xóa mật khẩu, giữ tên
                PasswordCleared?.Invoke(this, EventArgs.Empty);
                Message = "Tài khoản đã bị khóa.";
                return;
            }
            if (RememberMe) RememberedLogin.Save(user);
            else RememberedLogin.Clear();

            sessionService.SignIn(account);
            StopClock();
            windowService.OpenMainWindow();
        }

        // Dừng đồng hồ: khi đăng nhập xong, bấm Thoát, hoặc View báo cửa sổ đã đóng (bấm X)
        public void StopClock() => clock.Stop();

        private void Clear()
        {
            Username = "";
            Password = "";
            Message = "";
            FormCleared?.Invoke(this, EventArgs.Empty);
        }
    }
}