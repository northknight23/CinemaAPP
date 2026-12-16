using System.Windows.Controls;
using CinemaAPP.Helpers;

namespace CinemaAPP.Views
{
    // Màn Tổng quan của Nhân viên. Logic nằm ở StaffDashboardViewModel, do App tạo và gắn qua DataTemplate.
    public partial class StaffDashboardView : UserControl
    {
        public StaffDashboardView()
        {
            InitializeComponent();
            // Giống màn Phòng / Bán vé: màn hiện thì Activate (bật tự tải lại), ẩn thì Deactivate.
            Loaded += (_, _) => (DataContext as IActivatable)?.Activate();
            Unloaded += (_, _) => (DataContext as IActivatable)?.Deactivate();
        }
    }
}