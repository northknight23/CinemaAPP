using CinemaAPP.Models;

namespace CinemaAPP.Helpers
{
    /// <summary>
    /// Trừu tượng hóa phiên đăng nhập hiện tại để ViewModel kiểm thử được mà không đọc thẳng trạng thái tĩnh.
    /// </summary>
    public interface ISessionService
    {
        Account? CurrentUser { get; }
        bool IsAdmin { get; }


        void SignIn(Account account);
        void Logout();
    }

    public sealed class AppSessionService : ISessionService
    {
        public Account? CurrentUser => AppSession.CurrentUser;
        public bool IsAdmin => AppSession.IsAdmin;
        public void SignIn(Account account) => AppSession.CurrentUser = account;
        public void Logout() => AppSession.Logout();
    }
}
