using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CinemaAPP.Models
{
    public sealed record SeatUnit(
        IReadOnlyList<int> SeatIDs,
        string RowLabel,
        string NumberText,
        SeatType Type,
        decimal UnitPrice,
        decimal TotalPrice)
    {
        public string Label => RowLabel + NumberText;
    }

    /// <summary>
    /// Quy tắc thuần nghiệp vụ về nhãn hàng, phân loại ghế mặc định, giá ghế và ghép cặp ghế đôi (không đụng CSDL/UI).
    /// </summary>
    public static class SeatLayout
    {
        // Bỏ chữ I để tránh nhầm với số 1 (đồng bộ với seed.sql).
        private const string RowAlphabet = "ABCDEFGHJKLMNOPQRSTUVWXYZ";

        public static string GetRowLabel(int zeroBasedIndex)
        {
            if (zeroBasedIndex < 0 || zeroBasedIndex >= RowAlphabet.Length)
                throw new ArgumentOutOfRangeException(nameof(zeroBasedIndex), "Số hàng ghế hợp lệ từ 1 đến 25 hàng (A - Z, bỏ I).");
            return RowAlphabet[zeroBasedIndex].ToString();
        }

        // Hàng cuối là Couple nếu có từ 4 hàng và số ghế mỗi hàng chẵn;
        // 3 hàng đầu (hoặc 4 hàng đầu với IMAX) là Standard, các hàng giữa là Vip.
        public static string GetDefaultSeatType(string? roomType, int rowIndexZeroBased, int numRows, int seatsPerRow)
        {
            bool hasCoupleRow = numRows >= 4 && seatsPerRow >= 2 && seatsPerRow % 2 == 0;
            if (hasCoupleRow && rowIndexZeroBased == numRows - 1)
                return "Couple";

            bool isImax = string.Equals(roomType?.Trim(), "IMAX", StringComparison.OrdinalIgnoreCase);
            int maxStdRows = isImax ? 4 : 3;
            int stdRows = numRows <= maxStdRows + (hasCoupleRow ? 1 : 0)
                ? Math.Max(1, numRows - (hasCoupleRow ? 2 : 1))
                : maxStdRows;

            return rowIndexZeroBased < stdRows ? "Standard" : "Vip";
        }

        public static decimal SeatPrice(decimal basePrice, SeatType type) =>
            decimal.Round(type == SeatType.Standard ? basePrice : basePrice * 1.2m, 4, MidpointRounding.AwayFromZero);

        // Gom ghế vật lý thành từng đơn vị bán (ghế đôi = 2 ghế liền kề lẻ-chẵn) và tính giá dùng chung cho cả POS lẫn BookingService.
        public static List<SeatUnit> GroupSeatUnits(IEnumerable<Seat> source, decimal basePrice)
        {
            var units = new List<SeatUnit>();
            foreach (var row in source.GroupBy(s => s.RowLabel).OrderBy(g => g.Key))
            {
                var seats = row.OrderBy(s => s.SeatNumber).ToArray();
                for (int i = 0; i < seats.Length; i++)
                {
                    var seat = seats[i];
                    var ids = new List<int> { seat.SeatID };
                    string number = seat.SeatNumber.ToString(CultureInfo.InvariantCulture);
                    if (seat.SeatType == SeatType.Couple)
                    {
                        if (seat.SeatNumber % 2 != 1 || i + 1 >= seats.Length
                            || seats[i + 1].SeatType != SeatType.Couple || seats[i + 1].SeatNumber != seat.SeatNumber + 1)
                            throw new InvalidOperationException($"Ghế đôi hàng {seat.RowLabel} chưa có cặp hợp lệ.");
                        ids.Add(seats[++i].SeatID);
                        number += "-" + seats[i].SeatNumber.ToString(CultureInfo.InvariantCulture);
                    }
                    decimal unitPrice = SeatPrice(basePrice, seat.SeatType);
                    units.Add(new SeatUnit(ids, seat.RowLabel, number, seat.SeatType, unitPrice, unitPrice * ids.Count));
                }
            }
            return units;
        }
    }
}
