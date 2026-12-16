using System.Collections.Generic;
using CinemaAPP.Models;

namespace CinemaAPP.Services
{
    // Tài khoản hệ thống: đăng nhập + màn Quản lý tài khoản
    public interface IAccountService
    {
        Account? Login(string username, string password);
        bool CanConnect();
        List<Account> GetAll();
        (int ThisMonth, int LastMonth) GetMonthOrders();
        List<AccountSale> GetRecentSales(int accountId, int top);
        bool UsernameExists(string username);
        int Create(string username, string fullName, string role, string password);
        void Update(int accountId, string fullName, string role, string? newPassword);
        void Delete(int accountId);
        void SetActive(int accountId, bool active);
    }
}
