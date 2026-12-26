# Hướng dẫn chạy YukiGamingStore (ASP.NET Core MVC + SQL Server)

## 1. Yêu cầu
- **Visual Studio 2022** (bản mới, có hỗ trợ **.NET 10**) — cài workload **"ASP.NET and web development"**.
  - Nếu Visual Studio báo không mở được do thiếu .NET 10 → cài **.NET 10 SDK**, hoặc báo mình để hạ về .NET 8.
- **SQL Server 2019 trở lên** (bản Developer/Express đều được). File `db/YukiGamingStore.bak` được tạo từ SQL Server 2019 nên SQL Server 2017 trở về trước không khôi phục được.
- **SQL Server Management Studio (SSMS)** để khôi phục database.
- **`sqlcmd`** (công cụ dòng lệnh của SQL Server) — script `Update-DatabaseSchema.ps1` cần nó. Kiểm tra bằng lệnh `sqlcmd -?`; nếu báo không tìm thấy, cài *Microsoft Command Line Utilities for SQL Server* rồi mở lại PowerShell.
- Chứng chỉ HTTPS phát triển của .NET: chạy một lần `dotnet dev-certs https --trust` (WebMvc chạy ở `https://localhost:7268`).
- PowerShell: dùng Windows PowerShell có sẵn (`powershell`) hoặc PowerShell 7 (`pwsh`) đều được.

## 2. Mở project bằng Visual Studio (logo tím)
1. Vào thư mục gốc của repository (nơi chứa `YukiGamingStore.sln`).
2. Nhấp đúp file **`YukiGamingStore.sln`** → Visual Studio mở solution.
3. Đợi VS khôi phục (Restore) các gói NuGet (góc dưới phải báo "Ready").
4. Trên thanh chạy, chọn profile dùng chung **`Yuki Full Microservices`**.
5. Nhấn **F5** (chạy kèm gỡ lỗi) hoặc **Ctrl+F5** (chạy nhanh). Visual Studio sẽ khởi động CatalogService, CartService, PaymentService, OrderService, UserService, ApiGateway và WebMvc theo đúng thứ tự.

> Profile dùng chung được lưu trong `YukiGamingStore.slnLaunch`. Tính năng multi-project launch có trên Visual Studio 2022 17.11 trở lên. Nếu chưa thấy profile, vào **Tools → Options → Preview Features** và bật **Enable Multi Launch Profiles**, sau đó mở lại solution.

### Các cổng chạy cố định
| Thành phần | Địa chỉ |
|---|---|
| WebMvc | `https://localhost:7268` |
| ApiGateway | `http://localhost:5190` |
| CatalogService | `http://localhost:5180/swagger` |
| CartService | `http://localhost:5200/swagger` |
| OrderService | `http://localhost:5210/swagger` |
| PaymentService | `http://localhost:5220/swagger` |
| UserService | `http://localhost:5230/swagger` |

## 3. Cơ sở dữ liệu
App dùng database **`YukiGamingStore`** (40 sản phẩm mới, 10 sản phẩm 2ND, tài khoản demo, đơn hàng mẫu…) qua chuỗi kết nối trong `appsettings.json`:

```
Server=localhost;Database=YukiGamingStore;Trusted_Connection=True;TrustServerCertificate=True
```

→ Máy **đã có sẵn** database này và đã chạy bước "Đồng bộ schema" bên dưới thì không cần làm gì thêm.
Máy mới clone từ GitHub phải làm đủ 2 bước: **dựng database** (cách A hoặc B) rồi **đồng bộ schema**.

### Bước 1 — Dựng database từ thư mục `db/`
Chọn **một** trong hai cách:

**Cách A — Phục hồi từ file backup (khuyên dùng):**
1. Mở **SSMS**, kết nối tới SQL Server → chuột phải **Databases** → **Restore Database…**
2. Ở mục *Source* chọn **Device** → bấm **…** → **Add** → trỏ tới `db\YukiGamingStore.bak` → OK.
3. Kiểm tra ô *Destination → Database* là `YukiGamingStore`.
4. Mở trang **Files**, tick **Relocate all files to folder**. Bắt buộc khi máy dùng SQL Server 2022 hoặc instance có tên khác `MSSQLSERVER`, vì file backup lưu đường dẫn cũ `...\MSSQL15.MSSQLSERVER\MSSQL\DATA\`.
5. Bấm **OK** và chờ báo khôi phục thành công.

**Cách B — Chạy script SQL:**
1. Trong SSMS, chuột phải **Databases** → **New Database…**, đặt tên đúng **`YukiGamingStore`** → OK.
   (`01_schema.sql` không tự tạo database; `02_data.sql` dùng `USE [YukiGamingStore]` nên tên phải khớp.)
2. Mở `db\01_schema.sql`, chọn database `YukiGamingStore` ở ô chọn database trên thanh công cụ, bấm **Execute**.
3. Mở `db\02_data.sql`, bấm **Execute**.

### Bước 2 — Đồng bộ schema (bắt buộc sau bước 1)

File backup (06/2026) và hai script gốc chưa có các bảng/cột được bổ sung sau này.
Tại thư mục repository, chạy:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\Update-DatabaseSchema.ps1
```

(Máy có PowerShell 7 có thể dùng `pwsh -File .\scripts\Update-DatabaseSchema.ps1`.)
Nếu SQL Server không phải `localhost`: thêm `-Server "TEN_SERVER" -Database "YukiGamingStore"`.

Script làm gì:
- Dùng Windows Authentication, chạy lần lượt `db\03_...sql` đến `db\24_...sql` (bỏ qua `13_refresh_coupon_dates.sql`).
- Tất cả chạy trong **một transaction**: lỗi ở bất kỳ file nào thì không có thay đổi nào được lưu.
- **Chạy lại nhiều lần vẫn an toàn**: mỗi lệnh đều kiểm tra bảng/cột đã có chưa.
- Thêm các bảng, cột, index còn thiếu, ví dụ:
  - `nha_phan_phois`: `logo`, `website`, `hien_trang_chu`, `thu_tu` (file 17);
  - bảng `phieu_nhaps`, `chi_tiet_phieu_nhaps` (file 18);
  - `tai_khoans`: `so_lan_dang_nhap_sai`, `khoa_dang_nhap_den` (file 19);
  - `don_hangs.ma_don_hang`: đổi từ `nvarchar(max)` sang `nvarchar(50)` và thêm unique index `UX_don_hangs_ma_don_hang`
    để database không nhận 2 đơn trùng mã (file 22). Nếu database đang có mã đơn trùng nhau hoặc dài hơn 50 ký tự,
    file này dừng và báo lỗi (cả lần chạy được hủy, không có gì bị đổi); cần xử lý các đơn đó rồi chạy lại.
  - `don_hangs`: `don_vi_van_chuyen`, `ma_van_don` cho hãng vận chuyển và mã vận đơn (file 23);
  - `chi_tiet_phieu_nhaps`: `mau_sac` để nhập kho theo màu (file 24).
- **Có cập nhật dữ liệu**, không chỉ schema:
  - thêm 2 nội dung popup mặc định nếu chưa có (file 12);
  - thêm logo và các nhà phân phối hiển thị trang chủ nếu chưa có nhà phân phối nào có logo (file 17);
  - chuẩn hóa tên, giá, mô tả, thương hiệu của 40 sản phẩm mới và 10 sản phẩm 2ND, xóa vài thương hiệu không có thật không còn sản phẩm nào dùng, thêm thông số kỹ thuật cho sản phẩm chưa có (file 20, 21).
  Nếu admin đã sửa tay tên/giá/mô tả của các sản phẩm này, chạy lại script sẽ đưa chúng về dữ liệu chuẩn. Tồn kho, đơn hàng, tài khoản và hạn coupon không bị thay đổi.

Ví dụ lỗi khi chưa chạy bước 2: `Invalid object name 'popup_contents'` tại trang đăng nhập,
`Invalid column name 'hien_trang_chu'` / `'logo'` / `'thu_tu'` / `'website'` tại trang chủ,
`Invalid column name 'khoa_dang_nhap_den'` / `'so_lan_dang_nhap_sai'` khi đăng nhập.

Nên backup database trước khi chạy script trên database đang dùng, ví dụ trong SSMS:
chuột phải database → **Tasks → Back Up…**, hoặc bằng lệnh (file lưu vào thư mục Backup mặc định của SQL Server):

```powershell
sqlcmd -S localhost -E -C -Q "BACKUP DATABASE [YukiGamingStore] TO DISK = N'YukiGamingStore_truoc-cap-nhat.bak' WITH COPY_ONLY, INIT, CHECKSUM"
```

### Bước 3 — Kiến trúc 6 database (nhánh Database per Service)

Trên nhánh này, `appsettings.json` của từng project trỏ tới database riêng, không dùng `YukiGamingStore`:

| Project | Database |
|---|---|
| WebMvc | `YukiGamingStore_Thu` (không có synonym; sản phẩm và đơn hàng đọc qua API) |
| CartService | `YukiGamingStore_Cart` |
| PaymentService | `YukiGamingStore_Payment` |
| UserService | `YukiGamingStore_User` |
| CatalogService | `YukiGamingStore_Catalog` |
| OrderService | `YukiGamingStore_Order` |

Sau bước 1 (đã có `YukiGamingStore`), chạy:

```powershell
# Xem trạng thái 6 database, không thay đổi gì
powershell -ExecutionPolicy Bypass -File .\scripts\Update-DatabaseSchema.ps1 -SplitDatabases -CheckOnly
# Dựng/cập nhật (hỏi xác nhận trước khi ghi)
powershell -ExecutionPolicy Bypass -File .\scripts\Update-DatabaseSchema.ps1 -SplitDatabases
```

Script làm theo thứ tự:
1. Chưa có `YukiGamingStore_Thu` thì sao chép từ `YukiGamingStore` (BACKUP COPY_ONLY rồi RESTORE). `YukiGamingStore` không bị đổi.
2. Chạy schema `03..24` trên `YukiGamingStore_Thu` **trước khi tách**: các file 04, 15, 18, 19 sửa bảng `tai_khoans`... mà sau khi tách
   không còn nằm ở database này.
3. Chạy `db\25_tach_database_cart.sql` .. `db\30_bo_synonym_webmvc.sql`: tạo 5 database của service, chép bảng,
   xóa bảng đã chuyển khỏi `YukiGamingStore_Thu` (30 xóa synonym do bản cũ của 29 tạo). Mỗi bước kiểm tra bảng/database đã có nên chạy lại vẫn an toàn.
   Trước khi xóa, script so từng dòng với bản đã chép; còn dòng thiếu hoặc khác thì dừng, không xóa gì.
4. Chạy `db\31_rang_buoc_du_lieu.sql`, `db\32_don_huy_cho_hoan_tat.sql` và `db\33_don_hang_dang_tao.sql` trên từng database: chặn dữ liệu
   trùng/sai, thêm cờ và bảng sổ tạm để hệ thống tự làm nốt việc còn dở của đơn.
5. Kiểm tra mỗi bảng chính nằm đúng database của service sở hữu.

Lưu ý tránh lệch schema:
- Đừng chạy `Update-DatabaseSchema.ps1` (không có `-SplitDatabases`) vào `YukiGamingStore_Thu` đã tách: script dừng và báo lỗi.
- Chỉ dựng `YukiGamingStore` mà không chạy `-SplitDatabases` thì 5 service sẽ báo lỗi không mở được database riêng.
- Làm mới dữ liệu demo theo 2 database: `.\scripts\Refresh-DemoData.ps1` (đơn hàng ở `YukiGamingStore_Order`,
  mã giảm giá ở `YukiGamingStore_Cart`); kiến trúc cũ thì thêm `-Database YukiGamingStore`.

> Nếu tên server SQL trên máy mới khác `localhost`, không sửa cấu hình dùng chung.
> Hãy ghi đè connection string trong `appsettings.Development.local.json` (file này
> không commit) hoặc User Secrets. WebMvc dùng khóa `ConnectionStrings:Default`;
> các service lần lượt dùng `CatalogDatabase`, `CartDatabase`, `OrderDatabase`,
> `PaymentDatabase` và `UserDatabase`.

## 4. Tài khoản demo
| Vai trò | Email | Mật khẩu |
|---|---|---|
| Quản trị (Admin) | admin@skt.test | Admin@12345 |
| Khách hàng | khach@skt.test | User@12345 |

## 5. Bật đăng nhập Google / Facebook

Nút Google/Facebook ở trang đăng nhập chỉ hoạt động khi đã có khóa OAuth do chính chủ tài khoản tạo.
Chưa có khóa thì bấm nút sẽ báo "Đăng nhập bằng Google chưa được cấu hình." (đúng như thiết kế, không phải lỗi).

**Google** — https://console.cloud.google.com
1. Tạo project → *APIs & Services → OAuth consent screen* → chọn *External*, điền tên app; ở chế độ Testing thêm Gmail sẽ dùng thử vào *Test users*.
2. *Credentials → Create credentials → OAuth client ID → Web application*.
3. *Authorized redirect URIs*: `https://localhost:7268/dang-nhap/google/callback` và `http://localhost:5227/dang-nhap/google/callback`.
4. Lấy **Client ID** và **Client Secret**.

**Facebook** — https://developers.facebook.com
1. *Create App* → mục đích *Authenticate and request data from users with Facebook Login*.
2. *App settings → Basic* → lấy **App ID** và **App Secret**.
3. *Facebook Login → Settings → Valid OAuth Redirect URIs*: `https://localhost:7268/dang-nhap/facebook/callback` (Facebook bắt buộc HTTPS → chạy profile https, cổng 7268).
4. Khi app ở chế độ Development, chỉ tài khoản được thêm vào mục *Roles* của app mới đăng nhập được.

Điền khóa vào `src/YukiGamingStore.WebMvc/appsettings.Development.local.json` (file này không commit), giữ nguyên mục `Gemini` đang có:

```json
{
  "Gemini": { "ApiKey": "..." },
  "Authentication": {
    "Google":   { "ClientId": "...", "ClientSecret": "..." },
    "Facebook": { "AppId": "...",    "AppSecret": "..." }
  }
}
```

Chạy lại app là nút hoạt động. Tài khoản mới tạo qua Google/Facebook chưa có mật khẩu; muốn đăng nhập bằng email thì dùng "Quên mật khẩu" để đặt mật khẩu qua OTP.

### Cổng thanh toán VNPAY Sandbox

1. Đăng ký tài khoản thử tại https://sandbox.vnpayment.vn/devreg/ → VNPAY gửi email có **TmnCode** và **HashSecret**.
2. Thêm vào `src/YukiGamingStore.WebMvc/appsettings.Development.local.json` (không commit): `"VnPay": { "TmnCode": "...", "HashSecret": "..." }`, chạy lại WebMvc.
3. Đặt hàng chọn "Cổng thanh toán VNPAY", trên trang VNPAY chọn ngân hàng **NCB**, thẻ test `9704198526191432198`,
   chủ thẻ `NGUYEN VAN A`, ngày phát hành `07/15`, OTP `123456` (đối chiếu lại với email VNPAY gửi).

Chưa điền khóa thì đơn VNPAY vẫn tạo được nhưng trang báo "Cổng VNPAY Sandbox chưa được cấu hình", không lỗi.
Chạy trên máy (localhost) VNPAY chỉ đưa khách quay về được (ReturnUrl); IPN `/thanh-toan/vnpay/ipn` cần web có địa chỉ
công khai (Azure) và khai báo URL IPN trong trang quản trị merchant của VNPAY Sandbox.

## 6. Tình trạng hiện tại
- ✅ WebMvc, EF Core và SQL Server đang hoạt động ổn định.
- ✅ CatalogService, CartService, OrderService, PaymentService và UserService đã có API riêng.
- ✅ ApiGateway dùng YARP chuyển tiếp các route `/api/catalog`, `/api/cart`, `/api/orders`, `/api/payments` và `/api/users`.
- ✅ Mỗi service có database riêng; service tạm ngừng thì trang liên quan báo lỗi gọn (503 hoặc thông báo thử lại), giỏ hàng vẫn được giữ.
- ✅ 360 test tự động (`dotnet test YukiGamingStore.sln`) đều đạt.
