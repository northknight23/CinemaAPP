namespace CinemaAPP.Services
{
    public interface IWindowService
    {
        void LogoutToLogin();

        // Đăng nhập thành công: mở cửa sổ chính, đóng cửa sổ đăng nhập
        void OpenMainWindow();

        // Thoát ứng dụng
        void ExitApp();
    }
}
