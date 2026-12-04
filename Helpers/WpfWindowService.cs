using System.Windows;
using CinemaAPP.Services;
using CinemaAPP.Views;

namespace CinemaAPP.Helpers
{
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
