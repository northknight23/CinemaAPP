using System.Windows.Controls;
using CinemaAPP.ViewModels;

namespace CinemaAPP.Views
{
    public partial class RoomManagementView : UserControl
    {
        public RoomManagementView()
        {
            InitializeComponent();
            Loaded += (_, _) => (DataContext as RoomManagementViewModel)?.Activate();
            Unloaded += (_, _) => (DataContext as RoomManagementViewModel)?.Deactivate();
        }
    }
}
