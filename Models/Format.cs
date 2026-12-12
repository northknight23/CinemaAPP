using System.Globalization;

namespace CinemaAPP.Models
{
    // Định dạng số kiểu Việt Nam: 1.250.000 đ
    public static class Format
    {
        public static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

        public static string Money(decimal amount) => amount.ToString("N0", Vi) + " đ";

        public static string Number(int n) => n.ToString("N0", Vi);

        private const decimal MaxSqlMoney = 922_337_203_685_477m;

        // Phân tích số tiền nguyên không âm kiểu Việt Nam: chấp nhận "2140000", "2.140.000", "2,140,000", "2 140 000".
        // Từ chối số âm, dấu +/-, chữ cái, ký tự lạ, nhóm phân cách sai (vd "100.5", "1..000") hoặc tràn kiểu MONEY.
        public static decimal? TryParseMoney(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string s = text.Trim();

            char? sep = null;
            foreach (char c in s)
            {
                if (char.IsAsciiDigit(c)) continue;
                if (c is '.' or ',' or ' ')
                {
                    if (sep != null && sep != c) return null;   // không trộn lẫn nhiều dấu phân cách
                    sep = c;
                    continue;
                }
                return null;                                     // từ chối dấu '-', '+', chữ cái, ký tự lạ
            }

            string digits;
            if (sep == null)
            {
                digits = s;
            }
            else
            {
                string[] groups = s.Split(sep.Value);
                if (groups[0].Length is < 1 or > 3) return null;
                for (int i = 1; i < groups.Length; i++)
                {
                    if (groups[i].Length != 3) return null;      // mỗi nhóm nghìn sau dấu phân cách phải đủ 3 chữ số
                }
                digits = string.Concat(groups);
            }

            if (digits.Length == 0 || !decimal.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out decimal value))
                return null;
            return value <= MaxSqlMoney ? value : null;
        }

        // 19.850.000 → "19,9" (đơn vị triệu, dùng trên cột biểu đồ)
        public static string Million(decimal amount) => (amount / 1_000_000m).ToString("0.0", Vi);

        // Tỷ lệ thay đổi so với kỳ trước — dùng chung cho Tổng quan, Khách hàng, Tài khoản.
        // Kỳ trước = 0: không chia được → nay có số thì "Mới", nay cũng 0 thì "0%".
        // signed = true  → "+12,5%" / "-3%"      (Tổng quan: không có mũi tên nên cần dấu)
        // signed = false → "12,5%"               (Khách hàng, Tài khoản: đã có mũi tên ↑↓)
        public static string Change(decimal now, decimal before, bool signed = false)
        {
            if (before == 0) return now == 0 ? "0%" : "Mới";
            decimal pct = Math.Round((now - before) * 100m / before, 1);
            if (!signed) pct = Math.Abs(pct);
            string sign = signed && pct > 0 ? "+" : "";
            return sign + pct.ToString("0.#", Vi) + "%";
        }
    }
}
