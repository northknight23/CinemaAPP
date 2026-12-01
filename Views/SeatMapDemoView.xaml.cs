using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Threading;
using CinemaAPP.Helpers;
using CinemaAPP.ViewModels;

namespace CinemaAPP.Views
{
    public partial class SeatMapDemoView : UserControl
    {
        public SeatMapDemoView()
        {
            InitializeComponent();

            // ViewModel kiểm tra đơn xong thì nhờ View mở hộp thoại in
            if (DataContext is SeatMapDemoViewModel viewModel)
                viewModel.PrintRequested += (_, ticket) => PrintTicket(viewModel, ticket);

            int tickCount = 0;
            var availabilityTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            void RefreshAvailability()
            {
                if (DataContext is SeatMapDemoViewModel vm)
                    vm.RefreshShowtimeAvailability();
            }
            availabilityTimer.Tick += async (_, _) =>
            {
                RefreshAvailability();
                tickCount++;
                if (tickCount % 3 == 0 && DataContext is SeatMapDemoViewModel vm)
                    await vm.SyncFromDatabaseAsync();
            };
            Loaded += (_, _) =>
            {
                CinemaSync.RoomsChanged += OnExternalDataChanged;
                CinemaSync.BookingsChanged += OnExternalDataChanged;
                RefreshAvailability();
                availabilityTimer.Start();
            };
            Unloaded += (_, _) =>
            {
                availabilityTimer.Stop();
                CinemaSync.RoomsChanged -= OnExternalDataChanged;
                CinemaSync.BookingsChanged -= OnExternalDataChanged;
            };
        }

        private void OnExternalDataChanged()
        {
            Dispatcher.BeginInvoke(async () =>
            {
                if (DataContext is SeatMapDemoViewModel vm)
                    await vm.SyncFromDatabaseAsync();
            });
        }

        // Chỉ lo phần giao diện in: hộp thoại máy in, khổ giấy, dựng trang
        private void PrintTicket(SeatMapDemoViewModel vm, PrintableTicket ticket)
        {
            try
            {
                var dialog = new PrintDialog();
                if (dialog.ShowDialog() != true) return;
                if (!vm.IsStillPaid(ticket)) return;   // đơn bị hủy trong lúc chọn máy in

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
                vm.ReportPrintError();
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
