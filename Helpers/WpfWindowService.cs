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

        public void OpenMainWindow()
        {
            var main = new MainWindow();
            Application.Current.MainWindow = main;
            main.Show();

            foreach (Window w in Application.Current.Windows)
            {
                if (w is LoginWindow)
                {
                    w.Close();
                    break;
                }
            }
        }

        public void ExitApp() => Application.Current.Shutdown();
    }
}
