using System.Collections.Generic;
using CinemaAPP.Models;

namespace CinemaAPP.Services
{
    public interface IMovieService
    {
        List<Movie> GetAll();
        void Save(Movie movie);
        void Delete(int movieId);
    }
}
