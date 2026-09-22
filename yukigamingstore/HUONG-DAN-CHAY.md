# Hướng dẫn chạy YukiGamingStore (ASP.NET Core MVC + SQL Server)

## 1. Yêu cầu
- **Visual Studio 2022** (bản mới, có hỗ trợ **.NET 10**) — cài workload **"ASP.NET and web development"**.
  - Nếu Visual Studio báo không mở được do thiếu .NET 10 → cài **.NET 10 SDK**, hoặc báo mình để hạ về .NET 8.
- **SQL Server** (bản Developer/Express đều được) — máy bạn đã có sẵn instance `MSSQLSERVER`.

## 2. Mở project bằng Visual Studio (logo tím)
1. Vào thư mục `D:\Projects\doanmonhoc\doanmonhoc\yukigamingstore`.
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

### Khi mang sang máy khác (khôi phục DB từ thư mục `Database/`)
Chọn **một** trong hai cách:

**Cách A — Phục hồi từ file backup (khuyên dùng):**
1. Mở **SQL Server Management Studio (SSMS)** → chuột phải **Databases** → **Restore Database…**
2. Chọn **Device** → trỏ tới `Database\YukiGamingStore.bak` → OK.

**Cách B — Chạy script SQL:**
1. Mở SSMS, chạy `Database\01_schema.sql` (tạo bảng).
2. Chạy tiếp `Database\02_data.sql` (nạp dữ liệu).

> Nếu tên server SQL trên máy mới khác `localhost`, sửa lại dòng `ConnectionStrings:Default` trong `appsettings.json` cho khớp.

## 4. Tài khoản demo
| Vai trò | Email | Mật khẩu |
|---|---|---|
| Quản trị (Admin) | admin@skt.test | Admin@12345 |
| Khách hàng | khach@skt.test | User@12345 |

## 5. Tình trạng hiện tại
- ✅ WebMvc, EF Core và SQL Server đang hoạt động ổn định.
- ✅ CatalogService, CartService, OrderService, PaymentService và UserService đã có API riêng.
- ✅ ApiGateway dùng YARP chuyển tiếp các route `/api/catalog`, `/api/cart`, `/api/orders`, `/api/payments` và `/api/users`.
- ✅ WebMvc có fallback về database/session khi một service tạm ngừng.
