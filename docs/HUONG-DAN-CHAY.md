# Hướng dẫn chạy YukiGamingStore (ASP.NET Core MVC + SQL Server)

## 1. Yêu cầu
- **Visual Studio 2022** (bản mới, có hỗ trợ **.NET 10**) — cài workload **"ASP.NET and web development"**.
  - Nếu Visual Studio báo không mở được do thiếu .NET 10 → cài **.NET 10 SDK**, hoặc báo mình để hạ về .NET 8.
- **SQL Server** (bản Developer/Express đều được) — máy bạn đã có sẵn instance `MSSQLSERVER`.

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
Database **`YukiGamingStore`** đã được tạo sẵn trên SQL Server của bạn và **đã có đầy đủ dữ liệu** (40 sản phẩm, tài khoản demo, đơn hàng mẫu…). App đã trỏ sẵn vào đó qua chuỗi kết nối trong `appsettings.json`:

```
Server=localhost;Database=YukiGamingStore;Trusted_Connection=True;TrustServerCertificate=True
```

→ Nếu chạy trên **chính máy này** thì **không cần làm gì thêm**, mở VS bấm chạy là được.

### Khi mang sang máy khác (khôi phục DB từ thư mục `db/`)
Chọn **một** trong hai cách:

**Cách A — Phục hồi từ file backup (khuyên dùng):**
1. Mở **SQL Server Management Studio (SSMS)** → chuột phải **Databases** → **Restore Database…**
2. Chọn **Device** → trỏ tới `db\YukiGamingStore.bak` → OK.

**Cách B — Chạy script SQL:**
1. Mở SSMS, chạy `db\01_schema.sql` (tạo bảng).
2. Chạy tiếp `db\02_data.sql` (nạp dữ liệu).

### Đồng bộ schema sau khi khôi phục database

Backup và hai script gốc có thể thiếu bảng/cột được bổ sung trong code hiện tại.
Sau khi dựng database bằng một trong hai cách trên, chạy tại thư mục repository:

```powershell
pwsh -File .\scripts\Update-DatabaseSchema.ps1
```

Script dùng Windows Authentication và chạy các cập nhật SQL theo thứ tự phụ thuộc.
Nó bổ sung schema còn thiếu và hai nội dung popup mặc định; không chạy lại dữ liệu
mẫu, không cập nhật hạn coupon. Các cập nhật chạy trong cùng một transaction.
Có thể chạy lại trên database đã cập nhật.
Nếu dùng SQL Server khác: thêm `-Server "TEN_SERVER" -Database "YukiGamingStore"`.

Ví dụ lỗi khi chưa cập nhật: `Invalid object name 'popup_contents'` tại trang đăng
nhập hoặc `Invalid column name 'ngay_cap_nhat'` tại trang chi tiết sản phẩm.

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

## 6. Tình trạng hiện tại
- ✅ WebMvc, EF Core và SQL Server đang hoạt động ổn định.
- ✅ CatalogService, CartService, OrderService, PaymentService và UserService đã có API riêng.
- ✅ ApiGateway dùng YARP chuyển tiếp các route `/api/catalog`, `/api/cart`, `/api/orders`, `/api/payments` và `/api/users`.
- ✅ WebMvc có fallback về database/session khi một service tạm ngừng.
