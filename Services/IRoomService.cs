using System.Collections.Generic;
using CinemaAPP.Models;

namespace CinemaAPP.Services
{
    public interface IRoomService
    {
        List<Room> GetAll();
        List<RoomShowtimeInfo> GetTodayShowtimes(int roomId);
        void Save(Room room);
        void Delete(int roomId);
        (List<Seat> Seats, HashSet<int> SoldSeatIds) GetSeatMap(int roomId, int? showtimeId = null);
    }
}
