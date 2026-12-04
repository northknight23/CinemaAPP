using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using CinemaAPP.ViewModels;

namespace CinemaAPP.Views
{
    public partial class SeatMapDemoView : UserControl
    {
        public SeatMapDemoView()
        {
            InitializeComponent();

            // ViewModel kiểm tra đơn xong thì nhờ View mở hộp thoại in
            DataContextChanged += (_, e) =>
            {
                if (e.OldValue is SeatMapDemoViewModel oldVm)
                    oldVm.PrintRequested -= OnPrintRequested;
                if (e.NewValue is SeatMapDemoViewModel newVm)
                    newVm.PrintRequested += OnPrintRequested;
            };

            if (DataContext is SeatMapDemoViewModel initialVm)
                initialVm.PrintRequested += OnPrintRequested;

            Loaded += (_, _) => (DataContext as SeatMapDemoViewModel)?.Activate();
            Unloaded += (_, _) => (DataContext as SeatMapDemoViewModel)?.Deactivate();
        }

        private void OnPrintRequested(object? sender, PrintableTicket ticket)
        {
            if (sender is SeatMapDemoViewModel vm)
                PrintTicket(vm, ticket);
        }

        // Chỉ lo phần giao diện in: hộp thoại máy in, khổ giấy, dựng trang
        private void PrintTicket(SeatMapDemoViewModel vm, PrintableTicket ticket)
        {
            try
            {
                var dialog = new PrintDialog();
                if (dialog.ShowDialog() != true) return;
                // Phòng trường hợp đơn bị hủy ngay trong lúc nhân viên đang chọn máy in
                if (!vm.IsStillPaid(ticket)) return;

                var capabilities = dialog.PrintQueue.GetPrintCapabilities(dialog.PrintTicket);
                var area = capabilities.PageImageableArea;
                double left = area?.OriginWidth ?? 0;
                double top = area?.OriginHeight ?? 0;
                double width = area?.ExtentWidth ?? dialog.PrintableAreaWidth;
                double height = area?.ExtentHeight ?? dialog.PrintableAreaHeight;
                var pageSize = new Size(capabilities.OrientedPageMediaWidth ?? left + width,
                    capabilities.OrientedPageMediaHeight ?? top + height);
                dialog.PrintDocument(BuildPrintDocument(ticket, pageSize, new Rect(left, top, width, height)).DocumentPaginator,
                    $"UIT Cinema - Don {ticket.TicketCode}");
            }
            catch (Exception ex) when (ex is PrintSystemException
                or System.Windows.Xps.XpsException or InvalidOperationException)
            {
                MessageBox.Show(Window.GetWindow(this), "Không gửi được vé đến máy in. Hãy kiểm tra máy in và thử lại.",
                    "In vé", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        internal static FixedDocument BuildPrintDocument(PrintableTicket ticket, Size pageSize, Rect area)
        {
            var card = new TicketCard { DataContext = ticket };
            card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var paper = new Viewbox
            {
                Width = Math.Min(card.DesiredSize.Width, area.Width),
                Height = Math.Min(card.DesiredSize.Height, area.Height),
                Child = card,
            };
            var page = new FixedPage { Width = pageSize.Width, Height = pageSize.Height };
            FixedPage.SetLeft(paper, area.Left + (area.Width - paper.Width) / 2);
            FixedPage.SetTop(paper, area.Top);
            page.Children.Add(paper);
            var content = new PageContent();
            ((IAddChild)content).AddChild(page);
            var document = new FixedDocument();
            document.DocumentPaginator.PageSize = pageSize;
            document.Pages.Add(content);
            return document;
        }
    }
}
