# Yuki Gaming Store

Đồ án ASP.NET Core MVC được phát triển theo lộ trình chuyển dần từ monolith sang Microservices. Giao diện MVC gốc được giữ nguyên; các nghiệp vụ lõi được tách từng giai đoạn và luôn có fallback để hệ thống chính tiếp tục hoạt động khi một service tạm ngừng.

## Kiến trúc hiện tại

```text
YukiGamingStore.WebMvc
        |
        v
YukiGamingStore.ApiGateway (YARP)
        |
        |-- CatalogService
        |-- CartService
        |-- OrderService ----> PaymentService
        |-- PaymentService
        `-- UserService
```

Các project đang dùng chung SQL Server `YukiGamingStore` trong giai đoạn chuyển đổi, nhưng mỗi service có `DbContext` riêng và chỉ ánh xạ dữ liệu thuộc nghiệp vụ của nó.

## Công nghệ

- ASP.NET Core MVC và Razor View trên .NET 10
- ASP.NET Core Web API
- Entity Framework Core 10 và SQL Server
- YARP Reverse Proxy
- Cookie Authentication và BCrypt
- Swagger/OpenAPI

## Cấu trúc thư mục

```text
YukiGamingStore.sln            # Solution ở thư mục gốc
YukiGamingStore.slnLaunch      # Profile chạy đồng thời (Yuki Full Microservices)
src/
  YukiGamingStore.WebMvc/        # Giao diện MVC + Razor + Admin
  YukiGamingStore.ApiGateway/    # YARP reverse proxy
  YukiGamingStore.CatalogService/
  YukiGamingStore.CartService/
  YukiGamingStore.OrderService/
  YukiGamingStore.PaymentService/
  YukiGamingStore.UserService/
db/                            # Script SQL và bản backup để dựng database
scripts/                       # Smoke test PowerShell
docs/                          # Tài liệu hướng dẫn chạy
```

## Chạy bằng Visual Studio

1. Mở `YukiGamingStore.sln` ở thư mục gốc.
2. Chọn profile `Yuki Full Microservices`.
3. Nhấn F5 hoặc Ctrl+F5.

Profile được lưu trong `YukiGamingStore.slnLaunch` và khởi động đủ WebMvc, ApiGateway cùng năm core service.

## Cài trên máy mới

Không sao chép thư mục `bin`, `obj` hoặc `.vs` giữa các máy. Các thư mục này chứa
artifact và đường dẫn tuyệt đối của máy đã build. Hãy clone repository rồi để .NET
tạo lại chúng:

```powershell
git clone <URL_REPOSITORY>
cd doanmonhoc
dotnet restore YukiGamingStore.sln --force
dotnet build YukiGamingStore.sln --no-restore
```

Yêu cầu cài sẵn .NET 10 SDK, Visual Studio 2022 có workload **ASP.NET and web
development**, SQL Server và SSMS. Các `appsettings.json` được commit chỉ chứa cấu
hình localhost an toàn để chạy development. Cấu hình riêng từng máy đặt trong
`appsettings.Development.local.json` hoặc User Secrets; các file local này không
được đưa lên Git.

Ví dụ cấu hình Gemini trên mỗi máy:

```powershell
dotnet user-secrets set "Gemini:ApiKey" "KEY_CUA_BAN" --project .\src\YukiGamingStore.WebMvc\YukiGamingStore.WebMvc.csproj
```

Không commit API key, OAuth secret, SMTP password hoặc connection string có mật
khẩu. Nếu SQL Server không dùng `localhost`, tạo
`src/YukiGamingStore.WebMvc/appsettings.Development.local.json` và các file local
tương ứng cho service cần đổi connection string.

## Cổng chạy

| Thành phần | Địa chỉ |
|---|---|
| WebMvc | `https://localhost:7268` |
| ApiGateway | `http://localhost:5190` |
| CatalogService | `http://localhost:5180/swagger` |
| CartService | `http://localhost:5200/swagger` |
| OrderService | `http://localhost:5210/swagger` |
| PaymentService | `http://localhost:5220/swagger` |
| UserService | `http://localhost:5230/swagger` |

Trạng thái tổng hợp của toàn bộ backend: `http://localhost:5190/health/services`.

## Smoke test

Sau khi chạy profile đầy đủ, mở PowerShell tại thư mục repository:

```powershell
pwsh -File .\scripts\Test-Microservices.ps1
```

Script chỉ kiểm tra health, route Gateway, validation không hợp lệ và các trang đọc dữ liệu; không tạo tài khoản, đơn hàng hoặc thanh toán thật.

## Phạm vi service

- `CatalogService`: sản phẩm mới, sản phẩm 2ND, danh mục, thương hiệu và chi tiết sản phẩm.
- `CartService`: thao tác giỏ hàng, tính tổng và kiểm tra coupon; Session vẫn nằm tại WebMvc ở giai đoạn hiện tại.
- `OrderService`: tạo đơn, chi tiết, lịch sử, hủy đơn và cập nhật tồn kho.
- `PaymentService`: khởi tạo và mô phỏng trạng thái thanh toán.
- `UserService`: đăng ký, đăng nhập, hồ sơ và đổi mật khẩu; WebMvc tiếp tục phát hành cookie.

Thông tin database, tài khoản demo và hướng dẫn khôi phục dữ liệu nằm trong `docs/HUONG-DAN-CHAY.md`.
