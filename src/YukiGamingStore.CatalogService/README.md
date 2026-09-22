# YukiGamingStore.CatalogService

Service catalog đầu tiên được tách khỏi ứng dụng MVC Yuki Gaming Store.

## Chạy local

```powershell
dotnet run --project ..\YukiGamingStore.CatalogService
```

- Swagger UI: `http://localhost:5180/swagger`
- Health check: `http://localhost:5180/health`

Service đang dùng database SQL Server `YukiGamingStore`, nhưng chỉ ánh xạ các bảng thuộc catalog qua `CatalogDbContext`.

## API hiện có

- `GET /api/catalog/products`
- `GET /api/catalog/products/{slug}`
- `GET /api/catalog/products-2nd`
- `GET /api/catalog/products-2nd/page`
- `GET /api/catalog/products-2nd/{slug}`
- `GET /api/catalog/categories`
- `GET /api/catalog/brands`

Các endpoint danh sách hỗ trợ tìm kiếm, lọc, sắp xếp và phân trang. Endpoint `products-2nd/page` trả kết quả lọc, thống kê danh mục và sản phẩm nổi bật trong một response, không bị giới hạn bởi số lượng sản phẩm 2ND. Mốc này chỉ đọc dữ liệu để giữ nguyên hoạt động của MVC hiện tại.
