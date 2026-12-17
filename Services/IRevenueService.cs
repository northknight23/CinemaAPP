using System;
using System.Collections.Generic;
using CinemaAPP.Models;

namespace CinemaAPP.Services
{
    // Số liệu doanh thu: màn Thống kê doanh thu + Tổng quan quản trị (dùng chung để hai màn ra cùng một số)
    public interface IRevenueService
    {
        RevenueSummary GetSummary(DateTime from, DateTime to);
        List<HeatCell> GetHeatmap(DateTime from, DateTime to);
        List<FormatRevenue> GetByFormat(DateTime from, DateTime to);
        List<RevenuePoint> GetByTime(DateTime from, DateTime to, bool byHour);
        List<MovieRevenue> GetTopMovies(DateTime from, DateTime to, int top);
        List<StaffRevenue> GetByStaff(DateTime from, DateTime to);
    }
}
