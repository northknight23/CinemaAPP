using System;

namespace CinemaAPP.Models
{
    /// <summary>
    /// Quy tắc thuần nghiệp vụ về nhãn hàng và phân loại ghế mặc định của phòng chiếu (không đụng CSDL).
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
    }
}
