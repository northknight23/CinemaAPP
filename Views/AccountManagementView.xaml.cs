using System.Windows;
using System.Windows.Controls;
using CinemaAPP.ViewModels;

namespace CinemaAPP.Views
{
    public partial class AccountManagementView : UserControl
    {
        public AccountManagementView()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.OldValue is AccountManagementViewModel oldVm)
                oldVm.PasswordsCleared -= OnPasswordsCleared;

            if (e.NewValue is AccountManagementViewModel newVm)
                newVm.PasswordsCleared += OnPasswordsCleared;
        }

        // ViewModel nhờ View xóa 2 ô mật khẩu (khi chọn dòng khác, bấm Mới, lưu xong…)
        private void OnPasswordsCleared(object? s, EventArgs e)
        {
            pwdNew.Clear();
            pwdConfirm.Clear();
        }

        // PasswordBox không binding được → chuyển mật khẩu sang ViewModel ở đây (giống màn Login)
        private void PwdNew_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (DataContext is AccountManagementViewModel vm)
                vm.NewPassword = pwdNew.Password;
        }

        private void PwdConfirm_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (DataContext is AccountManagementViewModel vm)
                vm.ConfirmPassword = pwdConfirm.Password;
        }
    }
}
