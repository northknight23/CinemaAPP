# Sơ đồ kiến trúc & workflow – UIT Cinema (CinemaAPP)

**Nguồn:** mã nguồn repo (`App.xaml.cs`, `ViewModels/`, `Services/`, `Data/Db.cs`, `Helpers/`, `Database/CinemaDB.sql`) và [BanVeSQL.md](BanVeSQL.md).
**Công nghệ:** WPF .NET 10 · MVVM · ADO.NET (`Microsoft.Data.SqlClient`) · SQL Server · BCrypt.

---

## 1. Kiến trúc tổng thể (các tầng)

> Bản vẽ: [SoDoKienTruc-TongThe.html](SoDoKienTruc-TongThe.html)

```mermaid
flowchart TD
    subgraph V["View – Views/*.xaml"]
        LW["LoginWindow"]
        MW["MainWindow – khung app + menu"]
        PV["Các màn con<br/>Dashboard, SeatMap, MyShift,<br/>Transactions, Movie/Room/Showtime,<br/>Customer, Account, Revenue"]
    end

    subgraph VM["ViewModel – ViewModels/"]
        LVM["LoginViewModel"]
        MVM["MainViewModel<br/>điều hướng + phân quyền"]
        PVM["ViewModel từng màn"]
    end

    subgraph S["Service – Services/"]
        SV["Account · Booking · Customer · Movie<br/>Room · Showtime · Shift · Revenue<br/>+ TicketRewards"]
    end

    subgraph H["Helpers – dùng chung"]
        SES["AppSession / ISessionService"]
        NOTI["IDataChangeNotifier<br/>RoomsChanged · BookingsChanged"]
        HASH["PasswordHasher – BCrypt"]
    end

    ROOT["App.xaml.cs<br/>composition root"]
    DB["Data/Db.cs<br/>chuỗi kết nối – CINEMADB_CONN"]
    SQL[("SQL Server<br/>CINEMADB")]

    LW -- "DataContext" --> LVM
    MW -- "DataContext" --> MVM
    PV -- "DataContext" --> PVM
    ROOT -. "tạo MainViewModel<br/>+ factory màn con" .-> MVM
    MVM -- "CurrentPage" --> PVM
    LVM -->|IAccountService| SV
    PVM -->|Interface dịch vụ| SV
    LVM --> SES
    PVM --> SES
    PVM <-.->|"đăng ký / phát sự kiện"| NOTI
    SV --> HASH
    SV --> DB --> SQL
```

### Chú giải
- **Khởi tạo dịch vụ** – `App.xaml.cs` tạo các dịch vụ dùng chung. `CreatePageViewModel(pageId, isAdmin)` truyền chúng qua interface vào constructor của từng ViewModel.
- **AppSession** – giữ `CurrentUser` sau khi đăng nhập; `IsAdmin` quyết định menu.
- **IDataChangeNotifier** – thay event tĩnh: bán vé/hủy đơn → `BookingsChanged`; sửa phòng → `RoomsChanged`, các màn đang mở tự làm mới.
- **Db.cs** – nơi duy nhất chứa chuỗi kết nối; mỗi hàm service tự `Db.Open()` (ADO.NET thuần, không ORM).

### ViewModel dùng Service nào

| ViewModel | Service / Helper |
|---|---|
| `LoginViewModel` | IAccountService, ITimerFactory, IWindowService, ISessionService, RememberedLogin |
| `DashboardViewModel` (Admin) | IShowtimeService, IBookingService, IRevenueService, ISessionService, ITimerFactory |
| `StaffDashboardViewModel` | IShowtimeService, IBookingService, ICustomerService, IShiftService, ISessionService, ITimerFactory |
| `SeatMapViewModel` (Bán vé) | IBookingService, ICustomerService, IShiftService, ISessionService, IDataChangeNotifier, ITimerFactory, TicketRewards |
| `MyShiftViewModel` | IBookingService, IShiftService, ISessionService |
| `TransactionsViewModel` | IBookingService, IShiftService, ISessionService |
| `CustomerManagementViewModel` | ICustomerService, ISessionService |
| `MovieManagementViewModel` | IMovieService, IDialogService |
| `RoomManagementViewModel` | IRoomService, IDataChangeNotifier, ITimerFactory |
| `ShowtimeManagementViewModel` | IShowtimeService, IMovieService |
| `AccountManagementViewModel` | IAccountService, ISessionService |
| `RevenueViewModel` | IRevenueService |

---

## 2. Workflow tổng của app (đăng nhập → điều hướng → đăng xuất)

> Bản vẽ: [SoDoWorkflowTong.html](SoDoWorkflowTong.html)

```mermaid
flowchart TD
    A(["Mở app"]) --> B["LoginWindow<br/>kiểm tra kết nối CSDL ở luồng nền"]
    B --> C["Nhập tên + mật khẩu<br/>bấm Đăng nhập"]
    C --> D{"AccountService.Login<br/>BCrypt verify"}
    D -- "lỗi kết nối" --> E["Báo không kết nối được CSDL"] --> C
    D -- "sai" --> F["Xóa mật khẩu, báo sai"] --> C
    D -- "IsActive = false" --> G["Báo tài khoản đã bị khóa"] --> C
    D -- "OK" --> H["AppSession.CurrentUser = account<br/>lưu RememberedLogin nếu chọn"]
    H --> I["MainWindow → màn Tổng quan"]
    I --> J{"IsAdmin?"}
    J -- "Admin" --> K["Tổng quan · Giao dịch & Đối soát<br/>Phim · Phòng · Lịch chiếu<br/>Khách hàng · Tài khoản · Doanh thu"]
    J -- "Staff" --> L["Ca làm của tôi · Bán vé & Chọn ghế<br/>Hóa đơn & Chốt ca · Khách hàng"]
    K --> M["Đăng xuất → hộp xác nhận"]
    L --> M
    M --> N["Shutdown: dừng timer, Deactivate màn<br/>AppSession.Logout"] --> B
```

### Điểm cần chú ý
- `MainViewModel.NavigateTo` **chặn theo vai trò**: Staff mở trang Admin hoặc Admin mở `Tickets`/`MyShift` đều bị đẩy về `Overview`.
- Màn **Bán vé** được cache trong `cachedPages` → nhân viên chuyển tab rồi quay lại vẫn giữ đơn đang làm dở. Các màn khác tạo mới mỗi lần mở.
- Bấm lại đúng tab đang mở thì không làm mới (tránh mất dữ liệu đang nhập).

---

## 3. Workflow bán vé tại quầy (Staff)

> Bản vẽ: [SoDoBanVe.html](SoDoBanVe.html) – tách 2 sơ đồ: ① chọn suất & ghế, ② thanh toán & ghi đơn

```mermaid
sequenceDiagram
    actor NV as Nhân viên
    participant VM as SeatMapViewModel
    participant BS as BookingService
    participant CS as CustomerService
    participant DB as SQL Server

    NV->>VM: Mở "Bán vé & Chọn ghế"
    VM->>BS: GetTodayShowtimes()
    BS->>DB: SHOWTIME ⨝ MOVIE ⨝ ROOM (hôm nay)
    NV->>VM: Chọn suất
    VM->>BS: GetSeats(roomId) + GetSoldSeatIds(showtimeId)
    NV->>VM: Chọn / bỏ ghế
    opt Khách thành viên
        NV->>VM: Nhập SĐT
        VM->>CS: FindByPhone → tên, điểm
    end
    NV->>VM: Chọn Tiền mặt / Chuyển khoản / Thẻ, bấm THANH TOÁN
    VM->>BS: CreateBooking(...)
    BS->>DB: BEGIN TRAN
    Note over BS,DB: Kiểm tra tài khoản Staff, ca và thời gian mở bán,<br/>phim, giờ, định dạng, âm thanh, ghế, giá, điểm và tiền khách đưa
    BS->>DB: INSERT BOOKING → INSERT TICKET từng ghế
    BS->>DB: UPDATE CUSTOMER Points = Points − Used + Earned
    alt Thành công
        BS->>DB: COMMIT
        BS--)VM: NotifyBookingsChanged
        BS-->>VM: Booking
        VM-->>NV: Báo mã đơn, in vé, xóa đơn để bán tiếp
    else Trùng ghế (SqlException 2601/2627)
        BS->>DB: ROLLBACK
        VM-->>NV: "Có ghế vừa được bán ở quầy khác" → tải lại sơ đồ
    end
```

### Chú giải
- **TicketRewards** – tính điểm: ghế thường 5%, VIP 7%, đôi 10% trên tiền thực trả; 1.000đ = 1 điểm. Dùng điểm: 1 điểm = 1.000đ.
- **UQ ghế** – ràng buộc unique trên `TICKET` chống bán trùng giữa nhiều quầy; lỗi 2601/2627 được đổi thành thông báo thân thiện.

---

## 4. Workflow cuối ngày: hủy đơn – chốt ca – bàn giao

> Bản vẽ: [SoDoCuoiNgay.html](SoDoCuoiNgay.html)

```mermaid
flowchart LR
    subgraph ST["Staff – Hóa đơn & Chốt ca"]
        S1["Xem đơn đã bán trong ngày"]
        S2["Hủy đơn<br/>chỉ đơn của mình, hôm nay,<br/>trước giờ chiếu"]
        S3["Đếm tiền mặt, ghi chú<br/>SubmitShiftReport"]
    end

    subgraph AD["Admin – Giao dịch & Đối soát"]
        A1["Xem doanh số mọi nhân viên"]
        A2["Hủy đơn bất kỳ"]
        A3["Đếm lại tiền<br/>ConfirmHandover"]
    end

    DB1[("BOOKING / TICKET<br/>Status = Cancelled<br/>hoàn điểm khách")]
    DB2[("SHIFT_HANDOVER")]
    LOCK["Ca đã chốt:<br/>không bán thêm, không hủy được"]

    S1 --> S2 --> DB1
    S1 --> S3 --> DB2
    DB2 --> LOCK
    A1 --> A2 --> DB1
    DB2 --> A1
    A1 --> A3 --> DB2
```

### Điểm cần chú ý
- Sau khi Staff gửi báo cáo ca (`SHIFT_HANDOVER` có dòng của ngày đó), `SeatMapViewModel.QueryIsShiftClosed()` khóa màn bán vé, và `CreateBooking` / `CancelBooking` cũng tự kiểm tra lại trong transaction.
- `ConfirmHandover` lưu số tiền hệ thống (`SystemCash`) cùng số tiền Admin đếm (`ConfirmedCash`). Hai màn chốt ca và đối soát giữ chênh lệch tại lúc bàn giao. Khi hoàn tiền, doanh thu và bảng phương thức thanh toán vẫn cập nhật theo các đơn còn hiệu lực. Ca cũ có `SystemCash` bằng NULL dùng số thực thu hiện tại.
- Admin không bị ràng buộc "đơn của mình / hôm nay / trước giờ chiếu" khi hủy đơn.

---

## 5. Quan hệ bảng CSDL (tham khảo)

> Bản vẽ: [SoDoCSDL.html](SoDoCSDL.html) – có thêm khóa chính / khóa ngoại lấy từ `Database/CinemaDB.sql`

```mermaid
erDiagram
    MOVIE ||--o{ SHOWTIME : "chiếu trong"
    ROOM ||--o{ SHOWTIME : "có"
    ROOM ||--o{ SEAT : "gồm"
    ACCOUNT ||--o{ BOOKING : "bán / hủy"
    CUSTOMER |o--o{ BOOKING : "mua"
    BOOKING ||--|{ TICKET : "gồm"
    SHOWTIME ||--o{ TICKET : "của suất"
    SEAT ||--o{ TICKET : "của ghế"
    ACCOUNT ||--o{ SHIFT_HANDOVER : "nộp / xác nhận"
```

> `TICKET` tham chiếu khóa ghép `(ShowtimeID, RoomID)` và `(SeatID, RoomID)` → CSDL bảo đảm ghế và suất thuộc cùng một phòng.
