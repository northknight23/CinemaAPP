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
        public static decimal SeatPrice(decimal basePrice, SeatType type) =>
            decimal.Round(type == SeatType.Standard ? basePrice : basePrice * 1.2m, 4, MidpointRounding.AwayFromZero);

        public static List<SeatItem> BuildSeatItems(IEnumerable<Seat> source, decimal basePrice)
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
                        Price = SeatPrice(basePrice, seat.SeatType) * ids.Count,
                    });
                }
            }
            return items;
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
