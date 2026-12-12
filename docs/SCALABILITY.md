# Khả năng mở rộng (Scalability)

Tài liệu này chứng minh vế "cải thiện khả năng mở rộng theo kiến trúc Microservices" bằng số đo thật:
CatalogService chạy 2 instance sau ApiGateway (YARP), được chia tải và tự chuyển hướng khi một instance bị tắt.

## Kiến trúc hiện tại

- 5 service, mỗi service một database riêng (`YukiGamingStore_Catalog`, `_Order`, `_Cart`, `_Payment`, `_User`);
  WebMvc dùng `YukiGamingStore_Thu` và đọc sản phẩm/đơn hàng qua API (xem `DATABASE_PER_SERVICE.md`).
- 5 service không giữ trạng thái nghiệp vụ trong bộ nhớ: giỏ hàng ở CartService, kho giữ/trả theo đơn ghi bằng câu UPDATE
  có điều kiện và khóa duy nhất trong database. Vì vậy chạy thêm instance không làm sai kho hay trùng đơn.
- Tạo đơn là chuỗi nhiều service (giữ kho ở Catalog, giữ lượt mã ở Cart, ghi đơn ở Order); bước sau lỗi thì
  **bù trừ** bước trước (trả kho, trả lượt mã). Đây là bù trừ đồng bộ trong một request, chưa phải Saga đầy đủ
  có hàng đợi và trạng thái lưu lại.
- WebMvc gọi các service qua ApiGateway (YARP); một số service gọi thẳng nhau (xem Giới hạn).

## Chế độ 2 instance (Scale mode)

| Thành phần | Mặc định (Visual Studio, `Test-Microservices.ps1`) | Scale mode |
|---|---|---|
| CatalogService | 1 instance, cổng 5180 | 2 instance, cổng 5180 và 5181 |
| ApiGateway | `appsettings.json`: `catalog-cluster` có 1 địa chỉ | Chạy với `--ScaleMode=true`: nạp thêm `appsettings.Scale.json` |
| Chia tải | không cần | `LoadBalancingPolicy: RoundRobin` |
| Health check | không bật | Active: `GET /health` mỗi 5 giây, chờ tối đa 2 giây, lỗi 1 lần là loại; Passive: lỗi kết nối nhiều thì loại 10 giây |

- Mỗi response của CatalogService có header `X-Instance-Id` (mặc định `catalog-<cổng>`, đổi được bằng biến môi
  trường `INSTANCE_ID`). Gateway chuyển nguyên header này về, nên nhìn response là biết request vào instance nào.
- Không bật `--ScaleMode` thì Gateway chạy y như trước; `YukiGamingStore.slnLaunch` không đổi.

### Chạy tay

Mở 3 cửa sổ PowerShell ở thư mục gốc repo (tắt Visual Studio trước để trống các cổng):

```powershell
dotnet run --project src/YukiGamingStore.CatalogService -- --urls http://127.0.0.1:5180
```

```powershell
dotnet run --project src/YukiGamingStore.CatalogService -- --urls http://127.0.0.1:5181
```

```powershell
dotnet run --project src/YukiGamingStore.ApiGateway -- --ScaleMode=true
```

`http://127.0.0.1:5190/health/services` hiện cả `CatalogService` và `CatalogService2`. Gọi lặp
`/api/catalog/products` qua Gateway (kèm `X-Internal-Api-Key`) thấy `X-Instance-Id` xen kẽ 5180, 5181.

## Script đo tải: `scripts/Test-Scalability.ps1`

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\Test-Scalability.ps1 -Mode Compare
```

- Script tự build, tự bật CatalogService và ApiGateway rồi tự tắt đúng các tiến trình nó đã bật. Các cổng 5180, 5181,
  5190 phải trống; nếu đang bận script dừng và báo, không tắt tiến trình của người khác.
- Chỉ gửi `GET /api/catalog/products?page=1&pageSize=12` nên không ghi gì vào database.
- Trước khi đo, gọi thử vài lần để bỏ qua lần gọi đầu chậm sau khi khởi động.
- Tham số: `-Mode Single|Scaled|Compare`, `-Concurrency` (số luồng, mặc định 20), `-RequestsPerWorker` (mặc định 5),
  `-Rounds`, `-FailoverRequests` (mặc định 30), `-ReportPath <file.md>` để ghi bảng kết quả,
  `-UseRunning` để đo trên dịch vụ bạn tự bật (khi đó bỏ qua kịch bản tắt instance), `-NoBuild`.

| Kịch bản | Làm gì | Đạt khi |
|---|---|---|
| A. Chia tải | Bắn đồng thời `Concurrency x RequestsPerWorker` request qua Gateway | 100% HTTP 200; 2 instance nhận số request như nhau |
| B. Chịu lỗi | Tắt đột ngột 5181; gửi 10 request ngay; chờ 7 giây; gửi 30 request; bật lại 5181, gửi 20 request | Sau health check 100% vào `catalog-5180`, không lỗi; bật lại thì chia tải lại |
| C. So sánh | `-Mode Compare` chạy A với 1 instance rồi 2 instance | In bảng so sánh |

## Kết quả đo thật (12/12/2026, máy phát triển, Windows PowerShell 5.1)

Cấu hình mặc định (20 luồng x 5 request = 100 request):

| Chỉ số | 1 instance | 2 instance |
|---|---|---|
| Thành công | 100/100 | 100/100 |
| Thông lượng | 329,7 req/s | 511,4 req/s |
| Độ trễ trung bình / P95 / Max | 29,2 / 50,7 / 62,6 ms | 19,0 / 30,1 / 37,0 ms |
| Theo instance | catalog-5180 = 100 | catalog-5180 = 50, catalog-5181 = 50 |

Đo lớn hơn để số liệu ổn định (20 luồng x 50 request x 3 lượt = 3.000 request):

| Chỉ số | 1 instance | 2 instance |
|---|---|---|
| Thành công | 3.000/3.000 | 3.000/3.000 |
| Thông lượng | 535,2 req/s | 559,3 req/s |
| Độ trễ trung bình / P95 / Max | 33,3 / 70,3 / 110,3 ms | 31,2 / 59,9 / 158,2 ms |
| Theo instance | catalog-5180 = 3.000 | catalog-5180 = 1.500, catalog-5181 = 1.500 |

Chịu lỗi (giống nhau ở cả 2 lần chạy):

| Bước | Kết quả |
|---|---|
| B1: 10 request ngay sau khi tắt 5181 | 7 thành công (vào 5180), 3 lỗi HTTP 502 (mỗi lỗi mất khoảng 2 giây chờ kết nối tới 5181) |
| B2: 30 request sau 7 giây | 30/30 thành công, 100% vào `catalog-5180` |
| B3: 20 request sau khi bật lại 5181 | 20/20 thành công, 10 vào 5180, 10 vào 5181 |

**Đọc kết quả cho đúng:**
- Chia tải và chịu lỗi được chứng minh rõ: RoundRobin chia đúng 50/50; tắt một instance thì sau khoảng một chu kỳ
  health check (5 giây) không còn request nào lỗi; bật lại thì tự nhận lại tải.
- Thông lượng **không** tăng gấp đôi: với 3.000 request chỉ tăng khoảng 4%. Hai instance chạy trên cùng một máy, dùng
  chung CPU và cùng một SQL Server, nên giới hạn nằm ở máy và database chứ không ở số instance. Con số 330 -> 511 req/s
  của lần 100 request chủ yếu do đo quá ngắn (0,2–0,3 giây), không nên dùng làm kết luận về tốc độ.
  Muốn thấy thông lượng tăng thật phải đặt các instance trên máy (hoặc App Service instance) khác nhau.
- Trong vài giây đầu sau khi một instance chết, request được chia vào instance đó sẽ lỗi 502 vì YARP không tự gửi
  lại request.

## Giới hạn

- Chỉ lưu lượng **qua Gateway** (WebMvc -> Catalog) được chia tải. CartService và OrderService đang gọi thẳng
  CatalogService ở `http://127.0.0.1:5180` (`Services:CatalogService:BaseUrl`), nên khi 5180 tắt thì các lời gọi đó
  vẫn lỗi. Muốn chia tải cả phần này: trỏ `Services:CatalogService:BaseUrl` của 2 service đó sang Gateway.
- Mới chạy nhiều instance cho CatalogService. WebMvc lưu session (mã đơn đang thanh toán...) và cache trong bộ nhớ
  của tiến trình, nên muốn chạy nhiều WebMvc cần session dùng chung (Redis hoặc SQL Server) hoặc sticky session.
- Chưa có thử lại tự động (retry) cho request rơi vào instance vừa chết.
- Chưa đóng gói Docker: ngoài phạm vi đã thống nhất của đề tài; máy phát triển chưa cài Docker; các service đang
  kết nối SQL Server bằng tài khoản Windows (`Trusted_Connection`), không dùng được trong container Linux.
- Script đã chạy thử bằng Windows PowerShell 5.1; chưa chạy thử bằng PowerShell 7 (máy chưa cài `pwsh`).

## Hướng mở rộng tiếp

- **Outbox + hàng đợi tin nhắn** (RabbitMQ, Azure Service Bus): ghi sự kiện "đã đặt hàng", "đã thanh toán" cùng giao
  dịch database rồi gửi bất đồng bộ, thay cho các lời gọi HTTP đồng bộ và bù trừ trong một request. Khi scale nhiều
  node, đây là cách đạt nhất quán cuối cùng (eventual consistency) mà không mất sự kiện khi một service tắt giữa chừng.
- **Retry có giới hạn** ở Gateway hoặc HttpClient (Polly) cho các request GET an toàn để gửi lại.
- **Scale theo chiều ngang trên cloud**: App Service tăng số instance, hoặc container (Docker / Kubernetes) với
  health check và tự khởi động lại.
- **Cache phân tán** (Redis) cho danh sách sản phẩm nếu SQL Server trở thành điểm nghẽn.
