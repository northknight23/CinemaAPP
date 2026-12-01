using System.Windows;
using CinemaAPP.Views;

namespace CinemaAPP.Services
{
    public interface IWindowService
    {
        void LogoutToLogin();
    }

    public sealed class WpfWindowService : IWindowService
    {
        public void LogoutToLogin()
        {
            var loginWin = new LoginWindow();
            Application.Current.MainWindow = loginWin;
            loginWin.Show();

            foreach (Window w in Application.Current.Windows)
            {
                if (w is MainWindow)
                {
                    w.Close();
                    break;
                }
            }
        }
    }
}
