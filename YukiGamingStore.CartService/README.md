# YukiGamingStore.CartService

CartService cơ bản của Yuki Gaming Store. Giai đoạn này WebMvc vẫn giữ giỏ trong Session để không ảnh hưởng Checkout; CartService chịu trách nhiệm nghiệp vụ giỏ hàng, tính tổng và kiểm tra coupon.

## Chạy local

```powershell
dotnet run --project ..\YukiGamingStore.CartService
```

- Swagger UI: `http://localhost:5200/swagger`
- Health check: `http://localhost:5200/health`

## API

- `POST /api/cart/items`
- `PUT /api/cart/items/{itemId}`
- `POST /api/cart/items/{itemId}/remove`
- `POST /api/cart/totals`
- `POST /api/cart/coupon`

CartService gọi CatalogService để xác nhận sản phẩm. Việc chuyển persistence từ Session sang bảng `gio_hangs` sẽ thực hiện ở giai đoạn sau khi luồng API cơ bản đã ổn định.
