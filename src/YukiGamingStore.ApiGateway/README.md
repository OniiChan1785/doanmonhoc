# YukiGamingStore.ApiGateway

API Gateway của Yuki Gaming Store, sử dụng YARP Reverse Proxy.

## Chạy local

```powershell
dotnet run --project ..\YukiGamingStore.ApiGateway
```

- Gateway: `http://localhost:5190`
- Health check: `http://localhost:5190/health`
- Toàn bộ service: `http://localhost:5190/health/services`
- Catalog route: `http://localhost:5190/api/catalog/*`
- Cart route: `http://localhost:5190/api/cart/*`
- Order route: `http://localhost:5190/api/orders/*`
- Payment route: `http://localhost:5190/api/payments/*`
- User route: `http://localhost:5190/api/users/*`

Gateway chuyển request catalog tới `CatalogService` tại `http://127.0.0.1:5180`, giỏ hàng tới `CartService` tại `http://127.0.0.1:5200`, đơn hàng tới `OrderService` tại `http://127.0.0.1:5210`, thanh toán tới `PaymentService` tại `http://127.0.0.1:5220` và tài khoản tới `UserService` tại `http://127.0.0.1:5230`.
