using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CinemaAPP.Models;

namespace CinemaAPP.ViewModels
{
    /// <summary>
    /// Dựng danh sách ô ghế và hàng ghế hiển thị (kèm lối đi, ghế đôi, trạng thái đã bán) ở tầng ViewModel.
    /// </summary>
    public static class SeatMapBuilder
    {
        public static List<SeatItem> BuildSeatItems(IEnumerable<Seat> source, decimal basePrice)
        {
            return SeatLayout.GroupSeatUnits(source, basePrice)
                .Select(unit => new SeatItem
                {
                    SeatID = unit.SeatIDs[0],
                    SeatIDs = unit.SeatIDs,
                    RowLabel = unit.RowLabel,
                    NumberText = unit.NumberText,
                    Type = unit.Type,
                    Price = unit.TotalPrice,
                })
                .ToList();
        }

        public static List<SeatRowItem> BuildSeatRows(
            IReadOnlyList<Seat> seats,
            decimal basePrice,
            IReadOnlySet<int>? soldSeatIds = null)
        {
            var items = BuildSeatItems(seats, basePrice);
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
