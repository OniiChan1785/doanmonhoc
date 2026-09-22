# YukiGamingStore.PaymentService

PaymentService mô phỏng của Yuki Gaming Store. Service quản lý bản ghi thanh toán và đồng bộ trạng thái thanh toán của đơn hàng, chưa kết nối cổng thanh toán thật.

OrderService gọi trực tiếp PaymentService tại `http://127.0.0.1:5220` khi tạo đơn. WebMvc và công cụ demo có thể truy cập các API thanh toán thông qua ApiGateway.

## Chạy local

```powershell
dotnet run --project ..\YukiGamingStore.PaymentService
```

- Swagger UI: `http://localhost:5220/swagger`
- Health check: `http://localhost:5220/health`

## API

- `POST /api/payments`
- `GET /api/payments/order/{orderId}`
- `PUT /api/payments/{paymentId}/status`

Các trạng thái mô phỏng gồm `pending`, `success`, `failed` và `refunded`. Khi trạng thái thay đổi, service cập nhật cột trạng thái thanh toán tương ứng trên đơn hàng.
