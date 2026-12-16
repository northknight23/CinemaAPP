using System.Collections.ObjectModel;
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

        // Khách vừa tra cứu ở Tổng quan nhân viên: giữ trong cả phiên, đăng xuất thì xóa
        ObservableCollection<Customer> RecentLookups { get; }

        void SignIn(Account account);
        void Logout();
    }

    public sealed class AppSessionService : ISessionService
    {
        public Account? CurrentUser => AppSession.CurrentUser;
        public bool IsAdmin => AppSession.IsAdmin;
        public ObservableCollection<Customer> RecentLookups => AppSession.RecentLookups;
        public void SignIn(Account account) => AppSession.CurrentUser = account;
        public void Logout() => AppSession.Logout();
    }
}
