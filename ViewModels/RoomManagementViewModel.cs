using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CinemaAPP.Helpers;
using CinemaAPP.Models;
using CinemaAPP.Services;

namespace CinemaAPP.ViewModels
{
    public class RoomManagementViewModel : ObservableObject, IActivatable
    {
        private readonly IRoomService _roomService;
        private readonly IDataChangeNotifier _dataNotifier;
        private readonly ITimerFactory _timerFactory;
        private SynchronizationContext? _uiContext;
        private IAppTimer? _liveTimer;

        private List<Room> _allRooms = new();
        private bool _isRefreshing;
        private bool _isBusy;
        private bool _suppressShowtimeReload;
        private long _roomsLoadVersion;
        private long _seatMapVersion;

        private string _searchText = "";
        private string _filterType = "All";

        // KPI
        private int _totalRoomsCount;
        private int _totalSeatsCount;
        private int _activeRoomsCount;
        private int _readyRoomsCount;
        private int _totalTodaySoldCount;

        // Banner thông báo toàn trang
        private string _bannerMessage = "";
        private bool _isMessageError;

        // Modal Form Thêm / Sửa
        private bool _isEditorOpen;
        private string _editorTitle = "Thêm phòng chiếu mới";
        private int _editingRoomId;
        private string _formRoomName = "";
        private string _formRoomType = "2D";
        private string _formNumRowsText = "9";
        private string _formSeatsPerRowText = "12";

        private bool _hasNameError;
        private string _nameError = "";
        private bool _hasDimensionError;
        private string _dimensionError = "";
        private string _editorError = "";

        // Modal xác nhận xóa phòng
        private bool _isDeleteConfirmOpen;
        private Room? _roomToDelete;

        // Modal Sơ đồ ghế
        private bool _isSeatMapOpen;
        private Room? _selectedRoom;
        private string _seatMapSummary = "";
        private RoomShowtimeInfo? _selectedRoomShowtime;
        private ObservableCollection<SeatRowItem> _seatMapRows = new();

        public ObservableCollection<Room> FilteredRooms { get; } = new();
        public ObservableCollection<RoomShowtimeInfo> RoomShowtimes { get; } = new();

        public List<string> RoomTypeOptions { get; } = new()
        {
            "2D",
            "3D",
            "IMAX"
        };

        // ================= TÌM KIẾM & BỘ LỌC =================
        public string SearchText
        {
            get => _searchText;
            set
            {
                if (SetProperty(ref _searchText, value))
                    ApplyFilter();
            }
        }

        public string FilterType
        {
            get => _filterType;
            set
            {
                if (SetProperty(ref _filterType, value))
                {
                    OnPropertyChanged(nameof(IsFilterAll));
                    OnPropertyChanged(nameof(IsFilter2D));
                    OnPropertyChanged(nameof(IsFilter3D));
                    OnPropertyChanged(nameof(IsFilterIMAX));
                    ApplyFilter();
                }
            }
        }

        public bool IsFilterAll => FilterType == "All";
        public bool IsFilter2D => FilterType == "2D";
        public bool IsFilter3D => FilterType == "3D";
        public bool IsFilterIMAX => FilterType == "IMAX";

        public string CountAllText => $"Tất cả ({_allRooms.Count})";
        public string Count2DText => $"2D ({_allRooms.Count(r => (r.RoomType ?? "").ToUpper().Contains("2D"))})";
        public string Count3DText => $"3D ({_allRooms.Count(r => (r.RoomType ?? "").ToUpper().Contains("3D"))})";
        public string CountIMAXText => $"IMAX ({_allRooms.Count(r => (r.RoomType ?? "").ToUpper().Contains("IMAX"))})";

        // ================= KPI CHỈ SỐ =================
        public int TotalRoomsCount
        {
            get => _totalRoomsCount;
            set => SetProperty(ref _totalRoomsCount, value);
        }

        public int TotalSeatsCount
        {
            get => _totalSeatsCount;
            set => SetProperty(ref _totalSeatsCount, value);
        }

        public int ActiveRoomsCount
        {
            get => _activeRoomsCount;
            set => SetProperty(ref _activeRoomsCount, value);
        }

        public int ReadyRoomsCount
        {
            get => _readyRoomsCount;
            set => SetProperty(ref _readyRoomsCount, value);
        }

        public int TotalTodaySoldCount
        {
            get => _totalTodaySoldCount;
            set => SetProperty(ref _totalTodaySoldCount, value);
        }

        // ================= BANNER THÔNG BÁO =================
        public string BannerMessage
        {
            get => _bannerMessage;
            set
            {
                if (SetProperty(ref _bannerMessage, value))
                    OnPropertyChanged(nameof(ShowBanner));
            }
        }
        public bool ShowBanner => !string.IsNullOrEmpty(BannerMessage);

        public bool IsMessageError
        {
            get => _isMessageError;
            set => SetProperty(ref _isMessageError, value);
        }

        // ================= BIỂU MẪU THÊM / SỬA =================
        public bool IsEditorOpen
        {
            get => _isEditorOpen;
            set => SetProperty(ref _isEditorOpen, value);
        }

        public string EditorTitle
        {
            get => _editorTitle;
            set => SetProperty(ref _editorTitle, value);
        }

        public string FormRoomName
        {
            get => _formRoomName;
            set
            {
                if (SetProperty(ref _formRoomName, value))
                {
                    HasNameError = false;
                    NameError = "";
                }
            }
        }

        public string FormRoomType
        {
            get => _formRoomType;
            set
            {
                if (SetProperty(ref _formRoomType, value))
                    OnPropertyChanged(nameof(FormSeatPreview));
            }
        }

        public string FormNumRowsText
        {
            get => _formNumRowsText;
            set
            {
                if (SetProperty(ref _formNumRowsText, value))
                {
                    HasDimensionError = false;
                    DimensionError = "";
                    OnPropertyChanged(nameof(FormSeatPreview));
                }
            }
        }

        public string FormSeatsPerRowText
        {
            get => _formSeatsPerRowText;
            set
            {
                if (SetProperty(ref _formSeatsPerRowText, value))
                {
                    HasDimensionError = false;
                    DimensionError = "";
                    OnPropertyChanged(nameof(FormSeatPreview));
                }
            }
        }

        public string FormSeatPreview
        {
            get
            {
                if (!int.TryParse(FormNumRowsText?.Trim(), out int numRows) ||
                    !int.TryParse(FormSeatsPerRowText?.Trim(), out int seatsPerRow) ||
                    numRows < 1 || numRows > 25 || seatsPerRow < 1 || seatsPerRow > 50)
                {
                    return "Nhập số hàng (1 - 25) và số ghế/hàng (1 - 50)";
                }

                int std = 0, vip = 0, couple = 0;
                for (int r = 0; r < numRows; r++)
                {
                    string type = SeatLayout.GetDefaultSeatType(FormRoomType, r, numRows, seatsPerRow);
                    if (type == "Standard") std += seatsPerRow;
                    else if (type == "Vip") vip += seatsPerRow;
                    else couple += seatsPerRow;
                }

                string maxRow = SeatLayout.GetRowLabel(numRows - 1);
                int total = numRows * seatsPerRow;
                string coupleNote = couple > 0 ? $" · {couple / 2} cặp Đôi" : "";
                return $"{total} ghế (A - {maxRow}, {seatsPerRow} ghế/hàng): {std} Thường · {vip} VIP{coupleNote}";
            }
        }

        public bool HasNameError
        {
            get => _hasNameError;
            set => SetProperty(ref _hasNameError, value);
        }

        public string NameError
        {
            get => _nameError;
            set => SetProperty(ref _nameError, value);
        }

        public bool HasDimensionError
        {
            get => _hasDimensionError;
            set => SetProperty(ref _hasDimensionError, value);
        }

        public string DimensionError
        {
            get => _dimensionError;
            set => SetProperty(ref _dimensionError, value);
        }

        public string EditorError
        {
            get => _editorError;
            set
            {
                if (SetProperty(ref _editorError, value))
                    OnPropertyChanged(nameof(HasEditorError));
            }
        }
        public bool HasEditorError => !string.IsNullOrEmpty(EditorError);

        // ================= XÁC NHẬN XÓA PHÒNG =================
        public bool IsDeleteConfirmOpen
        {
            get => _isDeleteConfirmOpen;
            set => SetProperty(ref _isDeleteConfirmOpen, value);
        }

        public Room? RoomToDelete
        {
            get => _roomToDelete;
            set => SetProperty(ref _roomToDelete, value);
        }

        // ================= MODAL SƠ ĐỒ GHẾ =================
        public bool IsSeatMapOpen
        {
            get => _isSeatMapOpen;
            set => SetProperty(ref _isSeatMapOpen, value);
        }

        public Room? SelectedRoom
        {
            get => _selectedRoom;
            set
            {
                if (SetProperty(ref _selectedRoom, value))
                    OnPropertyChanged(nameof(SeatMapTitle));
            }
        }

        public string SeatMapTitle => SelectedRoom != null
            ? $"Sơ đồ ghế - {SelectedRoom.RoomName} ({SelectedRoom.RoomType})"
            : "Sơ đồ ghế";

        public string SeatMapSummary
        {
            get => _seatMapSummary;
            set => SetProperty(ref _seatMapSummary, value);
        }

        public bool HasRoomShowtimes => RoomShowtimes.Count > 0;
        public bool NoRoomShowtimes => RoomShowtimes.Count == 0;

        public RoomShowtimeInfo? SelectedRoomShowtime
        {
            get => _selectedRoomShowtime;
            set
            {
                if (SetProperty(ref _selectedRoomShowtime, value) && !_suppressShowtimeReload && SelectedRoom != null)
                {
                    long version = ++_seatMapVersion;
                    _ = LoadSeatMapForRoomAsync(SelectedRoom, value?.ShowtimeID, version);
                }
            }
        }

        public ObservableCollection<SeatRowItem> SeatMapRows
        {
            get => _seatMapRows;
            set => SetProperty(ref _seatMapRows, value);
        }

        // ================= CÁC LỆNH (COMMANDS) =================
        public ICommand SetFilterCommand { get; }
        public ICommand NewRoomCommand { get; }
        public ICommand EditRoomCommand { get; }
        public ICommand DeleteRoomCommand { get; }
        public ICommand ConfirmDeleteCommand { get; }
        public ICommand CancelDeleteCommand { get; }
        public ICommand SaveRoomCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand ViewSeatMapCommand { get; }
        public ICommand CloseSeatMapCommand { get; }
        public ICommand ReloadCommand { get; }
        public ICommand DismissBannerCommand { get; }

        public RoomManagementViewModel(
            IRoomService roomService,
            IDataChangeNotifier dataNotifier,
            ITimerFactory timerFactory)
        {
            _roomService = roomService ?? throw new ArgumentNullException(nameof(roomService));
            _dataNotifier = dataNotifier ?? throw new ArgumentNullException(nameof(dataNotifier));
            _timerFactory = timerFactory ?? throw new ArgumentNullException(nameof(timerFactory));

            SetFilterCommand = new RelayCommand(p =>
            {
                if (p is string type)
                    FilterType = type;
            });

            NewRoomCommand = new RelayCommand(_ =>
            {
                _editingRoomId = 0;
                EditorTitle = "Thêm phòng chiếu mới";
                FormRoomName = "";
                FormRoomType = "2D";
                FormNumRowsText = "9";
                FormSeatsPerRowText = "12";
                ClearEditorErrors();
                IsEditorOpen = true;
            });

            EditRoomCommand = new RelayCommand(p =>
            {
                if (p is Room room)
                {
                    _editingRoomId = room.RoomID;
                    EditorTitle = $"Chỉnh sửa - {room.RoomName}";
                    FormRoomName = room.RoomName;
                    FormRoomType = RoomTypeOptions.Contains(room.RoomType) ? room.RoomType : "2D";
                    FormNumRowsText = room.NumRows.ToString();
                    FormSeatsPerRowText = room.SeatsPerRow.ToString();
                    ClearEditorErrors();
                    IsEditorOpen = true;
                }
            });

            DeleteRoomCommand = new RelayCommand(p =>
            {
                if (p is Room room)
                {
                    RoomToDelete = room;
                    IsDeleteConfirmOpen = true;
                }
            });

            ConfirmDeleteCommand = new AsyncRelayCommand(_ => ConfirmDeleteAsync());
            CancelDeleteCommand = new RelayCommand(_ =>
            {
                IsDeleteConfirmOpen = false;
                RoomToDelete = null;
            });

            SaveRoomCommand = new AsyncRelayCommand(_ => SaveRoomAsync());
            CancelCommand = new RelayCommand(_ =>
            {
                IsEditorOpen = false;
                ClearEditorErrors();
            });

            ViewSeatMapCommand = new AsyncRelayCommand(p =>
                p is Room room ? OpenSeatMapModalAsync(room) : Task.CompletedTask);

            CloseSeatMapCommand = new RelayCommand(_ =>
            {
                _seatMapVersion++;
                IsSeatMapOpen = false;
            });
            ReloadCommand = new AsyncRelayCommand(_ => LoadRoomsAsync());
            DismissBannerCommand = new RelayCommand(_ => BannerMessage = "");

            _ = LoadRoomsAsync();
        }

        public void Activate()
        {
            _uiContext ??= SynchronizationContext.Current;
            _dataNotifier.BookingsChanged -= OnExternalDataChanged;
            _dataNotifier.RoomsChanged -= OnExternalDataChanged;
            _dataNotifier.BookingsChanged += OnExternalDataChanged;
            _dataNotifier.RoomsChanged += OnExternalDataChanged;

            if (_liveTimer == null)
            {
                _liveTimer = _timerFactory.Create(TimeSpan.FromSeconds(3));
                _liveTimer.Tick += async (_, _) => await RefreshLiveAsync();
            }

            _liveTimer.Start();
            _ = RefreshLiveAsync();
        }

        public void Deactivate()
        {
            _liveTimer?.Stop();
            _dataNotifier.BookingsChanged -= OnExternalDataChanged;
            _dataNotifier.RoomsChanged -= OnExternalDataChanged;
        }

        private void OnExternalDataChanged()
        {
            if (_uiContext != null)
                _uiContext.Post(async _ => await RefreshLiveAsync(), null);
            else
                _ = RefreshLiveAsync();
        }

        private async Task LoadRoomsAsync()
        {
            long version = ++_roomsLoadVersion;
            _isRefreshing = true;
            try
            {
                var loaded = await Task.Run(() => _roomService.GetAll());
                if (version != _roomsLoadVersion)
                    return;

                ApplyLatestRooms(loaded);
                if (IsMessageError)
                    BannerMessage = "";
            }
            catch (Exception ex)
            {
                if (version != _roomsLoadVersion)
                    return;

                _allRooms = new List<Room>();
                UpdateKpis();
                ApplyFilter();
                ShowBannerMessage("Không tải được danh sách phòng chiếu từ SQL Server: " + ex.Message, isError: true);
            }
            finally
            {
                if (version == _roomsLoadVersion)
                    _isRefreshing = false;
            }
        }

        private async Task SaveRoomAsync()
        {
            if (_isBusy) return;
            if (!ValidateForm(out int numRows, out int seatsPerRow)) return;

            var roomToSave = new Room
            {
                RoomID = _editingRoomId,
                RoomName = FormRoomName.Trim(),
                RoomType = FormRoomType,
                NumRows = numRows,
                SeatsPerRow = seatsPerRow
            };

            _isBusy = true;
            try
            {
                await Task.Run(() => _roomService.Save(roomToSave));
                IsEditorOpen = false;
                await LoadRoomsAsync();
                ShowBannerMessage(
                    _editingRoomId == 0
                        ? $"Đã thêm phòng chiếu \"{roomToSave.RoomName}\"."
                        : $"Đã cập nhật phòng chiếu \"{roomToSave.RoomName}\".",
                    isError: false);
            }
            catch (Exception ex)
            {
                EditorError = ex.Message;
            }
            finally
            {
                _isBusy = false;
            }
        }

        private async Task ConfirmDeleteAsync()
        {
            if (_isBusy || RoomToDelete == null) return;
            var target = RoomToDelete;

            _isBusy = true;
            try
            {
                await Task.Run(() => _roomService.Delete(target.RoomID));
                IsDeleteConfirmOpen = false;
                RoomToDelete = null;
                await LoadRoomsAsync();
                ShowBannerMessage($"Đã xóa phòng chiếu \"{target.RoomName}\".", isError: false);
            }
            catch (Exception ex)
            {
                IsDeleteConfirmOpen = false;
                RoomToDelete = null;
                ShowBannerMessage(ex.Message, isError: true);
            }
            finally
            {
                _isBusy = false;
            }
        }

        private async Task OpenSeatMapModalAsync(Room room)
        {
            long version = ++_seatMapVersion;
            try
            {
                SelectedRoom = room;
                var showtimes = await Task.Run(() => _roomService.GetTodayShowtimes(room.RoomID));
                if (version != _seatMapVersion || SelectedRoom?.RoomID != room.RoomID)
                    return;

                _suppressShowtimeReload = true;
                try
                {
                    RoomShowtimes.Clear();
                    foreach (var st in showtimes) RoomShowtimes.Add(st);
                    OnPropertyChanged(nameof(HasRoomShowtimes));
                    OnPropertyChanged(nameof(NoRoomShowtimes));

                    var defaultShow = showtimes.FirstOrDefault(s => s.ShowtimeID == room.ActiveShowtimeID)
                        ?? showtimes.FirstOrDefault(s => s.StatusTag == "Đang chiếu")
                        ?? showtimes.FirstOrDefault(s => s.StatusTag == "Sắp chiếu")
                        ?? showtimes.LastOrDefault();

                    SelectedRoomShowtime = defaultShow;
                }
                finally
                {
                    _suppressShowtimeReload = false;
                }

                await LoadSeatMapForRoomAsync(room, SelectedRoomShowtime?.ShowtimeID, version);
                if (version == _seatMapVersion && SelectedRoom?.RoomID == room.RoomID)
                    IsSeatMapOpen = true;
            }
            catch (Exception ex)
            {
                if (version == _seatMapVersion)
                    ShowBannerMessage("Không tải được sơ đồ ghế từ SQL Server: " + ex.Message, isError: true);
            }
        }

        private async Task LoadSeatMapForRoomAsync(Room room, int? showtimeId, long expectedVersion)
        {
            try
            {
                var (seats, soldIds) = await Task.Run(() => _roomService.GetSeatMap(room.RoomID, showtimeId));
                if (expectedVersion != _seatMapVersion || SelectedRoom?.RoomID != room.RoomID)
                    return;

                var rows = SeatMapBuilder.BuildSeatRows(seats, 0m, showtimeId.HasValue ? soldIds : null);
                SeatMapRows = new ObservableCollection<SeatRowItem>(rows);
                UpdateSeatMapSummary(rows, showtimeId.HasValue);
            }
            catch (Exception ex)
            {
                if (expectedVersion == _seatMapVersion)
                    ShowBannerMessage("Không tải được sơ đồ ghế: " + ex.Message, isError: true);
            }
        }

        private void UpdateSeatMapSummary(IEnumerable<SeatRowItem> rows, bool hasShowtime)
        {
            var allSeats = rows.SelectMany(r => r.Seats).Where(s => !s.IsAisle).ToList();
            int stdCount = allSeats.Where(s => s.Type == SeatType.Standard).Sum(s => s.SeatIDs.Count);
            int vipCount = allSeats.Where(s => s.Type == SeatType.Vip).Sum(s => s.SeatIDs.Count);
            int couplePairs = allSeats.Count(s => s.Type == SeatType.Couple);
            int total = stdCount + vipCount + couplePairs * 2;
            int sold = allSeats.Where(s => s.IsSold).Sum(s => s.SeatIDs.Count);
            int free = Math.Max(0, total - sold);

            if (total == 0)
            {
                SeatMapSummary = "Phòng chưa có dữ liệu ghế trong SQL Server.";
            }
            else if (hasShowtime)
            {
                SeatMapSummary = $"Đã bán: {sold}/{total} ghế · Còn trống: {free} ghế ({stdCount} Thường · {vipCount} VIP · {couplePairs} cặp Đôi)";
            }
            else
            {
                SeatMapSummary = $"{total} ghế ({stdCount} Thường · {vipCount} VIP · {couplePairs} cặp Đôi) · Hôm nay chưa có suất chiếu";
            }
        }

        public async Task RefreshLiveAsync()
        {
            if (_isRefreshing) return;
            _isRefreshing = true;
            long roomsVersion = ++_roomsLoadVersion;
            try
            {
                var latestRooms = await Task.Run(() => _roomService.GetAll());
                if (roomsVersion != _roomsLoadVersion)
                    return;

                ApplyLatestRooms(latestRooms);

                if (IsSeatMapOpen && SelectedRoom != null)
                {
                    int roomId = SelectedRoom.RoomID;
                    int? selectedShowId = SelectedRoomShowtime?.ShowtimeID;
                    long modalVersion = _seatMapVersion;

                    var (showtimes, chosenId, seats, soldIds) = await Task.Run(() =>
                    {
                        var stList = _roomService.GetTodayShowtimes(roomId);
                        var targetId = selectedShowId;
                        if (!targetId.HasValue || stList.All(s => s.ShowtimeID != targetId.Value))
                        {
                            targetId = (stList.FirstOrDefault(s => s.StatusTag == "Đang chiếu")
                                ?? stList.FirstOrDefault(s => s.StatusTag == "Sắp chiếu")
                                ?? stList.LastOrDefault())?.ShowtimeID;
                        }
                        var (physSeats, sold) = _roomService.GetSeatMap(roomId, targetId);
                        return (stList, targetId, physSeats, sold);
                    });

                    if (!IsSeatMapOpen || SelectedRoom?.RoomID != roomId || modalVersion != _seatMapVersion)
                        return;

                    ApplyLiveSeatMap(showtimes, chosenId, seats, soldIds);
                }
            }
            catch (Exception ex)
            {
                if (roomsVersion == _roomsLoadVersion)
                    ShowBannerMessage("Mất kết nối đồng bộ phòng chiếu với SQL Server: " + ex.Message, isError: true);
            }
            finally
            {
                if (roomsVersion == _roomsLoadVersion)
                    _isRefreshing = false;
            }
        }

        private void ApplyLatestRooms(List<Room> latestRooms)
        {
            bool sameSet = latestRooms.Count == _allRooms.Count &&
                           latestRooms.Select(r => r.RoomID).SequenceEqual(_allRooms.Select(r => r.RoomID));

            if (sameSet)
            {
                for (int i = 0; i < latestRooms.Count; i++)
                {
                    var src = latestRooms[i];
                    var dst = _allRooms[i];
                    dst.RoomName = src.RoomName;
                    dst.RoomType = src.RoomType;
                    dst.NumRows = src.NumRows;
                    dst.SeatsPerRow = src.SeatsPerRow;
                    dst.RoomStatus = src.RoomStatus;
                    dst.CurrentSchedule = src.CurrentSchedule;
                    dst.TodaySoldSeats = src.TodaySoldSeats;
                    dst.TodayShowtimeCount = src.TodayShowtimeCount;
                    dst.ActiveShowtimeID = src.ActiveShowtimeID;
                }
                UpdateKpis();
            }
            else
            {
                _allRooms = latestRooms;
                UpdateKpis();
                ApplyFilter();
            }
        }

        private void ApplyLiveSeatMap(List<RoomShowtimeInfo> showtimes, int? fetchedShowId, List<Seat> physSeats, HashSet<int> soldIds)
        {
            bool showtimesChanged = RoomShowtimes.Count != showtimes.Count ||
                RoomShowtimes.Zip(showtimes, (a, b) => a.ShowtimeID != b.ShowtimeID || a.DisplayText != b.DisplayText).Any(diff => diff);

            RoomShowtimeInfo? currentShow;
            if (showtimesChanged)
            {
                _suppressShowtimeReload = true;
                try
                {
                    RoomShowtimes.Clear();
                    foreach (var st in showtimes) RoomShowtimes.Add(st);
                    OnPropertyChanged(nameof(HasRoomShowtimes));
                    OnPropertyChanged(nameof(NoRoomShowtimes));

                    currentShow = showtimes.FirstOrDefault(s => s.ShowtimeID == fetchedShowId);
                    SelectedRoomShowtime = currentShow;
                }
                finally
                {
                    _suppressShowtimeReload = false;
                }
            }
            else
            {
                currentShow = RoomShowtimes.FirstOrDefault(s => s.ShowtimeID == fetchedShowId);
            }

            var currentSeatIds = SeatMapRows.SelectMany(r => r.Seats).Where(s => !s.IsAisle).SelectMany(s => s.SeatIDs).ToList();
            var latestSeatIds = physSeats.Select(s => s.SeatID).ToList();
            if (!currentSeatIds.SequenceEqual(latestSeatIds))
            {
                var rebuilt = SeatMapBuilder.BuildSeatRows(physSeats, 0m, currentShow != null ? soldIds : null);
                SeatMapRows = new ObservableCollection<SeatRowItem>(rebuilt);
            }
            else
            {
                foreach (var seat in SeatMapRows.SelectMany(r => r.Seats).Where(s => !s.IsAisle))
                {
                    seat.IsSold = currentShow != null && seat.SeatIDs.Any(soldIds.Contains);
                }
            }

            UpdateSeatMapSummary(SeatMapRows, currentShow != null);
        }

        private void ShowBannerMessage(string text, bool isError)
        {
            IsMessageError = isError;
            BannerMessage = text;
        }

        private void ClearEditorErrors()
        {
            HasNameError = false;
            NameError = "";
            HasDimensionError = false;
            DimensionError = "";
            EditorError = "";
        }

        private bool ValidateForm(out int numRows, out int seatsPerRow)
        {
            ClearEditorErrors();
            bool valid = true;
            numRows = 0;
            seatsPerRow = 0;

            string roomName = FormRoomName.Trim();
            if (string.IsNullOrWhiteSpace(roomName))
            {
                HasNameError = true;
                NameError = "Vui lòng nhập tên phòng chiếu.";
                valid = false;
            }
            else if (roomName.Length > 50)
            {
                HasNameError = true;
                NameError = "Tên phòng chiếu tối đa 50 ký tự.";
                valid = false;
            }

            if (!int.TryParse(FormNumRowsText?.Trim(), out numRows) || numRows < 1 || numRows > 25)
            {
                HasDimensionError = true;
                DimensionError = "Số hàng ghế phải là số nguyên từ 1 đến 25 hàng (A - Z, bỏ I).";
                valid = false;
            }
            else if (!int.TryParse(FormSeatsPerRowText?.Trim(), out seatsPerRow) || seatsPerRow < 1 || seatsPerRow > 50)
            {
                HasDimensionError = true;
                DimensionError = "Số ghế mỗi hàng phải là số nguyên từ 1 đến 50 ghế.";
                valid = false;
            }

            return valid;
        }

        private void UpdateKpis()
        {
            TotalRoomsCount = _allRooms.Count;
            TotalSeatsCount = _allRooms.Sum(r => r.TotalSeats);
            ActiveRoomsCount = _allRooms.Count(r => r.RoomStatus == "Đang chiếu");
            ReadyRoomsCount = _allRooms.Count(r => r.RoomStatus == "Sẵn sàng");
            TotalTodaySoldCount = _allRooms.Sum(r => r.TodaySoldSeats);

            OnPropertyChanged(nameof(CountAllText));
            OnPropertyChanged(nameof(Count2DText));
            OnPropertyChanged(nameof(Count3DText));
            OnPropertyChanged(nameof(CountIMAXText));
        }

        private void ApplyFilter()
        {
            var query = _allRooms.AsEnumerable();

            if (!string.IsNullOrWhiteSpace(SearchText))
            {
                string kw = SearchText.Trim().ToLowerInvariant();
                query = query.Where(r => (r.RoomName ?? "").ToLowerInvariant().Contains(kw) ||
                                         (r.RoomType ?? "").ToLowerInvariant().Contains(kw));
            }

            if (FilterType != "All")
            {
                query = query.Where(r => (r.RoomType ?? "").ToUpperInvariant().Contains(FilterType.ToUpperInvariant()));
            }

            FilteredRooms.Clear();
            foreach (var r in query)
            {
                FilteredRooms.Add(r);
            }
        }
    }
}
