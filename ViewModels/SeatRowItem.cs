using System.Collections.ObjectModel;
using System.Globalization;
using CinemaAPP.Models;
using CinemaAPP.Services;

namespace CinemaAPP.ViewModels
{
    // Một hàng ghế trên sơ đồ (A, B, C...). Gồm cả các ô lối đi.
    public class SeatRowItem
    {
        public string RowLabel { get; init; } = "";
        public ObservableCollection<SeatItem> Seats { get; } = new ObservableCollection<SeatItem>();

        // Dựng danh sách ô ghế UI (gộp cặp ghế đôi, tính giá theo BookingService.SeatPrice) từ Model Seat thuần.
        public static List<SeatItem> BuildItems(IEnumerable<Seat> source, decimal basePrice)
        {
            var items = new List<SeatItem>();
            foreach (var row in source.GroupBy(s => s.RowLabel).OrderBy(g => g.Key))
            {
                var seats = row.OrderBy(s => s.SeatNumber).ToArray();
                for (int i = 0; i < seats.Length; i++)
                {
                    var seat = seats[i];
                    var ids = new List<int> { seat.SeatID };
                    string number = seat.SeatNumber.ToString();
                    if (seat.SeatType == SeatType.Couple)
                    {
                        if (seat.SeatNumber % 2 != 1 || i + 1 >= seats.Length
                            || seats[i + 1].SeatType != SeatType.Couple || seats[i + 1].SeatNumber != seat.SeatNumber + 1)
                            throw new InvalidOperationException($"Ghế đôi hàng {seat.RowLabel} chưa có cặp hợp lệ.");
                        ids.Add(seats[++i].SeatID);
                        number += "-" + seats[i].SeatNumber;
                    }
                    items.Add(new SeatItem
                    {
                        SeatID = seat.SeatID,
                        SeatIDs = ids,
                        RowLabel = seat.RowLabel,
                        NumberText = number,
                        Type = seat.SeatType,
                        Price = BookingService.SeatPrice(basePrice, seat.SeatType) * ids.Count,
                    });
                }
            }
            return items;
        }

        // Gom ghế thành từng hàng kèm lối đi và trạng thái đã bán (dùng chung cho màn Bán vé và Quản lý phòng).
        public static List<SeatRowItem> BuildRows(
            IReadOnlyList<Seat> seats,
            decimal basePrice,
            IReadOnlySet<int>? soldSeatIds = null)
        {
            var items = BuildItems(seats, basePrice);
            var rows = new List<SeatRowItem>();
            foreach (var group in items.GroupBy(s => s.RowLabel))
            {
                var row = new SeatRowItem { RowLabel = group.Key };
                int lastNumber = seats.Where(s => s.RowLabel == group.Key).Max(s => s.SeatNumber);
                foreach (var seat in group)
                {
                    int number = int.Parse(seat.NumberText.Split('-')[0], CultureInfo.InvariantCulture);
                    if (lastNumber >= 6 && (number == 3 || number == lastNumber - 1))
                        row.Seats.Add(SeatItem.Aisle());
                    if (soldSeatIds != null)
                        seat.IsSold = seat.SeatIDs.Any(soldSeatIds.Contains);
                    row.Seats.Add(seat);
                }
                rows.Add(row);
            }
            return rows;
        }
    }
}
