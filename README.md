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
- ClosedXML (xuất Excel), QuestPDF (hóa đơn PDF), MailKit (gửi email)
- Google Gemini API cho chatbot tư vấn
- xUnit + SQLite in-memory cho kiểm thử tự động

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
  Shared/                      # Quy tắc dùng chung, được link vào nhiều project
tests/
  YukiGamingStore.Tests/         # Kiểm thử tự động xUnit
db/                            # Script SQL và bản backup để dựng database
scripts/                       # Smoke test, đồng bộ schema, làm mới dữ liệu demo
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

# 4b. Nhánh Database per Service (6 database): sao chép YukiGamingStore rồi tách ra 6 database
#     (YukiGamingStore không bị đổi; xem docs/DATABASE_PER_SERVICE.md)
powershell -ExecutionPolicy Bypass -File .\scripts\Update-DatabaseSchema.ps1 -SplitDatabases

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

## Đo tải và khả năng mở rộng

Tắt Visual Studio (để trống cổng 5180, 5181, 5190) rồi chạy:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\Test-Scalability.ps1 -Mode Compare
```

Script tự bật CatalogService 1 rồi 2 instance sau ApiGateway (chia tải RoundRobin, health check), đo req/s và độ trễ,
tắt thử một instance để kiểm tra chịu lỗi, rồi tự tắt các tiến trình đã bật. Chi tiết và kết quả đo: `docs/SCALABILITY.md`.

## Kiểm thử tự động

```powershell
dotnet test YukiGamingStore.sln
```

Bộ test xUnit (306 test) chạy trên SQLite trong bộ nhớ, không cần SQL Server và không đụng database `YukiGamingStore`.
Test bao gồm giỏ hàng, giá theo màu, tồn kho (kể cả hai đơn tranh món cuối), tồn theo màu, VietQR/webhook, VNPAY (chữ ký, ReturnUrl, IPN),
bảo mật, xuất Excel và hóa đơn PDF.

## Phạm vi service

- `CatalogService`: sản phẩm mới, sản phẩm 2ND, danh mục, thương hiệu, chi tiết sản phẩm, giá và tồn theo màu.
- `CartService`: thao tác giỏ hàng, tính tổng và kiểm tra coupon; chặn vượt tồn của từng màu. Session vẫn nằm tại WebMvc ở giai đoạn hiện tại.
- `OrderService`: tạo đơn, chi tiết, lịch sử, hủy đơn và cập nhật tồn kho. Sản phẩm có từ 2 màu thì trừ và hoàn tồn riêng từng màu.
- `PaymentService`: khởi tạo và cập nhật trạng thái thanh toán. Đơn chọn **Chuyển khoản tự động VietQR** được chuyển tới
  trang `/thanh-toan/qr/{mã đơn}`; trang tự hỏi trạng thái mỗi 2 giây và tự chuyển sang trang hoàn thành khi đơn đã trả.
  Thanh toán được ghi nhận qua webhook `POST /thanh-toan/webhook` (phải có chữ ký HMAC hoặc khóa SePay, khớp mã đơn và
  số tiền), sau đó đơn "Chờ xác nhận" tự sang "Đang chuẩn bị". Chưa điền tài khoản ngân hàng ở mục `VietQr` trong
  appsettings thì trang chạy **chế độ mô phỏng** (không có tiền thật) với nút giả lập webhook.
  Đơn chưa thanh toán thì admin chưa giao được và tự hủy sau 30 phút. Đơn MoMo cũ vẫn đọc được.
  Đơn chọn **Cổng thanh toán VNPAY** được chuyển sang VNPAY Sandbox (`/thanh-toan/vnpay/{mã đơn}`); kết quả về qua
  ReturnUrl và IPN có chữ ký HMAC-SHA512, ghi nhận cùng đường với VietQR. Cấu hình: `docs/HUONG-DAN-CHAY.md`.
- `UserService`: đăng ký, đăng nhập, hồ sơ và đổi mật khẩu; WebMvc tiếp tục phát hành cookie.

## Chức năng chính trên WebMvc

- Khách hàng: xem và lọc sản phẩm, chọn màu (màu hết hàng bị khóa), giỏ hàng, thanh toán COD, VietQR hoặc VNPAY Sandbox,
  theo dõi đơn và mã vận đơn, tải hóa đơn PDF (`/don-hang/{mã}/hoa-don`), chatbot Gemini.
- Tài khoản: đăng ký có xác minh email bằng OTP, quên mật khẩu bằng OTP, khóa tạm khi sai mật khẩu 5 lần,
  đăng nhập Google/Facebook khi đã cấu hình khóa.
- Quản trị: vai trò `admin` và `staff` (nhân viên). Quản lý sản phẩm, tồn từng màu, nhập kho theo màu, đơn hàng,
  hãng vận chuyển và mã vận đơn (email báo khách), hóa đơn PDF.
- Xuất Excel: danh sách đơn hàng (theo bộ lọc trạng thái), doanh thu theo năm, tồn kho sản phẩm.

## Bản triển khai

Web được triển khai trên Microsoft Azure (Japan East): 7 web app trên một App Service Plan Linux B2 và Azure SQL
Database. Script triển khai nằm ngoài repository; bí mật đặt trong App Settings, không nằm trong code.

Thông tin database, tài khoản demo và hướng dẫn khôi phục dữ liệu nằm trong `docs/HUONG-DAN-CHAY.md`.
