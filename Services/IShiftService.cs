using CinemaAPP.Models;

namespace CinemaAPP.Services
{
    // Hợp đồng nghiệp vụ chốt ca nhân viên và xác nhận bàn giao / đối soát tiền mặt của Quản trị viên.
    public interface IShiftService
    {
        List<ShiftHandover> GetByDate(DateTime day);
        ShiftHandover? GetForStaff(DateTime day, string username);
        // Nộp chốt ca / xác nhận bàn giao trong transaction Serializable và trả về tổng tiền mặt thực tế của ca trên SQL Server.
        decimal SubmitShiftReport(DateTime day, int staffAccountId, decimal countedCash, string note);
        decimal ConfirmHandover(DateTime day, string staffUsername, int adminAccountId, decimal countedCash, string note);
    }
}
