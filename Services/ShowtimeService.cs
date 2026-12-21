using System.Data;
using CinemaAPP.Data;
using CinemaAPP.Models;
using Microsoft.Data.SqlClient;

namespace CinemaAPP.Services
{
    // Đọc / ghi bảng SHOWTIME. Lỗi CSDL không nuốt ở đây: ViewModel bắt và báo cho người dùng.
    public class ShowtimeService : IShowtimeService
    {
        public const int CleaningMinutes = ShowtimeRules.CleaningMinutes;   // giữ tương thích đọc hằng cũ nếu cần
        public const int SaleOpenDays = ShowtimeRules.SaleOpenDays;

        private const string SelectSql =
            @"SELECT s.ShowtimeID, s.MovieID, s.RoomID, s.StartTime, s.ShowFormat, s.AudioType, s.BasePrice,
                     m.Title, m.DurationMin, m.Genre, m.Agerating, r.RoomName, r.RoomType,
                     ISNULL(se.Total, r.NumRows * r.SeatsPerRow), ISNULL(t.Sold, 0), ISNULL(rev.Revenue, 0), m.PosterPath
              FROM SHOWTIME s
              JOIN MOVIE m ON m.MovieID = s.MovieID
              JOIN ROOM r ON r.RoomID = s.RoomID
              OUTER APPLY (SELECT NULLIF(COUNT(*), 0) AS Total FROM SEAT WHERE SEAT.RoomID = s.RoomID) se
              OUTER APPLY (SELECT COUNT(*) AS Sold
                           FROM TICKET tk JOIN BOOKING b ON b.BookingID = tk.BookingID
                           WHERE tk.ShowtimeID = s.ShowtimeID AND ISNULL(b.BookingStatus, '') <> @Cancelled) t
              OUTER APPLY (SELECT SUM(b.TotalAmount) AS Revenue
                           FROM BOOKING b
                           WHERE ISNULL(b.BookingStatus, '') <> @Cancelled
                             AND EXISTS (SELECT 1 FROM TICKET tk WHERE tk.BookingID = b.BookingID AND tk.ShowtimeID = s.ShowtimeID)) rev";

        // Suất bắt đầu trong [from, to)
        public List<Showtime> GetRange(DateTime from, DateTime to)
        {
            using SqlConnection conn = Db.Open();
            using var cmd = new SqlCommand(SelectSql + " WHERE s.StartTime >= @From AND s.StartTime < @To ORDER BY s.StartTime, r.RoomName", conn);
            cmd.Parameters.Add("@From", SqlDbType.DateTime2).Value = from;
            cmd.Parameters.Add("@To", SqlDbType.DateTime2).Value = to;
            return Read(cmd);
        }

        // Suất có sẵn trong cùng phòng bị chồng giờ với suất mới (đã tính dọn phòng ở cả hai), không có thì null.
        // excludeShowtimeId dùng khi SỬA một suất (không so với chính nó).
        public Showtime? FindOverlap(int roomId, DateTime start, int durationMin, int excludeShowtimeId = 0)
        {
            using SqlConnection conn = Db.Open();
            return FindOverlapCore(conn, null, roomId, start, durationMin, excludeShowtimeId);
        }

        // Đếm lại vé ngay trước khi sửa / hủy: quầy khác có thể vừa bán.
        public int CountSoldSeats(int showtimeId)
        {
            using SqlConnection conn = Db.Open();
            return CountSoldSeatsCore(conn, null, showtimeId);
        }

        // Thêm suất nguyên tử: khóa phòng (UPDLOCK, HOLDLOCK), kiểm tra phim / giờ / trùng lịch và ghi trong cùng transaction Serializable.
        public int Add(Showtime s)
        {
            using SqlConnection conn = Db.Open();
            using SqlTransaction tx = conn.BeginTransaction(IsolationLevel.Serializable);
            try
            {
                string roomType = LockRoom(conn, tx, s.RoomID);
                if (s.ShowFormat.Equals("IMAX", StringComparison.OrdinalIgnoreCase)
                    && !roomType.Equals("IMAX", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Định dạng IMAX chỉ chiếu được ở phòng IMAX.");

                var (durationMin, movieStatus, serverNow) = ReadMovieAndNow(conn, tx, s.MovieID);
                if (durationMin <= 0)
                    throw new InvalidOperationException("Phim chưa có thời lượng, cập nhật ở mục Phim trước.");
                if (movieStatus == "Ngừng chiếu")
                    throw new InvalidOperationException("Phim đã ngừng chiếu, không xếp thêm suất.");
                if (s.StartTime <= serverNow)
                    throw new InvalidOperationException("Giờ bắt đầu đã qua, chọn giờ muộn hơn.");

                Showtime? clash = FindOverlapCore(conn, tx, s.RoomID, s.StartTime, durationMin, excludeShowtimeId: 0);
                if (clash != null)
                    throw new ShowtimeOverlapException(clash);

                using var cmd = new SqlCommand(
                    @"INSERT INTO SHOWTIME (MovieID, RoomID, StartTime, ShowFormat, AudioType, BasePrice)
                      VALUES (@MovieID, @RoomID, @StartTime, @ShowFormat, @AudioType, @BasePrice);
                      SELECT CAST(SCOPE_IDENTITY() AS INT);", conn, tx);
                AddFields(cmd, s);
                s.ShowtimeID = (int)cmd.ExecuteScalar()!;
                tx.Commit();
                return s.ShowtimeID;
            }
            catch
            {
                try { tx.Rollback(); } catch { }
                throw;
            }
        }

        // Cập nhật suất nguyên tử: khóa phòng đích + khóa suất hiện tại, kiểm tra chưa chiếu / chưa bán vé / không trùng giờ rồi UPDATE.
        public void Update(Showtime s)
        {
            using SqlConnection conn = Db.Open();
            using SqlTransaction tx = conn.BeginTransaction(IsolationLevel.Serializable);
            bool roomChanged = false;
            try
            {
                string roomType = LockRoom(conn, tx, s.RoomID);
                if (s.ShowFormat.Equals("IMAX", StringComparison.OrdinalIgnoreCase)
                    && !roomType.Equals("IMAX", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Định dạng IMAX chỉ chiếu được ở phòng IMAX.");

                DateTime oldStart, serverNow;
                int oldRoomId;
                using (var showCmd = new SqlCommand(
                    @"SELECT StartTime, RoomID, SYSDATETIME() FROM SHOWTIME WITH (UPDLOCK, HOLDLOCK) WHERE ShowtimeID = @ID", conn, tx))
                {
                    showCmd.Parameters.Add("@ID", SqlDbType.Int).Value = s.ShowtimeID;
                    using SqlDataReader rd = showCmd.ExecuteReader();
                    if (!rd.Read())
                        throw new InvalidOperationException("Suất chiếu không còn tồn tại.");
                    oldStart = rd.GetDateTime(0);
                    oldRoomId = rd.GetInt32(1);
                    serverNow = rd.GetDateTime(2);
                }
                roomChanged = s.RoomID != oldRoomId;
                if (oldStart <= serverNow)
                    throw new InvalidOperationException("Suất đã bắt đầu nên không sửa được nữa.");

                int sold = CountSoldSeatsCore(conn, tx, s.ShowtimeID);
                if (sold > 0)
                    throw new InvalidOperationException($"Suất vừa có {sold} vé được bán nên không sửa được nữa.");

                var (durationMin, _, _) = ReadMovieAndNow(conn, tx, s.MovieID);
                if (durationMin <= 0)
                    throw new InvalidOperationException("Phim chưa có thời lượng, cập nhật ở mục Phim trước.");
                if (s.StartTime <= serverNow)
                    throw new InvalidOperationException("Giờ bắt đầu đã qua, chọn giờ muộn hơn.");

                Showtime? clash = FindOverlapCore(conn, tx, s.RoomID, s.StartTime, durationMin, excludeShowtimeId: s.ShowtimeID);
                if (clash != null)
                    throw new ShowtimeOverlapException(clash);

                using var cmd = new SqlCommand(
                    @"UPDATE SHOWTIME SET MovieID = @MovieID, RoomID = @RoomID, StartTime = @StartTime,
                             ShowFormat = @ShowFormat, AudioType = @AudioType, BasePrice = @BasePrice
                      WHERE ShowtimeID = @ID", conn, tx);
                AddFields(cmd, s);
                cmd.Parameters.Add("@ID", SqlDbType.Int).Value = s.ShowtimeID;
                cmd.ExecuteNonQuery();
                tx.Commit();
            }
            catch (SqlException ex) when (ex.Number == 547)
            {
                try { tx.Rollback(); } catch { }
                throw new InvalidOperationException(
                    roomChanged
                        ? "Suất chiếu đã có lịch sử vé liên quan (kể cả đơn đã hủy) nên không đổi phòng chiếu được."
                        : "Suất chiếu còn dữ liệu liên quan nên không cập nhật được.", ex);
            }
            catch
            {
                try { tx.Rollback(); } catch { }
                throw;
            }
        }

        // Hủy suất nguyên tử: khóa suất, kiểm tra chưa bắt đầu và chưa có vé Active rồi mới xóa.
        // Nếu vẫn còn TICKET lịch sử (đơn đã hủy) thì chuyển lỗi FK 547 sang InvalidOperationException để ViewModel không phụ thuộc SqlException.
        public void Delete(int showtimeId)
        {
            using SqlConnection conn = Db.Open();
            using SqlTransaction tx = conn.BeginTransaction(IsolationLevel.Serializable);
            try
            {
                DateTime startTime, serverNow;
                using (var showCmd = new SqlCommand(
                    @"SELECT StartTime, SYSDATETIME() FROM SHOWTIME WITH (UPDLOCK, HOLDLOCK) WHERE ShowtimeID = @ID", conn, tx))
                {
                    showCmd.Parameters.Add("@ID", SqlDbType.Int).Value = showtimeId;
                    using SqlDataReader rd = showCmd.ExecuteReader();
                    if (!rd.Read())
                        throw new InvalidOperationException("Suất chiếu không còn tồn tại.");
                    startTime = rd.GetDateTime(0);
                    serverNow = rd.GetDateTime(1);
                }
                if (startTime <= serverNow)
                    throw new InvalidOperationException("Suất đã bắt đầu nên không hủy được (giữ lại để đối soát).");

                int sold = CountSoldSeatsCore(conn, tx, showtimeId);
                if (sold > 0)
                    throw new InvalidOperationException($"Suất vừa có {sold} vé được bán nên không hủy được.");

                using var cmd = new SqlCommand("DELETE FROM SHOWTIME WHERE ShowtimeID = @ID", conn, tx);
                cmd.Parameters.Add("@ID", SqlDbType.Int).Value = showtimeId;
                cmd.ExecuteNonQuery();
                tx.Commit();
            }
            catch (SqlException ex) when (ex.Number == 547)
            {
                try { tx.Rollback(); } catch { }
                throw new InvalidOperationException("Suất chiếu còn lịch sử vé liên quan (kể cả đơn đã hủy) nên không hủy được.", ex);
            }
            catch
            {
                try { tx.Rollback(); } catch { }
                throw;
            }
        }

        private static string LockRoom(SqlConnection conn, SqlTransaction tx, int roomId)
        {
            using var cmd = new SqlCommand(
                "SELECT ISNULL(RoomType, N'') FROM ROOM WITH (UPDLOCK, HOLDLOCK) WHERE RoomID = @RoomID", conn, tx);
            cmd.Parameters.Add("@RoomID", SqlDbType.Int).Value = roomId;
            object? result = cmd.ExecuteScalar();
            if (result == null || result == DBNull.Value)
                throw new InvalidOperationException("Phòng chiếu không còn tồn tại.");
            return Convert.ToString(result) ?? "";
        }

        private static (int DurationMin, string MovieStatus, DateTime ServerNow) ReadMovieAndNow(
            SqlConnection conn, SqlTransaction tx, int movieId)
        {
            using var cmd = new SqlCommand(
                "SELECT DurationMin, ISNULL(MovieStatus, N''), SYSDATETIME() FROM MOVIE WHERE MovieID = @MovieID", conn, tx);
            cmd.Parameters.Add("@MovieID", SqlDbType.Int).Value = movieId;
            using SqlDataReader rd = cmd.ExecuteReader();
            if (!rd.Read())
                throw new InvalidOperationException("Phim không còn tồn tại.");
            return (rd.GetInt32(0), rd.GetString(1), rd.GetDateTime(2));
        }

        private static Showtime? FindOverlapCore(
            SqlConnection conn, SqlTransaction? tx, int roomId, DateTime start, int durationMin, int excludeShowtimeId)
        {
            DateTime end = start.AddMinutes(durationMin + CleaningMinutes);
            using var cmd = new SqlCommand(
                SelectSql + @" WHERE s.RoomID = @RoomID AND s.ShowtimeID <> @ExcludeID
                                 AND @Start < DATEADD(MINUTE, m.DurationMin + @Clean, s.StartTime)
                                 AND s.StartTime < @End
                               ORDER BY s.StartTime", conn, tx);
            cmd.Parameters.Add("@RoomID", SqlDbType.Int).Value = roomId;
            cmd.Parameters.Add("@ExcludeID", SqlDbType.Int).Value = excludeShowtimeId;
            cmd.Parameters.Add("@Start", SqlDbType.DateTime2).Value = start;
            cmd.Parameters.Add("@End", SqlDbType.DateTime2).Value = end;
            cmd.Parameters.Add("@Clean", SqlDbType.Int).Value = CleaningMinutes;
            return Read(cmd).FirstOrDefault();
        }

        private static int CountSoldSeatsCore(SqlConnection conn, SqlTransaction? tx, int showtimeId)
        {
            using var cmd = new SqlCommand(
                @"SELECT COUNT(*) FROM TICKET tk "
                + (tx == null ? "" : "WITH (HOLDLOCK) ")
                + @"JOIN BOOKING b ON b.BookingID = tk.BookingID
                  WHERE tk.ShowtimeID = @ID AND ISNULL(b.BookingStatus, '') <> @Cancelled", conn, tx);
            cmd.Parameters.Add("@ID", SqlDbType.Int).Value = showtimeId;
            cmd.Parameters.Add("@Cancelled", SqlDbType.NVarChar, 20).Value = BookingStatus.Cancelled.ToString();
            return Convert.ToInt32(cmd.ExecuteScalar());
        }

        public List<RoomOption> GetRooms()
        {
            var list = new List<RoomOption>();
            using SqlConnection conn = Db.Open();
            using var cmd = new SqlCommand(
                @"SELECT r.RoomID, r.RoomName, ISNULL(r.RoomType, ''),
                         ISNULL((SELECT NULLIF(COUNT(*), 0) FROM SEAT WHERE SEAT.RoomID = r.RoomID), r.NumRows * r.SeatsPerRow)
                  FROM ROOM r ORDER BY r.RoomName", conn);
            using SqlDataReader rd = cmd.ExecuteReader();
            while (rd.Read())
                list.Add(new RoomOption(rd.GetInt32(0), rd.GetString(1), rd.GetString(2), rd.GetInt32(3)));
            return list;
        }

        private static void AddFields(SqlCommand cmd, Showtime s)
        {
            cmd.Parameters.Add("@MovieID", SqlDbType.Int).Value = s.MovieID;
            cmd.Parameters.Add("@RoomID", SqlDbType.Int).Value = s.RoomID;
            cmd.Parameters.Add("@StartTime", SqlDbType.DateTime2).Value = s.StartTime;
            cmd.Parameters.Add("@ShowFormat", SqlDbType.NVarChar, 10).Value = s.ShowFormat;
            cmd.Parameters.Add("@AudioType", SqlDbType.NVarChar, 20).Value = s.AudioType;
            cmd.Parameters.Add("@BasePrice", SqlDbType.Money).Value = s.BasePrice;
        }

        private static List<Showtime> Read(SqlCommand cmd)
        {
            cmd.Parameters.Add("@Cancelled", SqlDbType.NVarChar, 20).Value = BookingStatus.Cancelled.ToString();
            var list = new List<Showtime>();
            using SqlDataReader r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new Showtime
                {
                    ShowtimeID = r.GetInt32(0),
                    MovieID = r.GetInt32(1),
                    RoomID = r.GetInt32(2),
                    StartTime = r.GetDateTime(3),
                    ShowFormat = r.IsDBNull(4) ? "2D" : r.GetString(4),
                    AudioType = r.IsDBNull(5) ? "" : r.GetString(5),
                    BasePrice = r.GetDecimal(6),
                    Title = r.GetString(7),
                    DurationMin = r.GetInt32(8),
                    Genre = r.IsDBNull(9) ? "" : r.GetString(9),
                    AgeRating = r.IsDBNull(10) ? "P" : r.GetString(10),
                    RoomName = r.GetString(11),
                    RoomType = r.IsDBNull(12) ? "" : r.GetString(12),
                    TotalSeats = r.GetInt32(13),
                    SoldSeats = r.GetInt32(14),
                    Revenue = r.GetDecimal(15),
                    PosterPath = r.IsDBNull(16) ? null : r.GetString(16),
                });
            }
            return list;
        }
    }

    // Suất chiếu mới / cập nhật bị trùng khung giờ với một suất khác trong cùng phòng.
    public sealed class ShowtimeOverlapException : InvalidOperationException
    {
        public Showtime Clash { get; }

        public ShowtimeOverlapException(Showtime clash)
            : base($"Phòng đã có suất {clash.Title} ({clash.StartTime:HH:mm} – {clash.EndTime.AddMinutes(ShowtimeRules.CleaningMinutes):HH:mm}).")
        {
            Clash = clash;
        }
    }

    // Một phòng trong ô chọn phòng của form suất chiếu
    public record RoomOption(int RoomID, string RoomName, string RoomType, int Capacity)
    {
        public bool IsImax => RoomType.Equals("IMAX", StringComparison.OrdinalIgnoreCase);
        public override string ToString() => string.IsNullOrEmpty(RoomType)
            ? $"{RoomName} · {Capacity} ghế"
            : $"{RoomName} · {RoomType} · {Capacity} ghế";
    }
}
