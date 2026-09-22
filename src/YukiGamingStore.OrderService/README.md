# YukiGamingStore.OrderService

OrderService cơ bản của Yuki Gaming Store. Service quản lý việc tạo đơn, chi tiết đơn, lịch sử đơn và hủy đơn. Sau khi tạo đơn, service gọi trực tiếp PaymentService để khởi tạo thanh toán `pending`; nếu PaymentService tạm ngừng, OrderService dùng bản ghi thanh toán fallback để không làm hỏng checkout.

## Chạy local

```powershell
dotnet run --project ..\YukiGamingStore.OrderService
```

- Swagger UI: `http://localhost:5210/swagger`
- Health check: `http://localhost:5210/health`

## API

- `POST /api/orders`
- `GET /api/orders/user/{userId}`
- `GET /api/orders/public/{orderCode}`
- `GET /api/orders/{orderCode}?userId=...`
- `POST /api/orders/{orderCode}/cancel?userId=...`

OrderService đang dùng `OrderDbContext` riêng trên database chung `YukiGamingStore`. WebMvc vẫn giữ luồng database cũ làm fallback.
