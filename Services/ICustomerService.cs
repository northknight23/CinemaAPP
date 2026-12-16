using System.Collections.Generic;
using CinemaAPP.Models;

namespace CinemaAPP.Services
{
    // Khách hàng thành viên: màn Quản lý khách hàng + tra cứu ở Tổng quan nhân viên
    public interface ICustomerService
    {
        List<Customer> GetAll();
        (decimal ThisPeriod, decimal LastPeriod) GetMemberRevenue();
        List<CustomerPurchase> GetRecentPurchases(int customerId, int top);
        Customer? FindByPhone(string phone);
        int Create(string fullName, string phone);
        void Update(int customerId, string fullName, string phone);
        void Delete(int customerId);
    }
}
