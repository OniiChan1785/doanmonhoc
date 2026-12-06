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

Yêu cầu cài sẵn:

- .NET 10 SDK và Visual Studio 2022 (17.11 trở lên) có workload **ASP.NET and web development**.
- **SQL Server 2019 trở lên** (Developer/Express đều được): file `db/YukiGamingStore.bak`
  được tạo từ SQL Server 2019 nên không khôi phục được trên bản cũ hơn.
- SQL Server Management Studio (SSMS) và công cụ dòng lệnh `sqlcmd` (kiểm tra bằng `sqlcmd -?`).

Không sao chép thư mục `bin`, `obj` hoặc `.vs` giữa các máy. Các thư mục này chứa
artifact và đường dẫn tuyệt đối của máy đã build. Thực hiện lần lượt:

```powershell
# 1. Lấy mã nguồn và build
git clone <URL_REPOSITORY>
cd doanmonhoc
dotnet restore YukiGamingStore.sln
dotnet build YukiGamingStore.sln --no-restore

# 2. Tin cậy chứng chỉ HTTPS phát triển (WebMvc chạy ở https://localhost:7268)
dotnet dev-certs https --trust

# 3. Khôi phục db/YukiGamingStore.bak bằng SSMS (xem docs/HUONG-DAN-CHAY.md, mục 3)

# 4. Bổ sung bảng/cột mới mà file backup chưa có (bắt buộc, chạy lại nhiều lần vẫn an toàn)
powershell -ExecutionPolicy Bypass -File .\scripts\Update-DatabaseSchema.ps1

# 5. Mở YukiGamingStore.sln, chọn profile "Yuki Full Microservices", nhấn Ctrl+F5
# 6. Kiểm tra nhanh toàn hệ thống
powershell -ExecutionPolicy Bypass -File .\scripts\Test-Microservices.ps1
```

Nếu máy đã cài PowerShell 7 thì có thể dùng `pwsh -File ...` thay cho
`powershell -ExecutionPolicy Bypass -File ...`; cả hai script chạy được trên cả hai bản.
Bỏ qua bước 4 sẽ gặp lỗi kiểu `Invalid column name 'hien_trang_chu'` hoặc
`Invalid column name 'khoa_dang_nhap_den'`.

Các `appsettings.json` được commit chỉ chứa cấu hình localhost an toàn để chạy
development. Cấu hình riêng từng máy đặt trong `appsettings.Development.local.json`
hoặc User Secrets; các file local này không được đưa lên Git.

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
powershell -ExecutionPolicy Bypass -File .\scripts\Test-Microservices.ps1
```

Script chạy được trên Windows PowerShell 5.1 (có sẵn trên Windows) và PowerShell 7 (`pwsh`).

Script chỉ kiểm tra health, route Gateway, validation không hợp lệ và các trang đọc dữ liệu; không tạo tài khoản, đơn hàng hoặc thanh toán thật.

## Phạm vi service

- `CatalogService`: sản phẩm mới, sản phẩm 2ND, danh mục, thương hiệu và chi tiết sản phẩm.
- `CartService`: thao tác giỏ hàng, tính tổng và kiểm tra coupon; Session vẫn nằm tại WebMvc ở giai đoạn hiện tại.
- `OrderService`: tạo đơn, chi tiết, lịch sử, hủy đơn và cập nhật tồn kho.
- `PaymentService`: khởi tạo và cập nhật trạng thái thanh toán. Đơn chọn **Chuyển khoản tự động VietQR** được chuyển tới
  trang `/thanh-toan/qr/{mã đơn}`; trang tự hỏi trạng thái mỗi 2 giây và tự chuyển sang trang hoàn thành khi đơn đã trả.
  Thanh toán được ghi nhận qua webhook `POST /thanh-toan/webhook` (phải có chữ ký HMAC hoặc khóa SePay, khớp mã đơn và
  số tiền), sau đó đơn "Chờ xác nhận" tự sang "Đang chuẩn bị". Chưa điền tài khoản ngân hàng ở mục `VietQr` trong
  appsettings thì trang chạy **chế độ mô phỏng** (không có tiền thật) với nút giả lập webhook.
  Đơn chưa thanh toán thì admin chưa giao được và tự hủy sau 30 phút. Đơn MoMo cũ vẫn đọc được.
- `UserService`: đăng ký, đăng nhập, hồ sơ và đổi mật khẩu; WebMvc tiếp tục phát hành cookie.

Thông tin database, tài khoản demo và hướng dẫn khôi phục dữ liệu nằm trong `docs/HUONG-DAN-CHAY.md`.
