# YukiGamingStore.UserService

UserService cơ bản của Yuki Gaming Store. Service xử lý đăng ký, xác thực đăng nhập, đọc/cập nhật hồ sơ và đổi mật khẩu. WebMvc vẫn phát hành cookie authentication để giữ nguyên giao diện và phân quyền hiện tại.

## Chạy local

```powershell
dotnet run --project ..\YukiGamingStore.UserService
```

- Swagger UI: `http://localhost:5230/swagger`
- Health check: `http://localhost:5230/health`

## API

- `POST /api/users/login`
- `POST /api/users/register`
- `GET /api/users/{userId}`
- `PUT /api/users/{userId}/profile`
- `PUT /api/users/{userId}/password`

UserService dùng BCrypt và không trả password hash trong response. JWT chưa được thêm ở giai đoạn này; WebMvc giữ cookie và database fallback.
