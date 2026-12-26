# Database per Service — bản thử: cả 5 service có database riêng, WebMvc chỉ dùng API

Đã gộp vào `main`. Trên Azure, các service dùng chung 1 database vật lý để tiết kiệm chi phí (xem `db/README.md`).

## Trước và sau

| | Trước | Sau |
|---|---|---|
| Bảng `ma_giam_gias` | Nằm trong database chung `YukiGamingStore` | Nằm trong database riêng **`YukiGamingStore_Cart`** của CartService |
| OrderService | Đọc và ghi thẳng `ma_giam_gias` (kiểm tra mã, cộng lượt, trả lượt khi hủy) | Gọi API của CartService: `claim` / `release` |
| WebMvc (giỏ hàng, thanh toán, hủy đơn, admin) | Đọc và ghi thẳng `ma_giam_gias` | Gọi API qua ApiGateway: `api/cart/coupons/...` |
| Khóa ngoại `don_hangs -> ma_giam_gias` | Có | Bỏ (khác database). `don_hangs.ma_giam_gia_id` chỉ còn là số tham chiếu |

| Service | Database riêng | Bảng |
|---|---|---|
| CartService | `YukiGamingStore_Cart` | mã giảm giá, lượt dùng mã, giỏ hàng (phần 4) |
| PaymentService | `YukiGamingStore_Payment` | thanh toán (phần 2) |
| UserService | `YukiGamingStore_User` | tài khoản, mã OTP đặt lại mật khẩu (phần 3) |
| CatalogService | `YukiGamingStore_Catalog` | sản phẩm, màu, ảnh, thông số, danh mục, thương hiệu, hàng 2nd, sổ giữ/trả kho (phần 5) |
| OrderService | `YukiGamingStore_Order` | đơn hàng, chi tiết đơn (phần 5) |
| WebMvc | `YukiGamingStore_Thu` | phần còn lại: banner, popup, liên hệ, thông báo, địa chỉ, yêu thích, đánh giá, nhập kho, hoàn trả |

Các service không đọc/ghi database của nhau. WebMvc (trang khách, trang admin, VietQR) đọc/ghi sản phẩm và đơn hàng
qua API của CatalogService/OrderService; database của WebMvc không còn synonym nào trỏ sang database khác (xem phần 6).

## API mới của CartService (`api/cart/coupons`)

| Phương thức | Đường dẫn | Dùng cho |
|---|---|---|
| GET | `/api/cart/coupons`, `/api/cart/coupons/{id}` | Admin xem danh sách / mở trang sửa |
| POST, PUT | `/api/cart/coupons`, `/api/cart/coupons/{id}` | Admin thêm / sửa (kiểm tra hợp lệ ở CartService) |
| POST | `/api/cart/coupons/{id}/toggle` | Admin bật/tắt mã |
| POST | `/api/cart/coupons/check` | Kiểm tra mã ở giỏ hàng, trang thanh toán (không giữ lượt) |
| POST | `/api/cart/coupons/claim` | Giữ 1 lượt cho một mã đơn |
| POST | `/api/cart/coupons/release` | Trả lượt đã giữ |

Mọi API vẫn cần khóa nội bộ `X-Internal-Api-Key` như các service khác.

## Đặt hàng có mã: saga 2 bước

Trước đây "cộng lượt mã" và "tạo đơn, trừ kho" nằm chung một transaction của một database. Khi tách database,
không còn transaction chung, nên dùng saga:

1. OrderService gọi CartService **claim**: giữ 1 lượt, ghi một dòng vào `luot_dung_ma_giam_gias` theo mã đơn.
2. OrderService tạo đơn và trừ kho trong database của nó.
3. Bước 2 thất bại (hết hàng, deadlock, lỗi bất ngờ): OrderService gọi **release** để trả lượt (**bước bù trừ**).
4. Đơn bị hủy (khách hủy, admin hủy, tự hủy sau 30 phút chưa thanh toán): sau khi hủy xong thì gọi **release**.

Bảng `luot_dung_ma_giam_gias` có chỉ mục duy nhất theo `ma_don_hang`, nên gọi claim/release lặp lại
(bấm đặt 2 lần, mạng chập chờn) vẫn chỉ cộng/trừ 1 lần.

## Đã kiểm thử phần Cart (11/12/2026, trên máy, database thử)

- 261 test tự động đạt (sau khi tách thêm Payment: 263).
- API, 22/22 đạt:
  - đặt đơn có mã; gửi lại cùng mã đơn không cộng thêm lượt;
  - hết hàng sau khi đã giữ lượt thì lượt được trả lại;
  - hết lượt thì từ chối; còn 1 lượt mà 2 đơn đặt cùng lúc thì chỉ 1 đơn thành công;
  - hủy đơn thì trả lượt; trả lượt lần 2 không trừ thêm;
  - admin thêm/sửa mã, mã trùng bị từ chối.
- CartService tắt:
  - đơn có mã bị từ chối với thông báo rõ ràng, không tạo đơn, không trừ kho;
  - đơn không mã vẫn đặt được;
  - giỏ hàng và trang admin vẫn mở, có thông báo.
- Web, 14/14 đạt: khách áp mã → đặt hàng → hủy; admin thêm, sửa, tắt mã.
- Nhánh dự phòng (OrderService tắt, WebMvc tự ghi đơn): vẫn giữ và trả lượt qua API CartService.

## Phần 2: tách PaymentService

| | Trước | Sau |
|---|---|---|
| Bảng `thanh_toans` | Trong database chung | Trong database riêng **`YukiGamingStore_Payment`** |
| PaymentService | Đọc bảng đơn hàng để kiểm tra đơn, ghi `don_hangs.trang_thai_thanh_toan` | Chỉ đọc/ghi `thanh_toans`, không đụng bảng đơn hàng |
| OrderService (tạo đơn, hủy đơn) | Ghi thẳng `thanh_toans` khi PaymentService tắt, đổi trạng thái khi hủy | Chỉ gọi API PaymentService |
| WebMvc (VietQR, admin, hủy đơn, đặt hàng dự phòng) | Đọc/ghi thẳng `thanh_toans` | Gọi API qua ApiGateway |

**Chia việc:** "đơn đã trả tiền chưa" (`don_hangs.trang_thai_thanh_toan`) vẫn do phía đơn hàng quyết định, vì chỉ
phía đơn mới chặn được việc ghi nhận tiền cho đơn vừa bị hủy (cùng khóa dòng đơn). PaymentService giữ bản ghi
giao dịch: chờ / thành công / thất bại / đã hoàn tiền, mã giao dịch, thời điểm trả.

API mới của PaymentService (`api/payments`), ngoài các API cũ (tạo, xem theo đơn, đổi trạng thái):

| Phương thức | Đường dẫn | Dùng cho |
|---|---|---|
| GET | `/api/payments/transaction/{ma}` | Chặn một mã giao dịch ngân hàng bị dùng cho 2 đơn |
| POST | `/api/payments/order/{id}/cancel` | Đơn bị hủy: chờ → thất bại, đã thu → đã hoàn tiền |
| POST | `/api/payments/order/{id}/collected` | Đơn COD đã giao: ghi nhận đã thu tiền |
| POST | `/api/payments/order/{id}/refund` | Đơn được duyệt hoàn tiền |

**Ghi nhận thanh toán VietQR** (`QrPaymentProcessor`), không còn transaction chung nên làm theo thứ tự:

1. Hỏi PaymentService: có bản ghi chưa (thiếu thì tạo), mã giao dịch đã dùng cho đơn khác chưa; kiểm tra số tiền.
2. Phía đơn hàng quyết định bằng 1 câu UPDATE có điều kiện "đơn chưa hủy": ghi "đã thanh toán", chuyển sang "đang chuẩn bị".
3. Báo khách, admin; ghi bản ghi giao dịch "thành công" ở PaymentService.

PaymentService tắt ở bước 1 hoặc 3: trả HTTP 503 để ngân hàng gửi lại webhook; lần gửi lại làm nốt phần còn thiếu.

**Hủy, giao, hoàn tiền:** phía đơn hàng đổi trạng thái trong database của nó và commit, sau đó mới gọi PaymentService.

### Đã kiểm thử phần Payment (11/12/2026, database thử)

- 263 test tự động đạt. 9 test VietQR viết lại với PaymentService giả lập trong bộ nhớ, thêm 2 test mới:
  PaymentService tắt thì không ghi nhận (ngân hàng gửi lại sau); đơn thiếu bản ghi thanh toán thì tự tạo lại.
- Chạy thật cả hệ thống, 13/13 đạt:
  - đặt đơn COD → bản ghi ở `YukiGamingStore_Payment`; hủy → thất bại;
  - giả lập VietQR → đơn đã thanh toán, đang chuẩn bị, bản ghi thành công có mã giao dịch; giả lập lần 2 không ghi thêm;
  - hủy đơn đã trả → đơn "đã hoàn tiền", bản ghi chuyển hoàn tiền;
  - admin chuyển COD sang "đã giao" → đã thu; admin hoàn tiền → hoàn tiền; admin hủy đơn chưa trả → thất bại;
  - trang chi tiết đơn admin hiện bản ghi giao dịch lấy qua API;
  - thanh toán và hủy đơn **cùng lúc** 10 lần: dữ liệu 2 database luôn khớp, không có đơn "đã hủy mà vẫn đã thanh toán".
- PaymentService tắt: vẫn đặt được đơn; giả lập VietQR trả 503, đơn chưa bị ghi nhận; trang admin vẫn mở, có thông báo.
  Bật lại: giả lập VietQR ghi nhận được và tự tạo bản ghi thanh toán còn thiếu.
- Chạy lại toàn bộ kiểm thử phần Cart sau khi tách Payment: 22/22, 14/14, dự phòng 4/4 đạt.

## Phần 3: tách UserService

| | Trước | Sau |
|---|---|---|
| Bảng `tai_khoans`, `password_reset_tokens` | Trong database chung | Trong database riêng **`YukiGamingStore_User`** |
| Khóa ngoại tới `tai_khoans` (địa chỉ, đơn hàng, đánh giá, phiếu nhập, yêu thích, hoàn trả) | Có | Bỏ (khác database). Cột `tai_khoan_id` chỉ còn là số tham chiếu |
| WebMvc: đăng nhập, đăng ký, quên mật khẩu, hồ sơ | Gọi UserService, tắt thì đọc thẳng database | Chỉ gọi UserService |
| Khóa đăng nhập 15 phút sau 5 lần sai | WebMvc ghi thẳng bảng tài khoản | UserService làm; WebMvc chỉ gửi thông báo |
| Đối chiếu cookie mỗi request (còn hoạt động, đúng quyền, chưa đổi mật khẩu) | Đọc bảng tài khoản | API `api/users/{id}/session`, nhớ 30 giây |
| Đăng nhập Google/Facebook | Tìm/tạo tài khoản thẳng trong database | API `api/users/social-login` |
| Admin quản lý tài khoản, đếm khách mới | Đọc/ghi thẳng | API `api/users`, `admin`, `toggle`, `delete`, `customers/count` |
| Tên khách ở danh sách đơn, hoàn trả, phiếu nhập, đánh giá | JOIN bảng tài khoản | Lấy theo lô 1 lời gọi `api/users/batch` (`UserLookup`) |

**Khi UserService tắt:**
- Không đăng nhập, đăng ký hay đổi hồ sơ được: web báo "Hệ thống tài khoản đang bận" (503).
- Ai đã đăng nhập thì vẫn dùng tiếp: xem hàng, giỏ hàng, đặt hàng, admin xem đơn. Cột tên khách tạm hiện tên người nhận.
- Đánh đổi: tài khoản vừa bị admin khóa vẫn dùng được phiên cũ cho tới khi UserService chạy lại.

### Đã kiểm thử phần User (11/12/2026, database thử)

- 263 test tự động đạt.
- Chạy thật, 29/29 đạt:
  - đăng nhập khách và admin; hồ sơ, tổng quan, doanh thu, danh sách đơn, tìm kiếm, quản lý tài khoản đều lấy dữ liệu qua API;
  - admin thêm tài khoản, trùng email bị từ chối;
  - sai mật khẩu 5 lần thì khóa, đúng mật khẩu khi đang khóa vẫn bị chặn, chủ tài khoản nhận thông báo;
    admin đặt mật khẩu mới thì mở khóa;
  - admin đổi mật khẩu hoặc khóa tài khoản thì phiên cũ bị đăng xuất ngay;
  - khách sửa hồ sơ, đổi mật khẩu; đăng ký email đã có bị chặn; tạo tài khoản có email đã xác minh;
  - quên mật khẩu với email không tồn tại trả câu chung;
  - đăng nhập Google/Facebook (thử API): email mới thì tạo tài khoản, tài khoản admin bị từ chối;
  - API không có khóa nội bộ bị từ chối (401); admin xóa tài khoản thì không đăng nhập được.
- UserService tắt, 8/8 đạt: phiên đang có vẫn dùng được, đăng nhập mới báo bận, trang hồ sơ và quản lý tài khoản báo 503.
- Chạy lại kiểm thử Cart và Payment: 22/22, 14/14, 13/13, dự phòng 4/4 đạt.
- **Chưa thử qua web:** luồng đăng ký nhập mã OTP từ email và đăng nhập Google/Facebook thật. Máy có cấu hình SMTP thật,
  nên kịch bản không gửi email OTP; Google cần tài khoản thật.

## Phần 4: giỏ hàng lưu ở CartService

Trước đây giỏ hàng chỉ nằm trong Session của WebMvc (RAM): khởi động lại web hay đổi máy là mất giỏ.
CartService chỉ tính toán trên giỏ do WebMvc gửi lên. Bảng `gio_hangs`, `gio_hang_items` là dữ liệu mẫu cũ, không ai dùng.

| | Trước | Sau |
|---|---|---|
| Nơi lưu giỏ | Session của WebMvc | Database **`YukiGamingStore_Cart`** của CartService (script `db/28_tach_database_gio_hang.sql`) |
| Mã giỏ | Không có | `u-<id tài khoản>` khi đã đăng nhập; `g-<32 ký tự ngẫu nhiên>` cho khách, lưu trong cookie `yuki_cart` 30 ngày |
| Khách thêm hàng rồi mới đăng nhập | Giỏ theo session | Giỏ khách được gộp vào giỏ tài khoản (cùng sản phẩm + màu thì cộng số lượng) |
| Đăng nhập máy khác | Giỏ trống | Thấy cùng giỏ |
| API | WebMvc gửi cả giỏ mỗi lần | WebMvc chỉ gửi thao tác: `api/cart/store/{mã giỏ}` (xem, thêm, sửa, xóa, áp mã, làm mới, xóa giỏ, gộp, ghi đè) |
| Bấm "thêm" nhiều lần cùng lúc | — | CartService khóa dòng giỏ trong transaction (UPDLOCK), không lần nào ghi đè lần nào |
| Đặt hàng xong | Xóa giỏ trong session | Xóa giỏ ở CartService |

**Session giờ chỉ là bản sao** (`Helpers/CartStore.cs`):
- Ngăn kéo giỏ, trang giỏ, trang thanh toán luôn lấy giỏ mới từ CartService.
- CartService tắt: web vẫn thêm/sửa/xóa trên bản sao và kiểm tồn kho từ catalog như cũ. Bản sao được đánh dấu "chưa đẩy".
- CartService chạy lại: lần gọi kế tiếp đẩy bản sao lên trước. Bản sao từng lấy từ CartService thì ghi đè;
  bản sao dựng lúc chưa lấy được giỏ đã lưu thì cộng thêm, để không làm mất hàng đã lưu.

### Đã kiểm thử phần giỏ hàng (11/12/2026, database thử)

- 269 test tự động đạt, trong đó có 6 test mới cho `CartStore`: gộp giỏ khi đăng nhập, ghi đè / cộng thêm khi CartService chạy lại,
  xóa giỏ sau đặt hàng lúc CartService tắt, ngăn kéo vẫn hiện bản sao, cấp mã giỏ cho khách mới.
- Chạy thật qua web, 18/18 đạt:
  - khách thêm/sửa hàng thì database lưu đúng; vượt tồn kho bị chặn;
  - mất session nhưng còn cookie thì giỏ vẫn còn;
  - đăng nhập thì giỏ khách gộp vào giỏ tài khoản và giỏ khách bị xóa;
  - máy thứ 2 đăng nhập cùng tài khoản thấy cùng giỏ, thêm hàng ở máy 2 thì máy 1 thấy ngay;
  - áp mã lưu trong giỏ; xóa dòng;
  - 6 lần thêm cùng lúc đủ 6 cái;
  - đặt hàng COD đủ 3 dòng hàng, giỏ ở CartService bị xóa, máy 2 thấy giỏ trống;
  - API thiếu khóa nội bộ bị chặn (401), mã giỏ sai bị từ chối (400);
  - tắt CartService vẫn thêm hàng được; bật lại thì bản sửa được đẩy lên database.

## Phần 5: tách CatalogService và OrderService (mức service)

| | Trước | Sau |
|---|---|---|
| Database | Chung `YukiGamingStore_Thu` | `YukiGamingStore_Catalog` (sản phẩm) và `YukiGamingStore_Order` (đơn hàng), script `db/29_tach_database_catalog_order.sql` |
| OrderService kiểm tra giá/màu khi tạo đơn | Đọc thẳng bảng sản phẩm | API `POST api/catalog/products/cart-batch` |
| OrderService trừ kho khi tạo đơn | UPDATE thẳng `san_phams`, `bien_the_san_pham` | API `POST api/catalog/stock/reserve` |
| OrderService trả kho khi hủy đơn / tự hủy đơn quá hạn | UPDATE thẳng | API `POST api/catalog/stock/release`, gọi sau khi đã hủy đơn xong |
| OrderService tạo thông báo cho admin/khách | Ghi thẳng `thong_baos` | API nội bộ của WebMvc `POST api/noi-bo/thong-bao` (cần khóa nội bộ) |
| Khóa ngoại `chi_tiet_don_hangs -> san_phams`, `danh_gia/wishlists/chi_tiet_phieu_nhaps -> san_phams`, `yeu_cau_hoan_tra -> don_hangs` | Có | Bỏ (khác database) |

**Saga đặt hàng** (OrderService điều phối):
1. Kiểm tra giá/màu qua CatalogService.
2. Giữ lượt mã giảm giá ở CartService.
3. Giữ kho ở CatalogService.
4. Ghi đơn vào database của OrderService.
5. Bước nào sau đó thất bại thì bù trừ: trả kho, trả lượt mã.

**Sổ giữ/trả kho** (`kho_theo_don`, trong database của CatalogService): mỗi đơn có tối đa 1 dòng "giu" và 1 dòng "tra"
(chỉ mục duy nhất theo mã đơn + loại).
- Gọi lại vì lỗi mạng không làm trừ hay cộng kho hai lần.
- Bước bù trừ chỉ cộng kho nếu đơn thật sự đã giữ kho. Lần giữ kho đến muộn sau khi đã bù trừ thì bị từ chối.
- Đơn cũ tạo trước khi có sổ vẫn được trả kho khi hủy.
- Phiếu nhập kho của admin cũng ghi vào sổ theo mã phiếu (PN...): "nhap" khi tạo phiếu, "huy_nhap" khi hủy phiếu.
- Mã đơn đã bị bù trừ thì không giữ kho lại được nữa. Vì vậy khi đặt hàng thất bại, trang thanh toán cấp **mã đơn mới**
  cho lần đặt sau. Riêng trường hợp OrderService trả lời chậm (hết thời gian chờ) thì vẫn giữ mã cũ, để bấm lại
  không tạo đơn thứ hai.

**Mọi thay đổi tồn kho đi qua CatalogService** (API `api/catalog/stock/...`), kể cả từ WebMvc:

| Thao tác ở WebMvc | Trước | Sau |
|---|---|---|
| Admin hủy đơn / duyệt hoàn trả | UPDATE thẳng tồn kho | `release` sau khi đã đổi trạng thái đơn |
| Khách hủy đơn / đặt hàng khi OrderService tắt (nhánh dự phòng) | UPDATE thẳng | Đã bỏ nhánh này ở phần 6 |
| Tạo phiếu nhập kho | UPDATE thẳng | `receive` trước khi lưu phiếu, lưu phiếu lỗi thì `unreceive` |
| Hủy phiếu nhập kho | UPDATE thẳng | `unreceive` (không đủ hàng để trừ thì từ chối, phiếu giữ nguyên) |

**Trang admin đi qua API** (không còn đọc/ghi thẳng bảng sản phẩm, danh mục, hàng 2nd, đơn hàng):

| API (qua ApiGateway, cần khóa nội bộ) | Trang admin dùng |
|---|---|
| `api/catalog/admin/products` (danh sách, `stats`, `by-ids`, chi tiết, thêm, sửa, `delete`, `toggle`) | Sản phẩm, Excel sản phẩm, tìm kiếm, tổng quan (số sản phẩm, sắp hết hàng), nhập kho |
| `api/catalog/admin/categories` (danh sách, `product-counts`, thêm, sửa, `toggle`), `brands` | Danh mục, form sản phẩm, banner, quảng cáo |
| `api/catalog/admin/second-hand` (danh sách, chi tiết, thêm, sửa, `toggle`) | Hàng 2nd |
| `api/orders/admin` (danh sách, chi tiết, `by-code`, `by-ids`, `dashboard`, `revenue`) | Tổng quan, đơn hàng, Excel, hóa đơn PDF, doanh thu, hoàn trả, chi tiết tài khoản, email đơn hàng |
| `api/orders/admin/{id}/status`, `refund-approved`, `shipping` | Đổi trạng thái đơn, duyệt hoàn trả, nhập vận đơn |

- Form sản phẩm: WebMvc vẫn lưu file ảnh tải lên (wwwroot), chỉ gửi đường dẫn; CatalogService lưu sản phẩm, màu, ảnh
  trong một transaction, kiểm tra danh mục/thương hiệu và tự thêm -2, -3... khi slug trùng. Ảnh bị bỏ thì CatalogService
  trả lại đường dẫn để WebMvc xóa file.
- Đổi trạng thái đơn: OrderService đổi có điều kiện "đang ở trạng thái cũ" (2 admin bấm cùng lúc thì chỉ 1 người thành công),
  kèm trạng thái thanh toán trên đơn. Sau đó WebMvc mới ghi thông báo, trả kho, trả lượt mã, báo PaymentService.
- Duyệt hoàn trả: WebMvc giữ yêu cầu trong transaction của nó rồi gọi OrderService; OrderService từ chối hoặc không
  phản hồi thì rollback, yêu cầu vẫn "chờ duyệt".
- CatalogService/OrderService tắt thì trang admin liên quan trả lỗi 503 (có ghi log), các trang admin khác vẫn mở.

Phần còn lại (trang phía khách, VietQR, nhánh dự phòng) chuyển sang API ở phần 6.

### Đã kiểm thử phần Catalog + Order (11/12/2026, database thử)

- 269 test tự động đạt.
- Chạy thật, 23/23 đạt:
  - OrderService không còn bảng sản phẩm, CatalogService không còn bảng đơn;
  - tạo đơn: đơn ghi ở database đơn hàng; kho sản phẩm và kho theo màu bị trừ, lượt bán tăng, sổ ghi "giu"; admin nhận thông báo;
  - gửi lại cùng mã đơn: trả đơn cũ, không trừ kho lần 2;
  - khách hủy: trả kho sản phẩm + màu, sổ "giu,tra", admin nhận thông báo; gọi trả kho lần 2 không cộng thêm;
  - không đủ hàng, sai giá, sản phẩm không tồn tại: từ chối, không tạo đơn, không trừ kho;
  - ghi đơn lỗi sau khi đã giữ kho (tạo lỗi bằng ràng buộc tạm): không có đơn, kho được trả lại;
  - bù trừ cho đơn chưa giữ kho không cộng kho; lần giữ kho đến muộn bị từ chối;
  - 6 đơn cùng lúc tranh 3 cái: đúng 3 đơn thành công, kho về 0; hủy thì kho về lại 3;
  - API thông báo của WebMvc: thiếu khóa thì 401, gửi cho "mọi khách" thì 400;
  - web đặt hàng COD qua OrderService; các trang admin (tổng quan, đơn, chi tiết đơn, sản phẩm, doanh thu, nhập hàng, tìm kiếm)
    mở được; admin hủy đơn trả kho đúng; trang sản phẩm mở được;
  - admin bật/tắt sản phẩm và thêm danh mục ghi được vào database Catalog (qua synonym).
- Chuyển các chỗ ghi kho của WebMvc sang API: 267 test tự động đạt. Bỏ 2 test cũ của đoạn code trừ kho trong WebMvc
  vì đoạn đó đã chuyển sang CatalogService. Chạy thật 12/12 đạt:
  - admin hủy đơn: trả kho qua API, sổ "giu,tra", lượt bán về như cũ;
  - duyệt hoàn trả: đơn "đã hoàn tiền", kho trả qua API;
  - tạo phiếu nhập: cộng kho sản phẩm + màu, không đổi lượt bán, sổ "nhap";
  - hủy phiếu: trừ lại, sổ "nhap,huy_nhap"; hủy lần 2 không trừ thêm;
  - hủy phiếu khi hàng đã bán bớt: từ chối, không trừ gì; đủ hàng lại thì hủy được;
  - đặt hàng web bị lỗi ghi đơn sau khi đã giữ kho: kho trả lại; đặt lại dùng mã mới và thành công (lỗi kẹt mã đã sửa);
  - OrderService tắt: đơn dự phòng giữ kho và hủy dự phòng trả kho đều qua CatalogService.
- Chuyển trang admin sang API: 267 test tự động đạt (test email đơn hàng giả lập API OrderService). Chạy thật 34/34 đạt:
  - tổng quan: doanh thu, số sản phẩm, sắp hết hàng khớp database Order/Catalog; doanh thu và 3 file Excel mở được;
  - danh mục: thêm, slug trùng bị từ chối, sửa, tắt; số sản phẩm mỗi danh mục lấy qua API;
  - sản phẩm: thêm với 2 màu và ảnh tải lên (tồn tổng theo màu), sửa (giá, tồn màu, xóa ảnh cũ cả file, thêm ảnh mới),
    danh mục không tồn tại bị từ chối, ẩn/hiện, xóa mềm;
  - đơn hàng: danh sách, chi tiết, hóa đơn PDF, tìm kiếm, chi tiết tài khoản; nhập vận đơn (có thông báo cho khách);
    hủy đơn trả kho; đơn đã hủy không nhập vận đơn và không mở lại được;
  - hoàn trả: danh sách hiện mã đơn lấy theo lô qua API; từ chối thì đơn vẫn "đã giao", khách có thông báo;
  - hàng 2nd: thêm (có ảnh), trùng slug thì thêm -2, sửa, ẩn; form nhập kho và chi tiết phiếu nhập lấy sản phẩm qua API.
  - Lỗi tìm ra khi chạy thật và đã sửa: câu tính "top sản phẩm" ở OrderService không dịch được sang SQL.
  - Chạy lại toàn bộ: kho 12/12, Catalog+Order 23/23, Cart 22/22, web 14/14, Payment 13/13, giỏ hàng 18/18,
    User 29/29, dự phòng khi OrderService tắt 4/4. Lúc OrderService tắt: tổng quan, đơn hàng, hoàn trả trả 503;
    sản phẩm, danh mục, mã giảm giá, liên hệ vẫn mở.

## Phần 6: trang phía khách và VietQR qua API, bỏ synonym

| Trang / chức năng của WebMvc | Trước | Sau |
|---|---|---|
| Trang chủ, sitemap, trang Giới thiệu | Đọc thẳng bảng sản phẩm/danh mục (qua synonym) | `GET api/catalog/storefront/home`, `sitemap`, `stats` |
| Danh sách / chi tiết sản phẩm, hàng 2ND | API, CatalogService tắt thì đọc thẳng database | Chỉ API; CatalogService tắt thì trang báo 503 |
| Lượt xem | UPDATE thẳng | `POST api/catalog/storefront/products/{id}/view`, `products-2nd/{id}/view` (1 câu UPDATE) |
| Đánh giá: điểm tổng trên sản phẩm | UPDATE thẳng | `POST .../products/{id}/review` (cộng dồn theo `Shared/ReviewStats.cs`, ghi có điều kiện) |
| Đánh giá: "đã mua và đã nhận hàng" | Đọc thẳng bảng đơn | `GET api/orders/storefront/purchased` |
| Giỏ hàng khi CartService tắt, yêu thích, đánh giá trong hồ sơ | Đọc thẳng bảng sản phẩm | `POST api/catalog/storefront/products/by-ids` |
| Chat AI | API, dự phòng đọc database | Chỉ API; CatalogService tắt thì trả lời không kèm danh sách sản phẩm |
| Đơn của tôi, chi tiết, hóa đơn, yêu cầu hoàn trả, trang QR | API, dự phòng đọc database | Chỉ API (`api/orders/...`); OrderService tắt thì báo 503 |
| Đặt hàng / hủy đơn khi OrderService tắt | WebMvc tự ghi đơn, giữ kho, giữ mã | **Bỏ**: không tạo đơn, giữ nguyên giỏ, báo khách thử lại (mã đơn chỉ giữ khi OrderService hết thời gian chờ) |
| Ghi nhận VietQR | UPDATE thẳng trạng thái thanh toán | `GET api/orders/storefront/payment/{mã}`, `POST .../{id}/paid`, `start-preparing`; OrderService tắt thì webhook trả 503 để ngân hàng gửi lại |

- `YukiDbContext` của WebMvc không còn DbSet sản phẩm/đơn hàng; các lớp `SanPham`, `DonHang`... chỉ còn là model hiển thị.
  Test SQLite dùng lớp con `TestYukiDbContext` (chỉ có trong test) để giả lập database của 2 service.
- `db/29` không tạo synonym nữa; `db/30_bo_synonym_webmvc.sql` xóa 9 synonym mà bản cũ của 29 đã tạo.
- Trang chủ, Giới thiệu, hồ sơ vẫn mở khi CatalogService/OrderService tắt (phần sản phẩm/đơn để trống hoặc hiện 0).

### Đã kiểm thử phần 6 (11/12/2026, database thử)

- 270 test tự động đạt. Bỏ 3 test lọc giá của nhánh /products đọc thẳng database (đoạn code đã xóa; luật lọc nằm ở
  CatalogService), thêm test: /products báo 503 khi CatalogService tắt; giỏ hàng khi CartService và CatalogService
  cùng tắt; webhook VietQR trả 503 khi OrderService tắt.
- Chạy thật, mọi service chạy (12/12): trang chủ; số liệu trang Giới thiệu và sitemap khớp database Catalog;
  lượt xem sản phẩm và hàng 2ND tăng ở database Catalog; yêu thích và tab đơn hàng trong hồ sơ; đánh giá (đã mua,
  đã giao) cộng/sửa điểm tổng ở database Catalog; chưa mua thì không đánh giá được; trang thanh toán cấp mã đơn.
- OrderService tắt (16/16): đặt hàng không tạo đơn, không giữ lượt mã, không trừ kho, giỏ còn nguyên; đơn của tôi,
  chi tiết, hóa đơn, trang QR, trạng thái VietQR báo 503; hủy đơn báo lỗi, đơn không đổi; hồ sơ, sản phẩm vẫn mở.
- CatalogService tắt (18/18): sản phẩm, hàng 2ND, sitemap báo 503; trang chủ, Giới thiệu, hồ sơ, đơn hàng, giỏ,
  thanh toán vẫn mở; đánh giá báo lỗi, không lưu; thêm vào giỏ trả thông báo (không lỗi 500); bật lại thì chạy lại.
- Lỗi tìm ra khi chạy thật và đã sửa: OrderService trả lỗi 5xx sau khi đã trả kho cho mã đơn thì lần đặt lại bị kẹt
  mã (CatalogService từ chối giữ kho lại). Nay chỉ giữ mã cũ khi OrderService hết thời gian chờ, còn lại cấp mã mới.
- Chạy lại toàn bộ: admin 34/34, Catalog+Order 23/23, Cart 22/22, web 14/14, Payment 13/13, User 29/29,
  giỏ hàng 18/18, kho 11/11, `Test-Microservices.ps1` 15/15.
- Đã chạy `db/30` trên `YukiGamingStore_Thu`: xóa 9 synonym, còn 0; chạy lại lần 2 không làm gì. Số bảng của 6 database
  không đổi (Thu 14, Cart 4, Payment 1, User 2, Catalog 8, Order 2); database thật `YukiGamingStore` không bị đụng tới.
- Chạy lại toàn bộ sau khi xóa synonym: admin 34/34, Catalog+Order 23/23, Cart 22/22, web 14/14, Payment 13/13,
  User 29/29, giỏ hàng 18/18, trang khách 12/12, CatalogService tắt 18/18, kho 11/11, OrderService tắt 16/16.
  Lần đầu Catalog+Order có 1 bước lỗi: 8 trang admin mở cùng lúc ngay sau khi khởi động lại mọi service bị quá 10 giây
  chờ API (503). Thử lại: khởi động lại thì mỗi trang mất khoảng 8,5 giây, các lần sau 20–36 ms; chạy lại kịch bản đạt 23/23.

## Giới hạn (nên nói khi bảo vệ)

- Service khác tắt **đúng lúc** đơn vừa tạo / hủy / đã giao / đã hoàn tiền: đơn được bật cờ `cho_hoan_tat_huy` (`db/32`), tác vụ nền
  `CancelCleanupService` của OrderService gọi lại mỗi phút tới khi trả xong kho, lượt mã và bản ghi giao dịch.
  Đơn tạo lúc PaymentService tắt cũng được tạo bù bản ghi giao dịch theo cách này. Đơn tạo từ trước khi có cơ chế này thì không
  được bù (trang admin hiện "Chưa có bản ghi giao dịch").
- Đặt hàng đứt giữa chừng (đã giữ kho/lượt mã nhưng chưa có đơn): dòng sổ `don_hang_dang_tao` (`db/33`) còn lại, quá 2 phút thì
  tác vụ nền trả kho và lượt mã. Hệ thống lớn hơn nên dùng Outbox pattern hoặc hàng đợi (message broker).
- Không còn nhánh dự phòng đọc/ghi thẳng database: OrderService tắt thì khách không đặt hàng, không xem/hủy đơn được
  (báo 503 hoặc thông báo thử lại); CatalogService tắt thì trang sản phẩm, sitemap báo 503.
- Đánh giá lưu ở WebMvc, điểm tổng ở CatalogService: nếu CatalogService tắt **đúng lúc** sau khi lưu đánh giá,
  điểm tổng chưa được cộng và chỉ ghi log lỗi (hướng hoàn chỉnh: Outbox/hàng đợi).
- CatalogService tắt thì không đặt hàng qua OrderService được (không kiểm tra được giá, không giữ được kho).
- Trang admin phụ thuộc service chủ dữ liệu: OrderService tắt thì tổng quan, đơn hàng, hoàn trả báo 503;
  CatalogService tắt thì sản phẩm, danh mục, hàng 2nd, nhập kho báo 503 (trước đây đọc thẳng database nên vẫn mở).
- Giỏ hàng: nếu khách sửa giỏ ở 2 máy trong lúc CartService tắt, bản đẩy lên sau cùng sẽ thắng.
  Gộp giỏ không kiểm tồn kho ngay: số lượng vượt tồn được giảm lại và báo cho khách khi mở giỏ/thanh toán.
- Tên khách ở các trang admin lấy qua API theo lô: UserService tắt thì tạm hiện tên người nhận / "—".
- Lần gọi đầu tiên sau khi service khởi động chậm (khoảng 8–9 giây, EF chuẩn bị truy vấn). Trang admin chờ API tối đa
  10 giây, nên nếu mở nhiều trang cùng lúc ngay sau khi khởi động thì có thể bị 503 một lần; tải lại là mở được.
- Trên Azure, mỗi database riêng tốn thêm chi phí.

## Chạy trên máy

Cách nhanh (làm đủ các bước bên dưới, hỏi xác nhận trước khi ghi; `-CheckOnly` chỉ xem trạng thái):

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\Update-DatabaseSchema.ps1 -SplitDatabases
```

Từng bước bằng tay:

```powershell
# 1. Tạo database thử (một lần): sao chép YukiGamingStore thành YukiGamingStore_Thu (backup COPY_ONLY rồi restore),
#    chạy schema 03..24 trên YukiGamingStore_Thu TRƯỚC khi tách (Update-DatabaseSchema.ps1 -Database YukiGamingStore_Thu), sau đó:
sqlcmd -S localhost -E -C -b -v NguonDb=YukiGamingStore_Thu CartDb=YukiGamingStore_Cart -f 65001 -i db\25_tach_database_cart.sql
sqlcmd -S localhost -E -C -b -v NguonDb=YukiGamingStore_Thu PaymentDb=YukiGamingStore_Payment -f 65001 -i db\26_tach_database_payment.sql
sqlcmd -S localhost -E -C -b -v NguonDb=YukiGamingStore_Thu UserDb=YukiGamingStore_User -f 65001 -i db\27_tach_database_user.sql
sqlcmd -S localhost -E -C -b -v NguonDb=YukiGamingStore_Thu CartDb=YukiGamingStore_Cart -f 65001 -i db\28_tach_database_gio_hang.sql
sqlcmd -S localhost -E -C -b -v NguonDb=YukiGamingStore_Thu CatalogDb=YukiGamingStore_Catalog OrderDb=YukiGamingStore_Order -f 65001 -i db\29_tach_database_catalog_order.sql
sqlcmd -S localhost -E -C -b -v NguonDb=YukiGamingStore_Thu -f 65001 -i db\30_bo_synonym_webmvc.sql
# Ràng buộc dữ liệu: chạy 31 rồi 32 trên TỪNG database trong 6 database (bảng không có ở đó thì script tự bỏ qua), ví dụ:
sqlcmd -S localhost -d YukiGamingStore_Order -E -C -b -I -f 65001 -i db\31_rang_buoc_du_lieu.sql
sqlcmd -S localhost -d YukiGamingStore_Order -E -C -b -I -f 65001 -i db\32_don_huy_cho_hoan_tat.sql
# 2. Mở Visual Studio trên nhánh này, chạy "Yuki Full Microservices".
#    appsettings của nhánh đã trỏ CartService -> YukiGamingStore_Cart, PaymentService -> YukiGamingStore_Payment,
#    UserService -> YukiGamingStore_User, CatalogService -> YukiGamingStore_Catalog, OrderService -> YukiGamingStore_Order,
#    WebMvc -> YukiGamingStore_Thu (không có synonym; sản phẩm/đơn hàng đọc qua API).
#    OrderService gửi thông báo tới WebMvc theo Services:WebMvc:BaseUrl (mặc định http://localhost:5227 như Visual Studio).
```

Database thật `YukiGamingStore` không bị thay đổi.
