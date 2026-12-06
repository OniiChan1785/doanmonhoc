using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Cart;
using YukiGamingStore.Integrations.Orders;
using YukiGamingStore.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Controllers;

[Authorize] // bắt buộc đăng nhập mới thanh toán
public class CheckoutController : Controller
{
    private readonly YukiDbContext _db;
    private readonly IOrderApiClient _orderApi;
    private readonly ICartApiClient _cartApi;
    private readonly ILogger<CheckoutController> _logger;

    public CheckoutController(
        YukiDbContext db,
        IOrderApiClient orderApi,
        ICartApiClient cartApi,
        ILogger<CheckoutController> logger)
    {
        _db = db;
        _orderApi = orderApi;
        _cartApi = cartApi;
        _logger = logger;
    }

    // GET /thanh-toan
    [HttpGet("/thanh-toan")]
    public async Task<IActionResult> Index()
    {
        if (CartHelper.GetCart(HttpContext.Session).Count == 0) return Redirect("/gio-hang");

        // Đồng bộ giá/tồn kho trước khi khách xem tổng tiền (xem Helpers/CartSync.cs); số tiền ở đây là số sẽ bị tính.
        var sync = await CartSync.RefreshAsync(HttpContext, _cartApi, _db, _logger, HttpContext.RequestAborted);
        var items = sync.Items;
        ViewBag.CartNotices = sync.Notices;
        if (items.Count == 0)
        {
            // Mọi sản phẩm đều ngừng bán/hết hàng: quay về giỏ và mang theo lý do để khách biết.
            if (sync.Notices.Count > 0) TempData["CartNotices"] = string.Join('\n', sync.Notices);
            return Redirect("/gio-hang");
        }

        ViewBag.CouponNotice = await CouponHelper.RevalidateSessionCouponAsync(
            _db, HttpContext.Session, items.Sum(i => i.ThanhTien), HttpContext.RequestAborted);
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
        // Request song song cùng mã thì chỉ mục duy nhất UX_don_hangs_ma_don_hang chặn ở DB (xem OrderService và nhánh dự phòng dưới).
        ma_don_hang = ma_don_hang?.Trim();
        if (!string.IsNullOrEmpty(ma_don_hang))
        {
            var placedMethod = await _db.DonHangs.AsNoTracking()
                .Where(d => d.MaDonHang == ma_don_hang && d.TaiKhoanId == uid)
                .Select(d => d.PhuongThucThanhToan)
                .FirstOrDefaultAsync(cancellationToken);
            if (placedMethod != null)
            {
                ClearCheckoutSession();
                return AfterOrderPlaced(ma_don_hang, placedMethod);
            }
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

        var items = CartHelper.GetCart(HttpContext.Session);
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
            var couponCheck = await CouponHelper.ValidateAsync(_db, maGiamGiaCode, tamTinh, cancellationToken);
            if (couponCheck.Success)
            {
                giamGia = couponCheck.Discount;
            }
            else
            {
                CartHelper.ClearCoupon(HttpContext.Session);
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
                TempData["CheckoutError"] = result.Message ?? "Không tạo được đơn hàng.";
                return Redirect("/thanh-toan");
            }

            await SaveRecentAddressAsync(uid, ten_nguoi_nhan, sdt_nguoi_nhan, tinh_thanh, quan_huyen, phuong_xa, dia_chi_giao_hang, cancellationToken);
            // OrderService đã tạo thông báo "Đơn hàng mới" cho admin khi tạo đơn, ở đây chỉ báo cho khách.
            await NotifyOrderPlacedAsync(uid, ma, ten_nguoi_nhan, tongTien, items, notifyAdmin: false, cancellationToken);

            ClearCheckoutSession();
            return AfterOrderPlaced(result.Order.OrderCode, phuong_thuc_thanh_toan);
        }
        catch (HttpRequestException exception) when (ServiceErrors.IsRejected(exception))
        {
            // OrderService vẫn chạy và từ chối dữ liệu (4xx): báo cho khách, KHÔNG chuyển sang ghi thẳng database.
            _logger.LogWarning(exception, "OrderService rejected Checkout/Place ({StatusCode}).", exception.StatusCode);
            TempData["CheckoutError"] = "Thông tin đặt hàng chưa hợp lệ nên chưa tạo được đơn. Vui lòng kiểm tra lại rồi bấm Đặt hàng.";
            return Redirect("/thanh-toan");
        }
        catch (Exception exception) when (IsOrderUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception,
                "Order API through Gateway is unavailable. Checkout/Place is using the database fallback.");
            Response.Headers["X-Order-Source"] = "DatabaseFallback";

            // Lỗi khi gọi OrderService KHÔNG có nghĩa là đơn chưa được tạo: hết thời gian chờ (OrderService chậm
            // lúc mới khởi động) hoặc lỗi sau khi đã ghi đơn thì đơn vẫn có thể nằm trong DB. Trước đây nhánh này
            // tạo luôn đơn thứ hai cùng mã (bảng don_hangs không có unique index) và trừ kho 2 lần.
            var timedOut = exception is TaskCanceledException;
            if (await OrderExistsAsync(ma, uid, waitForInFlight: timedOut, cancellationToken))
            {
                Response.Headers["X-Order-Source"] = "ApiGateway";
                await SaveRecentAddressAsync(uid, ten_nguoi_nhan, sdt_nguoi_nhan, tinh_thanh, quan_huyen, phuong_xa, dia_chi_giao_hang, cancellationToken);
                await NotifyOrderPlacedAsync(uid, ma, ten_nguoi_nhan, tongTien, items, notifyAdmin: false, cancellationToken);
                ClearCheckoutSession();
                return AfterOrderPlaced(ma, phuong_thuc_thanh_toan);
            }
            if (timedOut)
            {
                // OrderService đã nhận yêu cầu nhưng chưa trả lời: không chắc đơn có được tạo hay không,
                // nên không tạo thêm đơn dự phòng. Giữ nguyên giỏ và mã đơn: khách bấm đặt lại sẽ dùng đúng mã cũ,
                // nếu đơn trước đã vào DB thì chỉ mở lại đơn đó chứ không tạo đơn thứ hai.
                TempData["CheckoutError"] = "Hệ thống xử lý đơn hàng đang phản hồi chậm nên chưa xác nhận được đơn của bạn. " +
                    "Vui lòng kiểm tra mục Đơn hàng của tôi sau ít phút trước khi đặt lại.";
                return Redirect("/thanh-toan");
            }
            // Mã vừa sinh đã thuộc đơn của khách khác (trùng mã): đổi mã mới cho đơn dự phòng,
            // nếu không lệnh ghi bên dưới sẽ vi phạm chỉ mục duy nhất của ma_don_hang.
            if (await _db.DonHangs.AsNoTracking().AnyAsync(d => d.MaDonHang == ma, cancellationToken))
            {
                ma = OrderCode.New(DateTime.Now);
                HttpContext.Session.SetString(CheckoutCodeKey, ma);
            }
        }

        // Cùng luật với OrderService.CreateAsync: không tạo đơn cho sản phẩm đã ngừng bán/bị xóa,
        // và không chấp nhận giá trong session khác giá bán hiện tại (admin đổi giá sau khi khách mở trang).
        // Quay lại /thanh-toan: trang đó đồng bộ giỏ và báo cho khách giá/số lượng mới.
        var productIds = items.Select(i => i.SanPhamId).Distinct().ToList();
        var currentProducts = await _db.SanPhams.AsNoTracking().Include(sp => sp.BienThes)
            .Where(sp => productIds.Contains(sp.Id) && sp.IsActive && sp.DeletedAt == null)
            .ToDictionaryAsync(sp => sp.Id, cancellationToken);
        var resolvedColors = new Dictionary<int, string?>();
        foreach (var it in items)
        {
            if (!currentProducts.TryGetValue(it.SanPhamId, out var sanPham))
            {
                TempData["CheckoutError"] = $"Sản phẩm \"{it.Ten}\" đã ngừng bán. Giỏ hàng đã được cập nhật, vui lòng kiểm tra lại.";
                return Redirect("/thanh-toan");
            }
            // Giá đúng = giá bán + chênh lệch theo màu (Helpers/VariantPricing.cs).
            var variant = VariantPricing.Resolve(sanPham, it.MauSac);
            if (!variant.Ok)
            {
                TempData["CheckoutError"] = variant.Error + " Giỏ hàng đã được cập nhật, vui lòng kiểm tra lại.";
                return Redirect("/thanh-toan");
            }
            if (variant.Gia != it.Gia)
            {
                TempData["CheckoutError"] = $"Giá sản phẩm \"{it.Ten}\" đã thay đổi. Giỏ hàng đã được cập nhật, vui lòng kiểm tra lại tổng tiền.";
                return Redirect("/thanh-toan");
            }
            resolvedColors[it.Id] = variant.MauSac;
        }

        await using var fallbackTransaction = await _db.Database.BeginTransactionAsync(cancellationToken);

        // Trừ kho nguyên tử ngay tại DB: điều kiện SoLuongTon đủ hàng nằm trong WHERE
        // của UPDATE nên SQL Server tự khóa dòng trong transaction này. Nếu thiếu hàng
        // thì rollback toàn bộ, không tạo đơn/thanh toán trên phần trừ kho dở dang.
        // Gộp theo sản phẩm và trừ theo Id tăng dần (cùng thứ tự với OrderService) để 2 đơn có
        // cùng các sản phẩm nhưng khác thứ tự trong giỏ không khóa chéo nhau (deadlock).
        foreach (var line in items.GroupBy(i => i.SanPhamId).OrderBy(g => g.Key))
        {
            var sanPhamId = line.Key;
            var soLuong = line.Sum(i => i.SoLuong);
            var rowsUpdated = await _db.SanPhams
                .Where(sp => sp.Id == sanPhamId && sp.SoLuongTon >= soLuong)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(sp => sp.SoLuongTon, sp => sp.SoLuongTon - soLuong)
                    .SetProperty(sp => sp.LuotBan, sp => sp.LuotBan + soLuong), cancellationToken);
            if (rowsUpdated == 0)
            {
                await fallbackTransaction.RollbackAsync(cancellationToken);
                TempData["CheckoutError"] = $"Sản phẩm \"{line.First().Ten}\" không đủ hàng trong kho.";
                return Redirect("/thanh-toan");
            }
            // Sản phẩm có từ 2 màu: trừ thêm tồn của từng màu (Helpers/ColorStock.cs), thiếu màu nào thì hủy cả đơn.
            foreach (var colorLine in line.GroupBy(i => resolvedColors[i.Id] ?? "", StringComparer.OrdinalIgnoreCase))
            {
                if (colorLine.Key.Length == 0) continue;
                if (!await ColorStock.TryReserveAsync(_db, sanPhamId, colorLine.Key, colorLine.Sum(i => i.SoLuong), cancellationToken))
                {
                    await fallbackTransaction.RollbackAsync(cancellationToken);
                    TempData["CheckoutError"] = $"Sản phẩm \"{line.First().Ten}\" màu {colorLine.Key} không đủ hàng trong kho.";
                    return Redirect("/thanh-toan");
                }
            }
        }

        // Giữ lượt mã giảm giá bằng 1 câu UPDATE có điều kiện (cùng cách với OrderService): 2 đơn tranh
        // lượt cuối thì đơn sau rollback, không vượt số lượt tối đa.
        long? maGiamGiaId = null;
        if (giamGia > 0 && !string.IsNullOrWhiteSpace(maGiamGiaCode))
        {
            var code = maGiamGiaCode.Trim();
            var now = DateTime.Now;
            maGiamGiaId = await _db.MaGiamGias.Where(m => m.MaCode == code).Select(m => (long?)m.Id).FirstOrDefaultAsync(cancellationToken);
            var claimed = maGiamGiaId == null ? 0 : await _db.MaGiamGias
                .Where(m => m.Id == maGiamGiaId && (m.SoLanSuDungToiDa == null || m.SoLanDaDung < m.SoLanSuDungToiDa))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(m => m.SoLanDaDung, m => m.SoLanDaDung + 1)
                    .SetProperty(m => m.UpdatedAt, now), cancellationToken);
            if (claimed == 0)
            {
                await fallbackTransaction.RollbackAsync(cancellationToken);
                CartHelper.ClearCoupon(HttpContext.Session);
                TempData["CheckoutError"] = $"Mã giảm giá {code} vừa hết lượt sử dụng nên đã được gỡ. Vui lòng kiểm tra lại tổng tiền.";
                return Redirect("/thanh-toan");
            }
        }

        var don = new DonHang
        {
            MaDonHang = ma,
            TaiKhoanId = uid,
            MaGiamGiaId = maGiamGiaId, // cần để hủy đơn trả lại lượt mã (OrderStock.ReleaseCouponAndPaymentAsync)
            TenNguoiNhan = ten_nguoi_nhan,
            SdtNguoiNhan = sdt_nguoi_nhan,
            EmailNguoiNhan = email ?? User.FindFirstValue(ClaimTypes.Email),
            DiaChiGiaoHang = dia_chi_giao_hang,
            TinhThanh = tinh_thanh,
            QuanHuyen = quan_huyen,
            PhuongXa = phuong_xa,
            TamTinh = tamTinh,
            PhiShip = phi_ship,
            GiamGia = giamGia,
            TongTien = tongTien,
            PhuongThucThanhToan = phuong_thuc_thanh_toan ?? "cod",
            TrangThaiThanhToan = "chua_thanh_toan",
            TrangThaiDonHang = "cho_xac_nhan",
            GhiChu = ghi_chu,
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now,
        };
        _db.DonHangs.Add(don);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Request song song cùng mã đã tạo đơn trước (chỉ mục duy nhất của ma_don_hang chặn lần ghi này):
            // rollback trả lại kho đã trừ ở trên, mở lại đơn đã có thay vì báo lỗi.
            // ChangeTracker.Clear để các lần SaveChanges sau không ghi lại đơn vừa thất bại.
            await fallbackTransaction.RollbackAsync(cancellationToken);
            _db.ChangeTracker.Clear();
            if (!await OrderExistsAsync(ma, uid, waitForInFlight: false, cancellationToken))
                throw;
            ClearCheckoutSession();
            return AfterOrderPlaced(ma, phuong_thuc_thanh_toan);
        }

        foreach (var it in items)
        {
            _db.ChiTietDonHangs.Add(new ChiTietDonHang
            {
                DonHangId = don.Id, SanPhamId = it.SanPhamId, TenSanPham = it.Ten,
                AnhSanPham = it.Anh, MauSac = resolvedColors[it.Id], SoLuong = it.SoLuong,
                DonGia = it.Gia, ThanhTien = it.ThanhTien,
                CreatedAt = DateTime.Now, UpdatedAt = DateTime.Now,
            });
        }

        // Lưu thanh toán
        _db.ThanhToans.Add(new ThanhToan
        {
            DonHangId = don.Id, CongThanhToan = don.PhuongThucThanhToan, SoTien = tongTien,
            TrangThai = "pending", CreatedAt = DateTime.Now, UpdatedAt = DateTime.Now,
        });

        await _db.SaveChangesAsync();
        await fallbackTransaction.CommitAsync(cancellationToken);

        await SaveRecentAddressAsync(uid, ten_nguoi_nhan, sdt_nguoi_nhan, tinh_thanh, quan_huyen, phuong_xa, dia_chi_giao_hang, cancellationToken);
        // Fallback không đi qua OrderService nên WebMvc tự báo đơn mới cho admin.
        await NotifyOrderPlacedAsync(uid, ma, ten_nguoi_nhan, tongTien, items, notifyAdmin: true, cancellationToken);

        ClearCheckoutSession();
        return AfterOrderPlaced(ma, phuong_thuc_thanh_toan);
    }

    private const string CheckoutCodeKey = "CheckoutOrderCode";

    // Cấp mã đơn cho trang thanh toán. Giữ mã cũ trong session nếu mã đó chưa thành đơn: tải lại trang
    // hoặc mở nhiều tab vẫn dùng chung một mã, nên bấm đặt ở đâu cũng chỉ ra một đơn.
    private async Task<string> IssueCheckoutCodeAsync(CancellationToken cancellationToken)
    {
        var current = HttpContext.Session.GetString(CheckoutCodeKey);
        if (!string.IsNullOrEmpty(current)
            && !await _db.DonHangs.AsNoTracking().AnyAsync(d => d.MaDonHang == current, cancellationToken))
            return current;

        var code = OrderCode.New(DateTime.Now);
        HttpContext.Session.SetString(CheckoutCodeKey, code);
        return code;
    }

    // Đặt xong: xóa giỏ, mã giảm giá và mã đơn đã dùng.
    private void ClearCheckoutSession()
    {
        CartHelper.SaveCart(HttpContext.Session, new List<CartItem>());
        CartHelper.ClearCoupon(HttpContext.Session);
        HttpContext.Session.Remove(CheckoutCodeKey);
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
    // notifyAdmin: chỉ bật ở nhánh fallback; khi tạo đơn qua Gateway, OrderService đã báo admin,
    // bật thêm ở đây sẽ sinh 2 thông báo "Đơn hàng mới" cho cùng một đơn.
    private async Task NotifyOrderPlacedAsync(
        long uid, string ma, string tenNguoiNhan, decimal tongTien, List<CartItem> items,
        bool notifyAdmin, CancellationToken cancellationToken)
    {
        HttpContext.RequestServices.GetService<OrderMailer>()?.Queue(ma, OrderMailKind.Placed);
        var firstImage = items.Select(i => i.Anh).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a));
        var itemSummary = items.Count == 1
            ? items[0].Ten
            : $"{items[0].Ten} và {items.Count - 1} sản phẩm khác";

        if (notifyAdmin)
        {
            _db.ThongBaos.Add(new ThongBao
            {
                DoiTuong = "admin", Loai = "don_hang", TieuDe = "Đơn hàng mới " + ma,
                NoiDung = $"Khách {tenNguoiNhan} vừa đặt đơn {ma} trị giá {ViewHelpers.Vnd(tongTien)}.",
                Link = "/admin/don-hang", DaDoc = false, CreatedAt = DateTime.Now,
            });
        }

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

    // Đơn QR/MoMo chuyển sang trang thanh toán QR mô phỏng (ThanhToanQrController), đơn COD tới trang đặt hàng thành công.
    private IActionResult AfterOrderPlaced(string orderCode, string? paymentMethod) =>
        Redirect(ViewHelpers.UsesQrPayment(paymentMethod) ? "/thanh-toan/qr/" + orderCode : "/don-hang/thanh-cong/" + orderCode);

    // Đơn với mã này đã có trong DB chưa. waitForInFlight: OrderService có thể còn đang chạy transaction tạo đơn
    // (WebMvc hết thời gian chờ trước), nên kiểm tra lại vài lần trong khoảng 10 giây.
    // So cả chủ đơn: nếu mã trùng với đơn của khách khác thì KHÔNG được coi là đơn của khách này
    // (trước đây khách thứ hai sẽ bị báo "đặt thành công" bằng đơn của người khác và mất giỏ hàng).
    private async Task<bool> OrderExistsAsync(string orderCode, long uid, bool waitForInFlight, CancellationToken cancellationToken)
    {
        var attempts = waitForInFlight ? 10 : 1;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            if (attempt > 0) await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            if (await _db.DonHangs.AsNoTracking().AnyAsync(d => d.MaDonHang == orderCode && d.TaiKhoanId == uid, cancellationToken))
                return true;
        }
        return false;
    }

    private static bool IsOrderUnavailable(Exception exception, CancellationToken cancellationToken) =>
        ServiceErrors.IsUnavailable(exception, cancellationToken);
}
