# Cơ sở dữ liệu YUKI Gaming Store

Tài liệu này dành cho người lần đầu mở dự án: đọc mục 1 là nắm được kiến trúc, đọc tiếp mục 3 là hiểu các điểm kỹ thuật chính.

## 1. Tổng quan nhanh (đọc trong 30 giây)

Hệ thống có 6 service. **Mỗi service giữ dữ liệu của riêng mình** và không được mở database của service khác. Cần dữ liệu của nhau thì hỏi qua API.

| Nơi chạy | Số database | Lý do |
|---|---|---|
| Máy cá nhân (Local) | 6 database, mỗi service một cái | Đúng mô hình Database per Service |
| Web thật (Azure SQL) | 1 database chung | Tiết kiệm chi phí. Mỗi service vẫn chỉ đọc và ghi bảng của mình |

```mermaid
flowchart LR
    Web["WebMvc<br/>giao diện web"] --> DbWeb[("YukiGamingStore_Thu")]
    Cat["CatalogService<br/>sản phẩm, tồn kho"] --> DbCat[("YukiGamingStore_Catalog")]
    Ord["OrderService<br/>đơn hàng"] --> DbOrd[("YukiGamingStore_Order")]
    Cart["CartService<br/>giỏ hàng, mã giảm giá"] --> DbCart[("YukiGamingStore_Cart")]
    Pay["PaymentService<br/>thanh toán"] --> DbPay[("YukiGamingStore_Payment")]
    User["UserService<br/>tài khoản"] --> DbUser[("YukiGamingStore_User")]

    DbWeb --> TWeb["banners, thong_baos, dia_chis,<br/>danh_gia_san_pham, wishlists,<br/>phieu_nhaps, yeu_cau_hoan_tra<br/>và 6 bảng khác"]
    DbCat --> TCat["san_phams, bien_the_san_pham,<br/>danh_mucs, thuong_hieu,<br/>san_pham_2nd, kho_theo_don<br/>và 2 bảng khác"]
    DbOrd --> TOrd["don_hangs,<br/>chi_tiet_don_hangs"]
    DbCart --> TCart["gio_hangs, gio_hang_items,<br/>ma_giam_gias,<br/>luot_dung_ma_giam_gias"]
    DbPay --> TPay["thanh_toans"]
    DbUser --> TUser["tai_khoans,<br/>password_reset_tokens"]
```

Tổng cộng 30 bảng nghiệp vụ, mỗi bảng chỉ nằm ở một database. `YukiGamingStore` (không có đuôi) là database gốc, chỉ dùng làm nguồn để sao chép khi dựng 6 database.

## 2. Bản đồ 32 file SQL

Số thứ tự trong tên file là thứ tự chạy. Không cần chạy tay từng file, xem lệnh ở mục 4.

### Nhóm 1 (01–02): khởi tạo
Tạo bảng gốc và nạp dữ liệu mẫu. File `YukiGamingStore.bak` là bản sao lưu dựng sẵn, dùng thay cho hai file này sẽ nhanh hơn.

### Nhóm 2 (03–24): bổ sung tính năng theo quá trình phát triển

| Mảng | File | Thêm được gì |
|---|---|---|
| Sản phẩm và nội dung trang | 03, 07–10, 12, 17, 20, 21 | Hàng 2ND, nhãn sản phẩm, vị trí banner, popup, logo nhà phân phối, chuẩn hóa thông tin sản phẩm |
| Tài khoản và bảo mật | 04, 06, 11, 19 | Quên mật khẩu bằng OTP, giới hạn số lần nhập sai, tạm khóa đăng nhập |
| Chăm sóc khách | 05, 14, 15, 16 | Phản hồi liên hệ, sửa đánh giá, yêu cầu hoàn trả, lịch sử điểm |
| Kho và đơn hàng | 18, 22, 23, 24 | Phiếu nhập, mã đơn không trùng, mã vận đơn, nhập kho theo màu |

File `13` là bản cũ để gia hạn mã giảm giá, chỉ giữ lại cho tương thích. Hãy dùng `scripts/Refresh-DemoData.ps1`.

### Nhóm 3 (25–30): tách 1 database thành 6 database
Lần lượt chuyển mã giảm giá, thanh toán, tài khoản, giỏ hàng, rồi sản phẩm và đơn hàng về database của service sở hữu. File `30` xóa các synonym (tên tắt trỏ sang database khác) mà bản cũ để lại, để WebMvc không còn đường đọc thẳng dữ liệu của service khác.

### Nhóm 4 (31–32): lớp bảo vệ dữ liệu
- `31`: 9 unique index chặn dữ liệu trùng, 8 CHECK constraint chặn giá trị sai như tồn kho âm, và 3 index thường để tra cứu nhanh hơn.
- `32`: cột `cho_hoan_tat_huy` để hệ thống tự làm nốt việc còn dở khi hủy đơn.

## 3. Bốn cơ chế kỹ thuật đáng chú ý

### 3.1. Chống âm kho khi nhiều người mua cùng lúc
- **Vấn đề:** kho còn 1 món, hai khách cùng bấm mua. Nếu code đọc tồn kho trước rồi mới trừ, cả hai đều thấy "còn 1" và đều mua được.
- **Cách giải quyết:** gộp việc kiểm tra và trừ kho vào một câu lệnh.

```sql
UPDATE san_phams SET so_luong_ton = so_luong_ton - @so_luong
WHERE id = @id AND so_luong_ton >= @so_luong;
```

SQL Server khóa dòng khi cập nhật nên người đến sau phải chờ, sau đó không còn thỏa điều kiện và nhận thông báo không đủ hàng. Đơn nhiều món chạy trong một transaction: thiếu một món thì không trừ món nào. CHECK constraint `so_luong_ton >= 0` là lớp chặn cuối.

### 3.2. Sổ chống trừ hoặc hoàn trùng
- **Vấn đề:** mạng chậm nên OrderService gọi lại lệnh trừ kho. Nếu lệnh đầu thực ra đã chạy thì kho bị trừ hai lần.
- **Cách giải quyết:** mỗi thao tác được ghi vào một cuốn sổ có unique index, trong cùng transaction với việc thay đổi số lượng. Gọi lại thì hệ thống thấy đã ghi và không làm lần nữa.

| Sổ | Không cho trùng theo | Dùng để |
|---|---|---|
| `kho_theo_don` | Mã đơn (hoặc mã phiếu nhập) + loại thao tác: `giu`, `tra`, `nhap`, `huy_nhap` | Mỗi đơn chỉ trừ kho một lần và trả kho một lần |
| `luot_dung_ma_giam_gias` | Mã đơn | Mỗi đơn chỉ giữ một lượt mã giảm giá, trả lượt cũng chỉ một lần |

### 3.3. Cờ `cho_hoan_tat_huy`: tự làm nốt khi service sập giữa chừng
- **Vấn đề:** hủy đơn phải báo cho 3 service: trả kho (Catalog), trả lượt mã (Cart), cập nhật thanh toán (Payment). Một service tắt đúng lúc đó thì đơn đã hủy mà hàng chưa về kho.
- **Cách giải quyết:** câu lệnh hủy đơn bật luôn cờ `cho_hoan_tat_huy = 1`. Cả 3 service xác nhận xong thì cờ mới tắt. OrderService kiểm tra mỗi phút, đơn nào còn cờ thì gọi lại. Nhờ cuốn sổ ở mục 3.2, gọi lại nhiều lần vẫn chỉ tính một lần.
- **Giới hạn:** cờ này chỉ dùng cho đơn **hủy**. Các bước trả lại khi tạo đơn thất bại hoặc khi duyệt hoàn tiền chưa có cơ chế gọi lại; nếu lỗi thì được ghi vào log để xử lý tay.

### 3.4. Lớp chặn trùng ở tầng database (`31_rang_buoc_du_lieu.sql`)
- **Vấn đề:** code kiểm tra "email này đã có chưa" rồi mới ghi. Hai yêu cầu đến cùng lúc đều thấy "chưa có" và cùng ghi được.
- **Cách giải quyết:** unique index khiến database chỉ nhận một trong hai, dù code có sơ hở. Áp dụng cho email, mã giảm giá, mã giao dịch, đường dẫn (slug) của sản phẩm, danh mục và thương hiệu, đánh giá, yêu thích, yêu cầu hoàn trả.
- **An toàn khi chạy:** gặp dữ liệu trùng hoặc sai sẵn có thì script dừng và báo lỗi, không tự xóa hay sửa dòng nào.

## 4. Cách chạy đúng trong 1 lệnh

Chạy tại thư mục gốc của repository. Máy cần có SQL Server và `sqlcmd`. Các script chạy lại nhiều lần vẫn an toàn.

### Local, 6 database (cách dùng chính)
Khôi phục `db/YukiGamingStore.bak` thành database `YukiGamingStore`, rồi chạy:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\Update-DatabaseSchema.ps1 -SplitDatabases
```

Script hỏi xác nhận trước khi ghi, sau đó tự sao chép, bổ sung bảng, tách database và thêm ràng buộc. Database gốc không bị thay đổi.

### Local, 1 database

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\Update-DatabaseSchema.ps1
```

Lệnh này chạy 03–24 (bỏ qua 13) và 31–32 trên `YukiGamingStore`. Cần lưu ý:
- Lệnh **ghi ngay, không hỏi xác nhận**, và đưa tên, giá, mô tả sản phẩm mẫu về dữ liệu chuẩn. Nên sao lưu trước.
- Kết quả **chưa đủ để chạy code hiện tại**: còn thiếu bảng `kho_theo_don`, `luot_dung_ma_giam_gias` và các cột mới của giỏ hàng. Phần này do script `07-mot-database-cho-6-service.sql` thêm vào (xem mục Azure).

### Làm mới dữ liệu demo

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\Refresh-DemoData.ps1
```

Đưa ngày của 9 đơn hàng mẫu về tuần gần nhất và gia hạn 4 mã giảm giá, để trang thống kê và phần giảm giá có dữ liệu khi trình bày. Có hỏi xác nhận trước khi ghi.

### Khi áp lên Azure SQL
Azure SQL không chạy được 25–30, vì các file này tạo database, sao lưu và truy vấn chéo giữa các database. Thứ tự đúng là:

1. Sao lưu database.
2. Chạy 03–24 (bỏ qua 13), nếu database chưa có.
3. Chạy `07-mot-database-cho-6-service.sql`, nếu chưa có. File này thay cho 25–30 và nằm trong bộ script triển khai Azure của nhóm, **không có trong repository**.
4. Chạy `31`, rồi `32`.
5. **Sau cùng** mới đưa code mới lên. Đưa code lên trước thì trang đơn hàng sẽ lỗi vì thiếu cột `cho_hoan_tat_huy`.

Khi dùng `sqlcmd`, thêm `-I` (bật `QUOTED_IDENTIFIER`) và `-f 65001` (đọc đúng tiếng Việt). Thiếu `-I` thì các lệnh ghi vào `tai_khoans`, `ma_giam_gias`, `thanh_toans` có thể bị từ chối.

## 5. Kiểm tra nhanh cho người chấm

Hai lệnh dưới đây **chỉ đọc**, không thay đổi gì.

**Lệnh 1: đã đủ 6 database và đã tách chưa?**

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\Update-DatabaseSchema.ps1 -SplitDatabases -CheckOnly
```

Đúng khi `YukiGamingStore_Thu` ghi `split` và 5 database còn lại ghi `exists`. Lệnh này chỉ xem database có hay chưa, không kiểm tra dữ liệu bên trong.

**Lệnh 2: dữ liệu có sạch không?**

```powershell
sqlcmd -S localhost -E -C -W -Q "SET NOCOUNT ON; SELECT 'Email trung' AS kiem_tra, COUNT(*) AS so_loi FROM (SELECT email FROM YukiGamingStore_User.dbo.tai_khoans WHERE deleted_at IS NULL GROUP BY email HAVING COUNT(*) > 1) a UNION ALL SELECT 'Ma don trung', COUNT(*) FROM (SELECT ma_don_hang FROM YukiGamingStore_Order.dbo.don_hangs GROUP BY ma_don_hang HAVING COUNT(*) > 1) b UNION ALL SELECT 'Ton kho hoac gia am', COUNT(*) FROM YukiGamingStore_Catalog.dbo.san_phams WHERE so_luong_ton < 0 OR gia_ban < 0 UNION ALL SELECT 'Don huy chua don xong', COUNT(*) FROM YukiGamingStore_Order.dbo.don_hangs WHERE cho_hoan_tat_huy = 1 UNION ALL SELECT 'Synonym con sot', COUNT(*) FROM YukiGamingStore_Thu.sys.synonyms"
```

Đúng khi cả 5 dòng đều là `0`. Riêng dòng `Don huy chua don xong` có thể khác 0 trong khoảng một đến hai phút ngay sau khi hủy đơn; chờ rồi chạy lại.
