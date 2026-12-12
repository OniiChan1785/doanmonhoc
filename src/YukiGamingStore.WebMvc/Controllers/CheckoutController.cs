using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Cart;
using YukiGamingStore.Integrations.Coupons;
using YukiGamingStore.Integrations.Orders;
using YukiGamingStore.Integrations.Storefront;
using YukiGamingStore.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Controllers;

[Authorize] // bắt buộc đăng nhập mới thanh toán
public class CheckoutController : Controller
{
    private readonly YukiDbContext _db;
    private readonly IOrderApiClient _orderApi;
    private readonly ICartApiClient _cartApi;
    private readonly ICouponApiClient _coupons;
    private readonly IStorefrontApiClient _catalog;
    private readonly ILogger<CheckoutController> _logger;

    public CheckoutController(
        YukiDbContext db,
        IOrderApiClient orderApi,
        ICartApiClient cartApi,
        ICouponApiClient coupons,
        IStorefrontApiClient catalog,
        ILogger<CheckoutController> logger)
    {
        _db = db;
        _orderApi = orderApi;
        _cartApi = cartApi;
        _coupons = coupons;
        _catalog = catalog;
        _logger = logger;
    }

    // GET /thanh-toan
    [HttpGet("/thanh-toan")]
    public async Task<IActionResult> Index()
    {
        // Giỏ lưu ở CartService: mở trên máy khác/vừa đăng nhập thì lấy về trước (Helpers/CartStore.cs).
        if ((await CartStore.LoadAsync(HttpContext, _cartApi, _logger, HttpContext.RequestAborted)).Count == 0)
            return Redirect("/gio-hang");

        // Đồng bộ giá/tồn kho trước khi khách xem tổng tiền (xem Helpers/CartSync.cs); số tiền ở đây là số sẽ bị tính.
        var sync = await CartSync.RefreshAsync(HttpContext, _cartApi, _catalog, _logger, HttpContext.RequestAborted);
        var items = sync.Items;
        ViewBag.CartNotices = sync.Notices;
        if (items.Count == 0)
        {
            // Mọi sản phẩm đều ngừng bán/hết hàng: quay về giỏ và mang theo lý do để khách biết.
            if (sync.Notices.Count > 0) TempData["CartNotices"] = string.Join('\n', sync.Notices);
            return Redirect("/gio-hang");
        }

        ViewBag.CouponNotice = await CouponHelper.RevalidateSessionCouponAsync(
            _coupons, HttpContext.Session, items.Sum(i => i.ThanhTien), HttpContext.RequestAborted);
        dynamic t = CartHelper.Totals(HttpContext.Session, items);
        ViewBag.TamTinh = (long)t.tam_tinh;
        ViewBag.PhiShip = (long)t.phi_ship;
        ViewBag.GiamGia = (long)t.giam_gia;
        ViewBag.TongTien = (long)t.tong_tien;
        ViewBag.HoTen = User.Identity?.Name ?? "";
        ViewBag.Email = User.FindFirstValue(ClaimTypes.Email) ?? "";

        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        ViewBag.MaDonHang = await IssueCheckoutCodeAsync(HttpContext.RequestAborted);
        ViewBag.SavedAddresses = await _db.DiaChis
            .Where(x => x.TaiKhoanId == uid && x.DeletedAt == null)
            .OrderByDescending(x => x.IsMacDinh)
            .ThenByDescending(x => x.Id)
            .ToListAsync();
        return View(items);
    }

    // POST /thanh-toan — tạo đơn hàng
    [HttpPost("/thanh-toan")]
    public async Task<IActionResult> Place(string ten_nguoi_nhan, string sdt_nguoi_nhan, string? email,
        string tinh_thanh, string? quan_huyen, string phuong_xa, string dia_chi_giao_hang, string? ghi_chu,
        long phi_ship, string phuong_thuc_thanh_toan, string? ma_don_hang,
        CancellationToken cancellationToken)
    {
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        // Chống đặt trùng phía server: mã đơn được cấp lúc mở trang thanh toán (IssueCheckoutCodeAsync) và gửi kèm form.
        // Lần gửi thứ hai cùng mã (bấm 2 lần, trình duyệt gửi lại) không tạo đơn mới mà mở lại đúng đơn đã tạo.
        // Request song song cùng mã thì chỉ mục duy nhất UX_don_hangs_ma_don_hang chặn ở database của OrderService.
        // Đơn hàng thuộc OrderService: hỏi qua API (OrderService tắt thì bỏ qua bước này, lúc tạo đơn sẽ báo lỗi).
        ma_don_hang = ma_don_hang?.Trim();
        if (!string.IsNullOrEmpty(ma_don_hang) && await FindOwnOrderAsync(ma_don_hang, uid, cancellationToken) is { } placed)
        {
            await ClearCheckoutSessionAsync(cancellationToken);
            return AfterOrderPlaced(ma_don_hang, placed.PaymentMethod);
        }
        if (string.IsNullOrEmpty(ma_don_hang) || ma_don_hang != HttpContext.Session.GetString(CheckoutCodeKey))
        {
            TempData["CheckoutError"] = "Trang thanh toán đã hết hạn hoặc được mở lại ở tab khác. Vui lòng kiểm tra lại đơn hàng rồi bấm Đặt hàng.";
            return Redirect("/thanh-toan");
        }

        // Kiểm tra thông tin giao hàng ở máy chủ: ô "required" trên trang chỉ chặn được trình duyệt bình thường.
        if (CheckoutInput.Validate(ten_nguoi_nhan, sdt_nguoi_nhan, email, tinh_thanh, quan_huyen, phuong_xa,
                dia_chi_giao_hang, ghi_chu, out var address) is { } addressError)
        {
            TempData["CheckoutError"] = addressError;
            return Redirect("/thanh-toan");
        }
        (ten_nguoi_nhan, sdt_nguoi_nhan, email, tinh_thanh, quan_huyen, phuong_xa, dia_chi_giao_hang, ghi_chu) =
            (address!.Name, address.Phone, address.Email, address.Province, address.District, address.Ward, address.Address, address.Note);

        // Lấy giỏ đang lưu ở CartService (có thể vừa đổi ở máy khác); CartService tắt thì dùng bản sao trong session.
        var items = await CartStore.LoadAsync(HttpContext, _cartApi, _logger, cancellationToken, fresh: true);
        if (items.Count == 0) return Redirect("/gio-hang");

        // Không tin giá trị radio gửi lên: form có thể bị sửa thành phương thức không tồn tại.
        if (!PaymentMethods.TryNormalize(phuong_thuc_thanh_toan, out var phuongThuc))
        {
            TempData["CheckoutError"] = PaymentMethods.InvalidMessage;
            return Redirect("/thanh-toan");
        }
        phuong_thuc_thanh_toan = phuongThuc;

        decimal tamTinh = items.Sum(i => i.ThanhTien);

        // Phí ship do server quyết định theo lựa chọn giao hàng, không tin số tiền gửi lên từ form
        // (sửa form gửi phi_ship âm sẽ kéo tổng tiền đơn hàng về 0).
        phi_ship = YukiGamingStore.Shared.ShippingRules.Resolve(phi_ship, tamTinh);

        // Kiểm tra lại mã giảm giá ngay tại thời điểm đặt hàng (không tin số liệu cũ trong session):
        // tránh trường hợp mã hết hạn/hết lượt/đơn không còn đủ tối thiểu giữa lúc xem trang và lúc bấm đặt hàng.
        var maGiamGiaCode = CartHelper.CouponCode(HttpContext.Session);
        decimal giamGia = 0;
        if (!string.IsNullOrWhiteSpace(maGiamGiaCode))
        {
            var couponCheck = await CouponHelper.ValidateAsync(_coupons, maGiamGiaCode, tamTinh, cancellationToken);
            if (couponCheck.Success)
            {
                giamGia = couponCheck.Discount;
            }
            else if (couponCheck.Unavailable)
            {
                // CartService tạm không phản hồi: chưa biết mã đúng hay sai nên giữ mã, báo khách thử lại hoặc bỏ mã.
                TempData["CheckoutError"] = couponCheck.Message + " Bạn cũng có thể bỏ mã giảm giá để đặt hàng ngay.";
                return Redirect("/thanh-toan");
            }
            else
            {
                CartHelper.ClearCoupon(HttpContext.Session);
                CartStore.MarkDirty(HttpContext);
                maGiamGiaCode = null;
                TempData["CheckoutError"] = $"Mã giảm giá không còn áp dụng được ({couponCheck.Message}). Vui lòng kiểm tra lại đơn hàng.";
                return Redirect("/thanh-toan");
            }
        }
        decimal tongTien = tamTinh + phi_ship - giamGia;

        var ma = ma_don_hang;

        try
        {
            var result = await _orderApi.CreateAsync(new CreateOrderApiRequest
            {
                OrderCode = ma,
                UserId = uid,
                RecipientName = ten_nguoi_nhan,
                RecipientPhone = sdt_nguoi_nhan,
                RecipientEmail = email ?? User.FindFirstValue(ClaimTypes.Email),
                DeliveryAddress = dia_chi_giao_hang,
                Province = tinh_thanh,
                District = quan_huyen,
                Ward = phuong_xa,
                ShippingFee = phi_ship,
                Discount = giamGia,
                CouponCode = maGiamGiaCode,
                PaymentMethod = phuong_thuc_thanh_toan ?? "cod",
                Note = ghi_chu,
                Items = items.Select(item => new CreateOrderItemApiRequest
                {
                    ProductId = item.SanPhamId,
                    ProductName = item.Ten,
                    ProductImage = item.Anh,
                    Color = item.MauSac,
                    Quantity = item.SoLuong,
                    UnitPrice = item.Gia
                }).ToList()
            }, cancellationToken);

            Response.Headers["X-Order-Source"] = "ApiGateway";
            if (!result.Success || result.Order is null)
            {
                // OrderService đã trả lời rõ "không tạo đơn" (và đã trả kho/lượt mã nếu lỡ giữ): lần đặt sau dùng mã mới,
                // vì CatalogService từ chối giữ kho lại cho mã đã được bù trừ.
                HttpContext.Session.Remove(CheckoutCodeKey);
                TempData["CheckoutError"] = result.Message ?? "Không tạo được đơn hàng.";
                return Redirect("/thanh-toan");
            }

            await SaveRecentAddressAsync(uid, ten_nguoi_nhan, sdt_nguoi_nhan, tinh_thanh, quan_huyen, phuong_xa, dia_chi_giao_hang, cancellationToken);
            // OrderService đã tạo thông báo "Đơn hàng mới" cho admin khi tạo đơn, ở đây chỉ báo cho khách.
            await NotifyOrderPlacedAsync(uid, ma, ten_nguoi_nhan, tongTien, items, cancellationToken);

            await ClearCheckoutSessionAsync(cancellationToken);
            return AfterOrderPlaced(result.Order.OrderCode, phuong_thuc_thanh_toan);
        }
        catch (HttpRequestException exception) when (ServiceErrors.IsRejected(exception))
        {
            // OrderService vẫn chạy và từ chối dữ liệu (4xx): báo cho khách.
            _logger.LogWarning(exception, "OrderService rejected Checkout/Place ({StatusCode}).", exception.StatusCode);
            TempData["CheckoutError"] = "Thông tin đặt hàng chưa hợp lệ nên chưa tạo được đơn. Vui lòng kiểm tra lại rồi bấm Đặt hàng.";
            return Redirect("/thanh-toan");
        }
        catch (Exception exception) when (IsOrderUnavailable(exception, cancellationToken))
        {
            // Database per Service: chỉ OrderService ghi đơn hàng. Không còn nhánh WebMvc tự ghi thẳng bảng đơn
            // khi OrderService tắt; khách giữ nguyên giỏ và mã đơn để đặt lại sau.
            _logger.LogWarning(exception, "Order API through Gateway is unavailable. Checkout/Place did not create an order.");
            Response.Headers["X-Order-Source"] = "Unavailable";

            // Lỗi khi gọi OrderService KHÔNG có nghĩa là đơn chưa được tạo: hết thời gian chờ (OrderService chậm
            // lúc mới khởi động) hoặc lỗi sau khi đã ghi đơn thì đơn vẫn có thể đã được tạo.
            var timedOut = exception is TaskCanceledException;
            if (await OrderExistsAsync(ma, uid, waitForInFlight: timedOut, cancellationToken))
            {
                Response.Headers["X-Order-Source"] = "ApiGateway";
                await SaveRecentAddressAsync(uid, ten_nguoi_nhan, sdt_nguoi_nhan, tinh_thanh, quan_huyen, phuong_xa, dia_chi_giao_hang, cancellationToken);
                await NotifyOrderPlacedAsync(uid, ma, ten_nguoi_nhan, tongTien, items, cancellationToken);
                await ClearCheckoutSessionAsync(cancellationToken);
                return AfterOrderPlaced(ma, phuong_thuc_thanh_toan);
            }
            // Giỏ hàng luôn được giữ. Mã đơn:
            // - hết thời gian chờ: GIỮ mã cũ (đơn có thể vẫn đang được tạo); bấm đặt lại cùng mã chỉ mở lại đơn đó;
            // - lỗi khác (OrderService tắt, hoặc trả lỗi 5xx sau khi đã bù trừ kho/lượt mã cho mã này) và đơn chắc chắn
            //   chưa có: cấp mã mới cho lần sau, vì CatalogService từ chối giữ kho lại cho mã đã được bù trừ.
            if (!timedOut) HttpContext.Session.Remove(CheckoutCodeKey);
            TempData["CheckoutError"] = timedOut
                ? "Hệ thống xử lý đơn hàng đang phản hồi chậm nên chưa xác nhận được đơn của bạn. " +
                  "Vui lòng kiểm tra mục Đơn hàng của tôi sau ít phút trước khi đặt lại."
                : "Hệ thống xử lý đơn hàng tạm thời không phản hồi nên chưa tạo được đơn. Giỏ hàng vẫn được giữ, vui lòng đặt lại sau ít phút.";
            return Redirect("/thanh-toan");
        }
    }

    private const string CheckoutCodeKey = "CheckoutOrderCode";

    // Cấp mã đơn cho trang thanh toán. Giữ mã cũ trong session nếu mã đó chưa thành đơn: tải lại trang
    // hoặc mở nhiều tab vẫn dùng chung một mã, nên bấm đặt ở đâu cũng chỉ ra một đơn.
    // Hỏi OrderService mã đã thành đơn chưa; OrderService tắt thì giữ mã cũ (tạo đơn lúc đó cũng không được).
    private async Task<string> IssueCheckoutCodeAsync(CancellationToken cancellationToken)
    {
        var current = HttpContext.Session.GetString(CheckoutCodeKey);
        if (!string.IsNullOrEmpty(current))
        {
            try
            {
                if (await _orderApi.GetPublicOrderAsync(current, cancellationToken) is null)
                    return current;
            }
            catch (Exception exception) when (IsOrderUnavailable(exception, cancellationToken))
            {
                _logger.LogWarning(exception, "OrderService is unavailable; keeping checkout code {Code}.", current);
                return current;
            }
        }

        var code = OrderCode.New(DateTime.Now);
        HttpContext.Session.SetString(CheckoutCodeKey, code);
        return code;
    }

    // Đặt xong: xóa giỏ (ở CartService và bản sao trong session), mã giảm giá và mã đơn đã dùng.
    private async Task ClearCheckoutSessionAsync(CancellationToken cancellationToken)
    {
        HttpContext.Session.Remove(CheckoutCodeKey);
        await CartStore.ClearAsync(HttpContext, _cartApi, _logger, cancellationToken);
    }

    // Lưu/ cập nhật địa chỉ gần nhất của khách để lần thanh toán sau có thể chọn lại.
    private async Task SaveRecentAddressAsync(
        long uid, string tenNguoiNhan, string sdt, string tinhThanh, string? quanHuyen, string? phuongXa, string diaChiCuThe,
        CancellationToken cancellationToken)
    {
        var existing = await _db.DiaChis.FirstOrDefaultAsync(x =>
            x.TaiKhoanId == uid && x.DeletedAt == null &&
            x.DiaChiCuThe == diaChiCuThe && x.TinhThanh == tinhThanh && x.QuanHuyen == (quanHuyen ?? "") && x.PhuongXa == phuongXa,
            cancellationToken);

        if (existing != null)
        {
            existing.TenNguoiNhan = tenNguoiNhan;
            existing.SoDienThoai = sdt;
            existing.PhuongXa = phuongXa;
            existing.NgayCapNhat = DateTime.Now;
        }
        else
        {
            var hasAny = await _db.DiaChis.AnyAsync(x => x.TaiKhoanId == uid && x.DeletedAt == null, cancellationToken);
            _db.DiaChis.Add(new DiaChi
            {
                TaiKhoanId = uid,
                TenNguoiNhan = tenNguoiNhan,
                SoDienThoai = sdt,
                TinhThanh = tinhThanh,
                QuanHuyen = quanHuyen ?? "",
                PhuongXa = phuongXa,
                DiaChiCuThe = diaChiCuThe,
                IsMacDinh = !hasAny,
                NgayTao = DateTime.Now,
                NgayCapNhat = DateTime.Now,
            });
        }
        await _db.SaveChangesAsync(cancellationToken);
    }

    // Báo đặt hàng thành công cho chính khách hàng (kèm ảnh sản phẩm đầu tiên).
    // Thông báo "Đơn hàng mới" cho admin do OrderService tạo khi tạo đơn.
    private async Task NotifyOrderPlacedAsync(
        long uid, string ma, string tenNguoiNhan, decimal tongTien, List<CartItem> items, CancellationToken cancellationToken)
    {
        HttpContext.RequestServices.GetService<OrderMailer>()?.Queue(ma, OrderMailKind.Placed);
        var firstImage = items.Select(i => i.Anh).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a));
        var itemSummary = items.Count == 1
            ? items[0].Ten
            : $"{items[0].Ten} và {items.Count - 1} sản phẩm khác";

        _db.ThongBaos.Add(new ThongBao
        {
            TaiKhoanId = uid, DoiTuong = "customer", Loai = "don_hang",
            TieuDe = "Đặt hàng thành công " + ma,
            NoiDung = $"Bạn đã đặt {itemSummary}, tổng {ViewHelpers.Vnd(tongTien)}. YUKI sẽ xử lý đơn sớm nhất.",
            HinhAnh = firstImage,
            Link = "/don-hang/" + ma, DaDoc = false, CreatedAt = DateTime.Now,
        });

        await _db.SaveChangesAsync(cancellationToken);
    }

    // Đơn QR/MoMo chuyển sang trang thanh toán QR (ThanhToanQrController), đơn VNPAY sang cổng VNPAY
    // (ThanhToanVnpayController), đơn COD tới trang đặt hàng thành công.
    private IActionResult AfterOrderPlaced(string orderCode, string? paymentMethod) => Redirect(
        ViewHelpers.UsesQrPayment(paymentMethod) ? "/thanh-toan/qr/" + orderCode
        : paymentMethod == PaymentMethods.Vnpay ? "/thanh-toan/vnpay/" + orderCode
        : "/don-hang/thanh-cong/" + orderCode);

    // Đơn với mã này đã được OrderService tạo chưa. waitForInFlight: OrderService có thể còn đang chạy transaction
    // tạo đơn (WebMvc hết thời gian chờ trước), nên hỏi lại vài lần trong khoảng 10 giây.
    // So cả chủ đơn (API lọc theo userId): mã trùng với đơn của khách khác KHÔNG được coi là đơn của khách này.
    private async Task<bool> OrderExistsAsync(string orderCode, long uid, bool waitForInFlight, CancellationToken cancellationToken)
    {
        var attempts = waitForInFlight ? 10 : 1;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            if (attempt > 0) await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            if (await FindOwnOrderAsync(orderCode, uid, cancellationToken) is not null)
                return true;
        }
        return false;
    }

    // Đơn của chính khách theo mã, qua OrderService. Không phản hồi thì coi như chưa biết (null).
    private async Task<OrderApiModel?> FindOwnOrderAsync(string orderCode, long uid, CancellationToken cancellationToken)
    {
        try
        {
            return await _orderApi.GetOrderAsync(orderCode, uid, cancellationToken);
        }
        catch (Exception exception) when (IsOrderUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "OrderService is unavailable while looking up order {OrderCode}.", orderCode);
            return null;
        }
    }

    private static bool IsOrderUnavailable(Exception exception, CancellationToken cancellationToken) =>
        ServiceErrors.IsUnavailable(exception, cancellationToken);
}
