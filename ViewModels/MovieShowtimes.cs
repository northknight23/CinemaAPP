using System.Windows.Media;
using CinemaAPP.Helpers;
using CinemaAPP.Models;

namespace CinemaAPP.ViewModels
{
    // Một phim và các suất của nó trong ngày (một nhóm ở cột bên trái).
    public class MovieShowtimes : ObservableObject
    {
        public string Title { get; init; } = "";
        public string AgeRating { get; init; } = "";    // P, K, T13, T16, T18
        public string Genre { get; init; } = "";
        public int DurationMin { get; init; }
        public string? PosterPath { get; init; }        // cột MOVIE.PosterPath, chưa có thì để khung trống
        public ImageSource? PosterSource => new Movie { PosterPath = PosterPath }.PosterSource;
        public List<ShowtimeOption> Showtimes { get; } = new List<ShowtimeOption>();

        public string InfoLine => $"{Genre} · {DurationMin} phút";

        // Nhóm có suất đang chọn thì viền xanh
        private bool isCurrent;
        public bool IsCurrent { get => isCurrent; set => SetProperty(ref isCurrent, value); }

        // Gom danh sách Model Showtime thuần từ Service thành các nhóm phim + thẻ suất chiếu hiển thị ở cột trái POS.
        public static List<MovieShowtimes> GroupFrom(IEnumerable<Models.Showtime> showtimes)
        {
            var movies = new Dictionary<int, MovieShowtimes>();
            foreach (var s in showtimes)
            {
                if (!movies.TryGetValue(s.MovieID, out var movie))
                {
                    movie = new MovieShowtimes
                    {
                        Title = s.Title,
                        DurationMin = s.DurationMin,
                        AgeRating = s.AgeRating,
                        Genre = s.Genre,
                        PosterPath = s.PosterPath,
                    };
                    movies.Add(s.MovieID, movie);
                }
                movie.Showtimes.Add(new ShowtimeOption
                {
                    ShowtimeID = s.ShowtimeID,
                    RoomID = s.RoomID,
                    StartTime = s.StartTime,
                    BasePrice = s.BasePrice,
                    ShowFormat = s.ShowFormat,
                    AudioType = s.AudioType,
                    MovieTitle = movie.Title,
                    DurationMin = movie.DurationMin,
                    RoomName = s.RoomName,
                    FreeSeats = Math.Max(0, s.TotalSeats - s.SoldSeats),
                });
            }
            return movies.Values.ToList();
        }
    }
}
