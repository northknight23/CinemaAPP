using System.Windows;
using CinemaAPP.ViewModels;

namespace CinemaAPP
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            var vm = App.CreateMainViewModel();
            DataContext = vm;
            Closed += (_, _) => vm.StopTimer();
        }
    }
}
