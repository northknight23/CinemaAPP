using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CinemaAPP.Helpers;

namespace CinemaAPP.Views
{
    // Màn Tổng quan (Quản trị). Logic nằm ở DashboardViewModel, do App tạo và gắn qua DataTemplate.
    public partial class DashboardView : UserControl
    {
        public DashboardView()
        {
            InitializeComponent();
            // Giống màn Phòng / Bán vé: màn hiện thì Activate (bật tự tải lại), ẩn thì Deactivate.
            // MainViewModel cũng gọi Deactivate khi chuyển màn, đăng xuất, đóng cửa sổ.
            Loaded += (_, _) => (DataContext as IActivatable)?.Activate();
            Unloaded += (_, _) => (DataContext as IActivatable)?.Deactivate();
        }

        // Bấm chuột trái vào nút "7 ngày qua" / "⋮" thì mở menu xổ xuống ngay dưới nút.
        private void OpenMenu(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { ContextMenu: { } menu } button) return;
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.DataContext = button.DataContext;
            menu.IsOpen = true;
        }
    }
}
