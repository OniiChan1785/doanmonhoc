using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Admin;
using YukiGamingStore.Integrations.Catalog;
using YukiGamingStore.Integrations.Coupons;
using YukiGamingStore.Integrations.Payments;
using YukiGamingStore.Integrations.Users;
using YukiGamingStore.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Controllers;

[Authorize(Roles = StaffAccess.AdminRoles)] // nhân viên chỉ mở được một số trang, xem StaffAccess
[StaffAccessFilter]
[AdminServiceUnavailableFilter] // sản phẩm/đơn hàng đọc-ghi qua API; service tắt thì báo 503
[Route("admin")]
public class AdminController : Controller
{
    private readonly YukiDbContext _db;
    private readonly IWebHostEnvironment _env;
    private readonly IEmailSender _emailSender;
    private readonly ILogger<AdminController> _logger;
    private readonly ICouponApiClient _coupons;
    private readonly IPaymentApiClient _payments;
    private readonly IUserApiClient _users;
    private readonly IStockApiClient _stock;
    private readonly AdminCatalogApiClient _catalog;
    private readonly AdminOrderApiClient _orders;
    public AdminController(YukiDbContext db, IWebHostEnvironment env, IEmailSender emailSender, ILogger<AdminController> logger, ICouponApiClient coupons, IPaymentApiClient payments, IUserApiClient users, IStockApiClient stock,
        AdminCatalogApiClient catalog, AdminOrderApiClient orders)
    {
        _coupons = coupons;
        _payments = payments;
        _users = users;
        _stock = stock;
        _catalog = catalog;
        _orders = orders;
        _db = db;
        _env = env;
        _emailSender = emailSender;
        _logger = logger;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(string? range, CancellationToken cancellationToken) =>
        View(await BuildDashboardAsync(NormalizeDashboardRange(range), cancellationToken));

    // Trang Dashboard gọi lại định kỳ để tự cập nhật số liệu mà không cần tải lại trang.
    [HttpGet("dashboard-data")]
    public async Task<IActionResult> DashboardData(string? range, CancellationToken cancellationToken) =>
        Json(await BuildDashboardAsync(NormalizeDashboardRange(range), cancellationToken));

    internal const int LowStockThreshold = 5;

    private static string NormalizeDashboardRange(string? range) =>
        range is "7d" or "30d" or "90d" or "12m" ? range : "30d";

    private sealed record OrderSnapshot(DateTime CreatedAt, string Status, decimal Total);

    private async Task<DashboardModel> BuildDashboardAsync(string range, CancellationToken cancellationToken)
    {
        var today = DateTime.Today;
        var end = today.AddDays(1);
        var monthly = range == "12m";
        var from = monthly
            ? new DateTime(today.Year, today.Month, 1).AddMonths(-11)
            : today.AddDays(1 - range switch { "7d" => 7, "90d" => 90, _ => 30 });
        // Kỳ trước dài bằng kỳ đang xem và nằm ngay trước nó, để so sánh tăng/giảm.
        var previousFrom = monthly ? from.AddMonths(-12) : from - (end - from);

        // Số liệu đơn lấy từ OrderService, số sản phẩm từ CatalogService (database riêng của từng service).
        var data = await _orders.DashboardAsync(from, end, previousFrom, cancellationToken);
        var productStats = await _catalog.ProductStatsAsync(LowStockThreshold, cancellationToken);
        var orders = data.Snapshots.Select(x => new OrderSnapshot(x.CreatedAt, x.Status, x.Total)).ToList();
        var current = orders.Where(x => x.CreatedAt >= from).ToList();
        var previous = orders.Where(x => x.CreatedAt < from).ToList();

        static decimal Revenue(List<OrderSnapshot> list) => list.Where(x => x.Status == "da_giao").Sum(x => x.Total);
        static decimal AverageOrder(List<OrderSnapshot> list)
        {
            var delivered = list.Where(x => x.Status == "da_giao").ToList();
            return delivered.Count == 0 ? 0 : Math.Round(delivered.Average(x => x.Total));
        }

        // Khách mới đếm ở UserService (database riêng). UserService không phản hồi thì hiện 0, phần còn lại vẫn chạy.
        int newCustomers = 0, previousCustomers = 0;
        try
        {
            newCustomers = await _users.CountCustomersAsync(from, end, cancellationToken);
            previousCustomers = await _users.CountCustomersAsync(previousFrom, from, cancellationToken);
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning(exception, "UserService unavailable: new-customer KPI shows 0.");
        }

        var buckets = monthly
            ? Enumerable.Range(0, 12).Select(i => (Label: from.AddMonths(i).ToString("MM/yy"), Start: from.AddMonths(i), End: from.AddMonths(i + 1))).ToList()
            : Enumerable.Range(0, (end - from).Days).Select(i => (Label: from.AddDays(i).ToString("dd/MM"), Start: from.AddDays(i), End: from.AddDays(i + 1))).ToList();

        var statusCounts = data.StatusCounts;
        var topProducts = data.TopProducts;
        var recentOrders = data.Recent;
        await UserLookup.FillAsync(HttpContext, recentOrders, x => x.TaiKhoanId, (x, user) => x.TaiKhoan = user);

        return new DashboardModel(
            Range: range,
            GeneratedAt: DateTime.Now,
            Revenue: Kpi(Revenue(current), Revenue(previous)),
            Orders: Kpi(current.Count, previous.Count),
            AverageOrder: Kpi(AverageOrder(current), AverageOrder(previous)),
            NewCustomers: Kpi(newCustomers, previousCustomers),
            Todo: new DashboardTodo(
                PendingOrders: statusCounts.GetValueOrDefault("cho_xac_nhan"),
                PendingRefunds: await _db.YeuCauHoanTras.CountAsync(x => x.TrangThai == "cho_duyet", cancellationToken),
                UnhandledContacts: await _db.LienHes.CountAsync(x => !x.DaXuLy, cancellationToken),
                LowStock: productStats.LowStock),
            ChartLabels: buckets.Select(b => b.Label).ToList(),
            ChartRevenue: buckets.Select(b => current.Where(o => o.Status == "da_giao" && o.CreatedAt >= b.Start && o.CreatedAt < b.End).Sum(o => o.Total)).ToList(),
            ChartOrders: buckets.Select(b => current.Count(o => o.CreatedAt >= b.Start && o.CreatedAt < b.End)).ToList(),
            Statuses: OrderStock.Statuses.Select(s => new DashboardStatus(s, ViewHelpers.StatusText(s), statusCounts.GetValueOrDefault(s))).ToList(),
            TopProducts: topProducts.Select(p => new DashboardProduct(p.Id, p.Name ?? "", ViewHelpers.Asset(p.Image), p.Quantity, p.Revenue)).ToList(),
            RecentOrders: recentOrders.Select(o => new DashboardOrder(o.Id, o.MaDonHang, o.TaiKhoan?.HoTen ?? o.TenNguoiNhan, o.TongTien,
                o.TrangThaiDonHang, ViewHelpers.StatusText(o.TrangThaiDonHang), o.CreatedAt)).ToList(),
            TotalRevenue: data.TotalRevenue,
            TotalOrders: statusCounts.Values.Sum(),
            ProductCount: productStats.ProductCount,
            LatestOrderId: recentOrders.Count > 0 ? recentOrders[0].Id : 0);
    }

    // % thay đổi so với kỳ trước; null khi kỳ trước bằng 0 (không chia được, giao diện ghi "mới").
    private static DashboardKpi Kpi(decimal value, decimal previous) =>
        new(value, previous, previous == 0 ? null : Math.Round((value - previous) / previous * 100, 1));

    [HttpGet("doanh-thu")]
    public async Task<IActionResult> DoanhThu(int? year)
    {
        var selectedYear = year ?? DateTime.Now.Year;
        var orders = await _orders.DeliveredInYearAsync(selectedYear, HttpContext.RequestAborted);

        ViewBag.Year = selectedYear;
        ViewBag.Months = Enumerable.Range(1, 12)
            .Select(m => new RevenuePoint($"T{m}", orders.Where(x => x.CreatedAt!.Value.Month == m).Sum(x => x.TongTien), orders.Count(x => x.CreatedAt!.Value.Month == m)))
            .ToList();
        ViewBag.Total = orders.Sum(x => x.TongTien);
        ViewBag.CompletedOrders = orders.Count;
        try
        {
            ViewBag.Users = await _users.CountCustomersAsync(null, null, HttpContext.RequestAborted);
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, HttpContext.RequestAborted))
        {
            _logger.LogWarning(exception, "UserService unavailable: customer count is not shown.");
            ViewBag.Users = "—";
        }
        return View();
    }

    // Xuất Excel doanh thu 12 tháng của năm đang xem (cùng số liệu trang Doanh thu: đơn đã giao, theo ngày đặt).
    [HttpGet("doanh-thu/xuat-excel")]
    public async Task<IActionResult> DoanhThuExcel(int? year, CancellationToken cancellationToken)
    {
        var selectedYear = year ?? DateTime.Now.Year;
        var orders = await _orders.DeliveredInYearAsync(selectedYear, cancellationToken);
        return File(ExcelExport.Revenue(selectedYear, orders), ExcelExport.ContentType, $"doanh-thu-{selectedYear}.xlsx");
    }

    // Xuất Excel tồn kho: mỗi sản phẩm một dòng + sheet tồn theo màu.
    [HttpGet("san-pham/xuat-excel")]
    public async Task<IActionResult> SanPhamExcel(CancellationToken cancellationToken)
    {
        var products = (await _catalog.ProductsAsync(cancellationToken: cancellationToken)).OrderBy(x => x.Ten).ToList();
        return File(ExcelExport.Products(products), ExcelExport.ContentType, $"ton-kho-{DateTime.Now:yyyyMMdd-HHmm}.xlsx");
    }

    [HttpGet("thong-bao")]
    public async Task<IActionResult> ThongBaoList()
    {
        var items = await _db.ThongBaos
            .Where(x => x.DoiTuong == "admin")
            .OrderByDescending(x => x.CreatedAt)
            .Take(50)
            .ToListAsync();
        return View(items);
    }

    [HttpGet("thong-bao/{id:long}")]
    public async Task<IActionResult> ThongBaoOpen(long id)
    {
        var item = await _db.ThongBaos.FindAsync(id);
        if (item != null && !item.DaDoc)
        {
            item.DaDoc = true;
            await _db.SaveChangesAsync();
        }
        return Redirect(string.IsNullOrWhiteSpace(item?.Link) ? "/admin/thong-bao" : item.Link);
    }

    [HttpPost("thong-bao/doc-het")]
    public async Task<IActionResult> ThongBaoMarkAllRead()
    {
        var unread = await _db.ThongBaos.Where(x => x.DoiTuong == "admin" && !x.DaDoc).ToListAsync();
        foreach (var item in unread) item.DaDoc = true;
        await _db.SaveChangesAsync();
        return Redirect("/admin/thong-bao");
    }

    [HttpGet("tim-kiem")]
    public async Task<IActionResult> TimKiem(string? q)
    {
        q = q?.Trim() ?? "";
        ViewBag.Query = q;
        if (string.IsNullOrWhiteSpace(q))
        {
            ViewBag.SanPhams = new List<SanPham>();
            ViewBag.DonHangs = new List<DonHang>();
            ViewBag.TaiKhoans = new List<TaiKhoan>();
            return View();
        }

        ViewBag.SanPhams = await _catalog.ProductsAsync(q, 8, cancellationToken: HttpContext.RequestAborted);

        var donHangs = await _orders.ListAsync(query: q, take: 8, cancellationToken: HttpContext.RequestAborted);
        await UserLookup.FillAsync(HttpContext, donHangs, x => x.TaiKhoanId, (x, user) => x.TaiKhoan = user);
        ViewBag.DonHangs = donHangs;

        // Tài khoản tìm ở UserService (database riêng); không phản hồi thì để trống phần này.
        try
        {
            ViewBag.TaiKhoans = (await _users.ListAsync(q, 8, HttpContext.RequestAborted)).Select(x => x.ToModel()).ToList();
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, HttpContext.RequestAborted))
        {
            _logger.LogWarning(exception, "UserService unavailable: account search is skipped.");
            ViewBag.TaiKhoans = new List<TaiKhoan>();
        }

        return View();
    }

    [HttpGet("san-pham")]
    public async Task<IActionResult> SanPham(string? q)
    {
        ViewBag.Query = q;
        return View(await _catalog.ProductsAsync(q, cancellationToken: HttpContext.RequestAborted));
    }

    [HttpGet("san-pham/them")]
    public async Task<IActionResult> SanPhamCreate()
    {
        await LoadProductFormData();
        ViewBag.FormAction = "/admin/san-pham";
        ViewBag.FormTitle = "Thêm sản phẩm";
        ViewBag.ImagePath = "";
        return View("SanPhamForm", new SanPham { IsActive = true, IsHot = false, IsSale = false, NgayTao = DateTime.Now });
    }

    [HttpPost("san-pham")]
    public async Task<IActionResult> StoreSanPham(SanPham input, string? imagePath, List<IFormFile>? hinhAnh, List<ProductVariantInput>? variants)
    {
        // Slug là string không-null nên MVC ngầm coi là bắt buộc; form ghi "tự sinh nếu trống"
        // nên bỏ lỗi đó đi, slug được tạo từ tên ở dưới.
        ModelState.Remove(nameof(Models.SanPham.Slug));
        var error = ProductFormError(input, variants);
        if (error != null)
        {
            await LoadProductFormData();
            ViewBag.Error = error;
            ViewBag.FormAction = "/admin/san-pham";
            ViewBag.FormTitle = "Thêm sản phẩm";
            ViewBag.ImagePath = imagePath ?? "";
            ViewBag.Variants = variants ?? new List<ProductVariantInput>();
            return View("SanPhamForm", input);
        }

        // Sản phẩm thuộc database của CatalogService: lưu file ảnh ở WebMvc (wwwroot) rồi gửi đường dẫn qua API.
        input.Slug = NormalizeSlug(input.Slug, input.Ten);
        var uploaded = await StoreUploadedImages(hinhAnh);
        var result = await SaveProductViaApiAsync(null, input, variants, imagePath, uploaded, null, null);
        if (!result.Success)
        {
            DeleteImageFiles(uploaded);
            await LoadProductFormData();
            ViewBag.Error = result.Message;
            ViewBag.FormAction = "/admin/san-pham";
            ViewBag.FormTitle = "Thêm sản phẩm";
            ViewBag.ImagePath = imagePath ?? "";
            ViewBag.Variants = variants ?? new List<ProductVariantInput>();
            return View("SanPhamForm", input);
        }
        TempData["AdminMsg"] = "Đã thêm sản phẩm mới.";
        return Redirect("/admin/san-pham");
    }

    internal const decimal MaxPrice = 9_999_999_999m;
    internal const int MaxStock = 1_000_000;

    // Sản phẩm 2ND: cùng luật giá/tồn kho với sản phẩm thường, độ dài theo cột trong bảng san_pham_2nd.
    private string? Product2ndFormError(SanPham2nd input)
    {
        foreach (var key in new[] { nameof(input.Slug), nameof(input.AnhChinh) }) ModelState.Remove(key);
        var numberError = new[] { nameof(input.GiaBan), nameof(input.GiaGoc), nameof(input.SoLuongTon) }
            .Any(key => ModelState.TryGetValue(key, out var entry) && entry.Errors.Count > 0);
        if (numberError) return "Giá hoặc tồn kho không hợp lệ.";
        if (string.IsNullOrWhiteSpace(input.Ten) || input.Ten.Length > 255) return "Tên sản phẩm phải từ 1 đến 255 ký tự.";
        if (string.IsNullOrWhiteSpace(input.DanhMucSlug) || input.DanhMucSlug.Length > 80) return "Mã danh mục phải từ 1 đến 80 ký tự.";
        if (string.IsNullOrWhiteSpace(input.DanhMucTen) || input.DanhMucTen.Length > 120) return "Tên danh mục phải từ 1 đến 120 ký tự.";
        if (input.ThuongHieu?.Length > 120 || input.TinhTrang?.Length > 120) return "Thương hiệu và tình trạng tối đa 120 ký tự.";
        if (input.KichThuoc?.Length > 100 || input.MauSac?.Length > 100) return "Kích thước và màu sắc tối đa 100 ký tự.";
        if (input.MoTaNgan?.Length > 500) return "Mô tả ngắn tối đa 500 ký tự.";
        if (input.Tag?.Length > 80) return "Nhãn (tag) tối đa 80 ký tự.";
        if (input.GiaBan <= 0) return "Giá bán phải lớn hơn 0.";
        if (input.GiaGoc < 0 || input.SoLuongTon < 0) return "Giá và tồn kho không được âm.";
        if (input.GiaBan > MaxPrice || input.GiaGoc > MaxPrice) return $"Giá tối đa {ViewHelpers.Vnd(MaxPrice)}.";
        return input.SoLuongTon > MaxStock ? $"Tồn kho tối đa {MaxStock:N0}." : null;
    }

    private string? ProductFormError(SanPham input, List<ProductVariantInput>? variants)
    {
        if (!ModelState.IsValid)
        {
            var fields = ModelState.Where(kv => kv.Value!.Errors.Count > 0).Select(kv => kv.Key switch
            {
                nameof(Models.SanPham.Ten) => "tên sản phẩm",
                nameof(Models.SanPham.DanhMucId) => "danh mục",
                nameof(Models.SanPham.GiaBan) => "giá bán",
                nameof(Models.SanPham.GiaGoc) => "giá gốc",
                nameof(Models.SanPham.SoLuongTon) => "tồn kho",
                nameof(Models.SanPham.DiemDanhGia) => "điểm đánh giá",
                nameof(Models.SanPham.SoLuongDanhGia) => "số lượt đánh giá",
                _ => kv.Key
            });
            return "Vui lòng kiểm tra lại: " + string.Join(", ", fields.Distinct()) + ".";
        }
        if (string.IsNullOrWhiteSpace(input.Ten) || input.Ten.Length > 255) return "Tên sản phẩm phải từ 1 đến 255 ký tự.";
        if (input.Tag?.Length > 80) return "Nhãn (tag) tối đa 80 ký tự.";
        if (input.DiemDanhGia is < 0 or > 5) return "Điểm đánh giá phải từ 0 đến 5.";
        if (input.SoLuongDanhGia < 0) return "Số lượt đánh giá không được âm.";
        // Danh mục/thương hiệu có tồn tại hay không do CatalogService kiểm tra khi lưu.
        if (input.DanhMucId <= 0) return "Vui lòng chọn danh mục.";
        if (input.GiaBan > MaxPrice || input.GiaGoc > MaxPrice) return $"Giá tối đa {ViewHelpers.Vnd(MaxPrice)}.";
        if (input.SoLuongTon > MaxStock) return $"Tồn kho tối đa {MaxStock:N0}.";
        if (input.GiaBan < 0 || input.SoLuongTon < 0 || input.GiaGoc < 0) return "Giá và tồn kho không được âm.";
        if (input.GiaBan <= 0) return "Giá bán phải lớn hơn 0.";
        // Giá mỗi màu = giá bán + phụ thu. Phụ thu được âm (màu rẻ hơn) nhưng kết quả phải > 0,
        // không thì màu đó bán 0đ hoặc kéo tổng tiền đơn xuống. Kiểm cả màu đang tắt vì có thể bật lại.
        var badVariant = (variants ?? new List<ProductVariantInput>())
            .Where(v => !string.IsNullOrWhiteSpace(v.TenBienThe))
            .FirstOrDefault(v => input.GiaBan + v.GiaChenhLech <= 0);
        if (badVariant != null)
            return $"Giá sau phụ thu của màu \"{badVariant.TenBienThe!.Trim()}\" phải lớn hơn 0 (giá bán {ViewHelpers.Vnd(input.GiaBan)}, phụ thu {ViewHelpers.Vnd(badVariant.GiaChenhLech)}).";
        var named = (variants ?? new List<ProductVariantInput>()).Where(v => !string.IsNullOrWhiteSpace(v.TenBienThe)).ToList();
        if (named.Any(v => v.SoLuongTon < 0 || v.SoLuongTon > MaxStock))
            return $"Tồn kho của mỗi màu phải từ 0 đến {MaxStock:N0}.";
        var duplicate = named.GroupBy(v => v.TenBienThe!.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (duplicate != null)
            return $"Màu \"{duplicate.Key}\" bị trùng tên: mỗi màu cần một tên riêng để giữ tồn kho riêng.";
        var activeStock = named.Where(v => v.IsActive).Sum(v => (long)v.SoLuongTon);
        if (YukiGamingStore.Shared.ColorStockRules.IsTracked(named.Count(v => v.IsActive)) && activeStock > MaxStock)
            return $"Tổng tồn kho các màu tối đa {MaxStock:N0}.";
        return null;
    }

    [HttpGet("san-pham/{id:long}/sua")]
    public async Task<IActionResult> SanPhamEdit(long id)
    {
        var item = await _catalog.ProductAsync(id, HttpContext.RequestAborted);
        if (item == null) return NotFound();
        await LoadProductFormData();
        ViewBag.FormAction = $"/admin/san-pham/{id}";
        ViewBag.FormTitle = "Sửa sản phẩm";
        ViewBag.ImagePath = item.HinhAnhs.OrderByDescending(x => x.IsMain).ThenBy(x => x.ThuTu).FirstOrDefault()?.DuongDan ?? "";
        ViewBag.Variants = item.BienThes
            .OrderBy(x => x.Id)
            .Select(x => new ProductVariantInput
            {
                Id = x.Id,
                TenBienThe = x.TenBienThe,
                MaHex = x.MaHex,
                HinhAnhId = x.HinhAnhId,
                GiaChenhLech = x.GiaChenhLech,
                SoLuongTon = x.SoLuongTon,
                IsActive = x.IsActive
            })
            .ToList();
        return View("SanPhamForm", item);
    }

    [HttpPost("san-pham/{id:long}")]
    public async Task<IActionResult> UpdateSanPham(long id, SanPham input, string? imagePath, List<IFormFile>? hinhAnh, List<long>? xoaAnh, List<ProductVariantInput>? variants, long? anhChinhId, int? tonBanDau)
    {
        ModelState.Remove(nameof(Models.SanPham.Slug));
        var error = ProductFormError(input, variants);
        if (error != null)
        {
            TempData["AdminError"] = error;
            return Redirect($"/admin/san-pham/{id}/sua");
        }

        input.Slug = NormalizeSlug(input.Slug, input.Ten);
        var uploaded = await StoreUploadedImages(hinhAnh);
        var result = await SaveProductViaApiAsync(id, input, variants, imagePath, uploaded, xoaAnh, anhChinhId, tonBanDau);
        if (!result.Success)
        {
            DeleteImageFiles(uploaded);
            if (result.NotFound) return NotFound();
            TempData["AdminError"] = result.Message;
            return Redirect($"/admin/san-pham/{id}/sua");
        }
        DeleteImageFiles(result.RemovedImages); // ảnh đã bỏ khỏi sản phẩm: xóa file trong wwwroot
        TempData["AdminMsg"] = "Đã cập nhật sản phẩm.";
        return Redirect("/admin/san-pham");
    }

    [HttpPost("san-pham/{id:long}/xoa")]
    public async Task<IActionResult> DeleteSanPham(long id)
    {
        await _catalog.DeleteProductAsync(id, HttpContext.RequestAborted);
        TempData["AdminMsg"] = "Đã xóa sản phẩm khỏi danh sách.";
        return Redirect("/admin/san-pham");
    }

    [HttpPost("san-pham/{id}/trang-thai")]
    public async Task<IActionResult> ToggleSanPham(long id)
    {
        await _catalog.ToggleProductAsync(id, HttpContext.RequestAborted);
        return Redirect("/admin/san-pham");
    }

    [HttpGet("san-pham-2nd")]
    public async Task<IActionResult> SanPham2nd(string? q)
    {
        ViewBag.Query = q;
        return View(await _catalog.SecondHandAsync(q, HttpContext.RequestAborted));
    }

    [HttpGet("san-pham-2nd/them")]
    public IActionResult SanPham2ndCreate()
    {
        ViewBag.FormAction = "/admin/san-pham-2nd";
        ViewBag.FormTitle = "Thêm sản phẩm 2ND";
        ViewBag.ExistingImages = new List<string>();
        return View("SanPham2ndForm", new SanPham2nd { IsActive = true, NgayTao = DateTime.Now });
    }

    [HttpPost("san-pham-2nd")]
    public async Task<IActionResult> StoreSanPham2nd(SanPham2nd input, List<IFormFile>? hinhAnh)
    {
        // Dữ liệu sai thì không lưu ảnh lên đĩa, tránh để lại file mồ côi.
        var error = Product2ndFormError(input);
        var uploaded = error != null ? new List<string>() : await StoreUploadedImages2nd(hinhAnh);
        if (error != null || uploaded.Count == 0)
        {
            ViewBag.Error = error ?? "Vui lòng tải lên ít nhất 1 ảnh (JPG, PNG, WEBP hoặc GIF).";
            ViewBag.FormAction = "/admin/san-pham-2nd";
            ViewBag.FormTitle = "Thêm sản phẩm 2ND";
            ViewBag.ExistingImages = new List<string>();
            return View("SanPham2ndForm", input);
        }

        // Lưu qua API của CatalogService (database riêng); slug trùng thì CatalogService thêm -2, -3...
        input.Id = 0;
        input.Slug = NormalizeSlug(input.Slug, input.Ten);
        input.AnhChinh = uploaded[0];
        input.AnhPhu = uploaded.Count > 1 ? string.Join("|", uploaded.Skip(1)) : null;
        var saved = await _catalog.SaveSecondHandAsync(null, input, HttpContext.RequestAborted);
        if (!saved.Success)
        {
            DeleteImageFiles(uploaded);
            ViewBag.Error = saved.Message;
            ViewBag.FormAction = "/admin/san-pham-2nd";
            ViewBag.FormTitle = "Thêm sản phẩm 2ND";
            ViewBag.ExistingImages = new List<string>();
            return View("SanPham2ndForm", input);
        }
        TempData["AdminMsg"] = "Đã thêm sản phẩm 2ND.";
        return Redirect("/admin/san-pham-2nd");
    }

    [HttpGet("san-pham-2nd/{id:long}/sua")]
    public async Task<IActionResult> SanPham2ndEdit(long id)
    {
        var item = await _catalog.SecondHandItemAsync(id, HttpContext.RequestAborted);
        if (item == null) return NotFound();
        ViewBag.FormAction = $"/admin/san-pham-2nd/{id}";
        ViewBag.FormTitle = "Sửa sản phẩm 2ND";
        ViewBag.ExistingImages = GalleryPaths(item.AnhChinh, item.AnhPhu);
        return View("SanPham2ndForm", item);
    }

    [HttpPost("san-pham-2nd/{id:long}")]
    public async Task<IActionResult> UpdateSanPham2nd(long id, SanPham2nd input, List<IFormFile>? hinhAnh, List<string>? xoaAnh, string? anhChinhPath)
    {
        var item = await _catalog.SecondHandItemAsync(id, HttpContext.RequestAborted);
        if (item == null) return NotFound();

        var remaining = GalleryPaths(item.AnhChinh, item.AnhPhu)
            .Where(path => xoaAnh == null || !xoaAnh.Contains(path))
            .ToList();
        var error = Product2ndFormError(input);
        var uploaded = error != null ? new List<string>() : await StoreUploadedImages2nd(hinhAnh);
        var finalImages = remaining.Concat(uploaded).ToList();
        if (!string.IsNullOrWhiteSpace(anhChinhPath) && finalImages.Remove(anhChinhPath))
            finalImages.Insert(0, anhChinhPath);
        if (error != null || finalImages.Count == 0)
        {
            ViewBag.Error = error ?? "Vui lòng giữ lại ít nhất 1 ảnh.";
            ViewBag.FormAction = $"/admin/san-pham-2nd/{id}";
            ViewBag.FormTitle = "Sửa sản phẩm 2ND";
            ViewBag.ExistingImages = remaining;
            return View("SanPham2ndForm", item);
        }

        item.Ten = input.Ten;
        item.Slug = NormalizeSlug(input.Slug, input.Ten);
        item.DanhMucSlug = input.DanhMucSlug;
        item.DanhMucTen = input.DanhMucTen;
        item.ThuongHieu = input.ThuongHieu;
        item.MoTaNgan = input.MoTaNgan;
        item.MoTaDayDu = input.MoTaDayDu;
        item.GiaBan = input.GiaBan;
        item.GiaGoc = input.GiaGoc;
        item.SoLuongTon = input.SoLuongTon;
        item.TinhTrang = input.TinhTrang;
        item.KichThuoc = input.KichThuoc;
        item.MauSac = input.MauSac;
        item.Tag = input.Tag;
        item.AnhChinh = finalImages[0];
        item.AnhPhu = finalImages.Count > 1 ? string.Join("|", finalImages.Skip(1)) : null;
        item.IsActive = input.IsActive;
        var saved = await _catalog.SaveSecondHandAsync(id, item, HttpContext.RequestAborted);
        if (!saved.Success)
        {
            DeleteImageFiles(uploaded);
            if (saved.NotFound) return NotFound();
            ViewBag.Error = saved.Message;
            ViewBag.FormAction = $"/admin/san-pham-2nd/{id}";
            ViewBag.FormTitle = "Sửa sản phẩm 2ND";
            ViewBag.ExistingImages = remaining;
            return View("SanPham2ndForm", item);
        }
        TempData["AdminMsg"] = "Đã cập nhật sản phẩm 2ND.";
        return Redirect("/admin/san-pham-2nd");
    }

    private static List<string> GalleryPaths(string? anhChinh, string? anhPhu)
    {
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(anhChinh)) list.Add(anhChinh);
        if (!string.IsNullOrWhiteSpace(anhPhu))
            list.AddRange(anhPhu.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return list.Distinct().ToList();
    }

    private async Task<List<string>> StoreUploadedImages2nd(List<IFormFile>? files)
    {
        var saved = new List<string>();
        if (files == null || files.Count == 0) return saved;

        var uploadDir = Path.Combine(_env.WebRootPath, "uploads", "products-2nd");
        Directory.CreateDirectory(uploadDir);

        foreach (var file in files)
        {
            if (!UploadHelper.TryGetImageExtension(file, out var ext)) continue;
            var fileName = $"{DateTime.Now:yyyyMMddHHmmssfff}_{Guid.NewGuid():N}{ext}";
            var absolutePath = Path.Combine(uploadDir, fileName);
            await using (var stream = System.IO.File.Create(absolutePath))
            {
                await file.CopyToAsync(stream);
            }
            saved.Add($"uploads/products-2nd/{fileName}");
        }

        return saved;
    }

    [HttpPost("san-pham-2nd/{id:long}/trang-thai")]
    public async Task<IActionResult> ToggleSanPham2nd(long id)
    {
        await _catalog.ToggleSecondHandAsync(id, HttpContext.RequestAborted);
        return Redirect("/admin/san-pham-2nd");
    }

    [HttpGet("banner")]
    public async Task<IActionResult> Banner() =>
        View(await _db.Banners.OrderBy(x => x.ViTri).ThenBy(x => x.ThuTu).ToListAsync());

    [HttpGet("banner/them")]
    public async Task<IActionResult> BannerCreate()
    {
        ViewBag.FormAction = "/admin/banner";
        ViewBag.FormTitle = "Thêm banner";
        ViewBag.Categories = await _catalog.CategoriesAsync(activeOnly: true, HttpContext.RequestAborted);
        return View("BannerForm", new Banner { IsActive = true, ViTri = "hero", CreatedAt = DateTime.Now });
    }

    // Độ dài theo cột của bảng banners; vị trí chỉ có 2 giá trị, giá trị lạ thì banner không hiện ở đâu cả.
    private static string? BannerTextError(string? tieuDe, string? moTa, string? nhan, string? link, string viTri = "hero") =>
        tieuDe?.Trim().Length > 150 ? "Tiêu đề tối đa 150 ký tự."
        : moTa?.Trim().Length > 500 ? "Mô tả tối đa 500 ký tự."
        : nhan?.Trim().Length > 40 ? "Nhãn tối đa 40 ký tự."
        : link?.Trim().Length > 500 ? "Liên kết tối đa 500 ký tự."
        : viTri is not ("hero" or "ad_block") ? "Vị trí banner không hợp lệ."
        : null;

    [HttpPost("banner")]
    public async Task<IActionResult> StoreBanner(Banner input, IFormFile? anh)
    {
        var error = string.IsNullOrWhiteSpace(input.TieuDe) || (anh == null && string.IsNullOrWhiteSpace(input.HinhAnh))
            ? "Vui lòng nhập tiêu đề và chọn ảnh."
            : anh != null && !UploadHelper.TryGetImageExtension(anh, out _)
                ? "Ảnh phải là JPG, PNG, WEBP hoặc GIF và nhỏ hơn 8MB."
                : BannerTextError(input.TieuDe, input.MoTa, input.Nhan, input.Link, input.ViTri);
        if (error != null)
        {
            ViewBag.Error = error;
            ViewBag.FormAction = "/admin/banner";
            ViewBag.FormTitle = "Thêm banner";
            ViewBag.Categories = await _catalog.CategoriesAsync(activeOnly: true, HttpContext.RequestAborted);
            return View("BannerForm", input);
        }

        input.Id = 0;
        input.Link = UploadHelper.SafeLink(input.Link);
        var uploaded = await StoreBannerImage(anh);
        if (uploaded != null) input.HinhAnh = uploaded;
        input.CreatedAt = DateTime.Now;
        input.UpdatedAt = DateTime.Now;
        _db.Banners.Add(input);
        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = "Đã thêm banner.";
        return Redirect("/admin/banner");
    }

    [HttpGet("banner/{id:long}/sua")]
    public async Task<IActionResult> BannerEdit(long id)
    {
        var item = await _db.Banners.FindAsync(id);
        if (item == null) return NotFound();
        ViewBag.FormAction = $"/admin/banner/{id}";
        ViewBag.FormTitle = "Sửa banner";
        ViewBag.Categories = await _catalog.CategoriesAsync(activeOnly: true, HttpContext.RequestAborted);
        return View("BannerForm", item);
    }

    [HttpPost("banner/{id:long}")]
    public async Task<IActionResult> UpdateBanner(long id, Banner input, IFormFile? anh)
    {
        var item = await _db.Banners.FindAsync(id);
        if (item == null) return NotFound();

        var error = string.IsNullOrWhiteSpace(input.TieuDe)
            ? "Vui lòng nhập tiêu đề."
            : anh != null && anh.Length > 0 && !UploadHelper.TryGetImageExtension(anh, out _)
                ? "Ảnh phải là JPG, PNG, WEBP hoặc GIF và nhỏ hơn 8MB."
                : BannerTextError(input.TieuDe, input.MoTa, input.Nhan, input.Link, input.ViTri);
        if (error != null)
        {
            ViewBag.Error = error;
            ViewBag.FormAction = $"/admin/banner/{id}";
            ViewBag.FormTitle = "Sửa banner";
            ViewBag.Categories = await _catalog.CategoriesAsync(activeOnly: true, HttpContext.RequestAborted);
            return View("BannerForm", item);
        }

        var uploaded = await StoreBannerImage(anh);
        item.TieuDe = input.TieuDe;
        item.MoTa = input.MoTa;
        item.Nhan = input.Nhan;
        item.Link = UploadHelper.SafeLink(input.Link);
        item.ViTri = input.ViTri;
        item.ThuTu = input.ThuTu;
        item.IsActive = input.IsActive;
        if (uploaded != null) item.HinhAnh = uploaded;
        else if (!string.IsNullOrWhiteSpace(input.HinhAnh)) item.HinhAnh = input.HinhAnh.TrimStart('/');
        item.UpdatedAt = DateTime.Now;
        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = "Đã cập nhật banner.";
        return Redirect("/admin/banner");
    }

    [HttpPost("banner/{id:long}/xoa")]
    public async Task<IActionResult> DeleteBanner(long id)
    {
        var item = await _db.Banners.FindAsync(id);
        if (item != null)
        {
            _db.Banners.Remove(item);
            await _db.SaveChangesAsync();
            TempData["AdminMsg"] = "Đã xóa banner.";
        }
        return Redirect("/admin/banner");
    }

    [HttpPost("banner/{id:long}/trang-thai")]
    public async Task<IActionResult> ToggleBanner(long id)
    {
        var item = await _db.Banners.FindAsync(id);
        if (item != null)
        {
            item.IsActive = !item.IsActive;
            item.UpdatedAt = DateTime.Now;
            await _db.SaveChangesAsync();
        }
        return Redirect("/admin/banner");
    }

    // Ảnh đại diện admin tải lên cho tài khoản, trả về đường dẫn tương đối (null nếu không có file hợp lệ).
    private async Task<string?> StoreAvatarImage(IFormFile? file)
    {
        if (!UploadHelper.TryGetImageExtension(file, out var ext)) return null;
        var uploadDir = Path.Combine(_env.WebRootPath, "uploads", "avatars");
        Directory.CreateDirectory(uploadDir);
        var fileName = $"{DateTime.Now:yyyyMMddHHmmssfff}_{Guid.NewGuid():N}{ext}";
        await using (var stream = System.IO.File.Create(Path.Combine(uploadDir, fileName)))
        {
            await file!.CopyToAsync(stream);
        }
        return $"uploads/avatars/{fileName}";
    }

    private async Task<string?> StoreBannerImage(IFormFile? file)
    {
        if (!UploadHelper.TryGetImageExtension(file, out var ext)) return null;
        var uploadDir = Path.Combine(_env.WebRootPath, "uploads", "banners");
        Directory.CreateDirectory(uploadDir);
        var fileName = $"{DateTime.Now:yyyyMMddHHmmssfff}_{Guid.NewGuid():N}{ext}";
        await using (var stream = System.IO.File.Create(Path.Combine(uploadDir, fileName)))
        {
            await file!.CopyToAsync(stream);
        }
        return $"uploads/banners/{fileName}";
    }

    // ===== Quản lý quảng cáo: 2 ô ad-block ở sidebar trang chủ (ảnh người phụ nữ tóc tím + ảnh ZywOo) =====
    private static readonly Banner[] DefaultAdBlocks =
    {
        new() { Nhan = "PROMOTION", TieuDe = "TUẦN LỄ LOGITECH G", MoTa = "Giảm đến 40% phụ kiện",
                HinhAnh = "assets/images/banners/keyboard-banner.jpg", Link = "/products?category=keyboard", ThuTu = 0 },
        new() { Nhan = "FLASH DEAL", TieuDe = "GIẢM 50% PHÍM CƠ", MoTa = "Số lượng có hạn trong ngày",
                HinhAnh = "assets/images/banners/mouse-banner.jpg", Link = "/products?tag=sale", ThuTu = 1 },
    };

    private Task<List<Banner>> LoadAdBlocks() =>
        _db.Banners.Where(x => x.ViTri == "ad_block")
            .OrderBy(x => x.ThuTu).ThenBy(x => x.Id).Take(BannerRules.MaxAdBlocks).ToListAsync();

    [HttpGet("quang-cao")]
    public async Task<IActionResult> QuangCao()
    {
        var ads = await LoadAdBlocks();

        // Lần đầu vào (chưa có ô nào): tạo sẵn 2 ô từ nội dung đang hiển thị ngoài trang chủ để admin sửa ngay.
        if (ads.Count == 0)
        {
            foreach (var d in DefaultAdBlocks)
            {
                _db.Banners.Add(new Banner
                {
                    Nhan = d.Nhan, TieuDe = d.TieuDe, MoTa = d.MoTa, HinhAnh = d.HinhAnh, Link = d.Link,
                    ThuTu = d.ThuTu, ViTri = "ad_block", IsActive = true, CreatedAt = DateTime.Now, UpdatedAt = DateTime.Now
                });
            }
            await _db.SaveChangesAsync();
            ads = await LoadAdBlocks();
        }

        ViewBag.Categories = await _catalog.CategoriesAsync(activeOnly: true, HttpContext.RequestAborted);
        return View(ads);
    }

    [HttpPost("quang-cao/them")]
    public async Task<IActionResult> AddQuangCao()
    {
        var count = await _db.Banners.CountAsync(x => x.ViTri == "ad_block");
        if (count >= BannerRules.MaxAdBlocks)
        {
            TempData["AdminError"] = $"Tối đa {BannerRules.MaxAdBlocks} ô quảng cáo.";
            return Redirect("/admin/quang-cao");
        }

        var lastOrder = await _db.Banners.Where(x => x.ViTri == "ad_block").MaxAsync(x => (int?)x.ThuTu) ?? -1;
        _db.Banners.Add(new Banner
        {
            Nhan = "PROMOTION", TieuDe = "Tiêu đề quảng cáo mới", MoTa = "Nội dung ngắn",
            HinhAnh = DefaultAdBlocks[0].HinhAnh, Link = "/products", ThuTu = lastOrder + 1,
            ViTri = "ad_block", IsActive = true, CreatedAt = DateTime.Now, UpdatedAt = DateTime.Now
        });
        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = "Đã thêm ô quảng cáo mới. Hãy sửa nội dung và ảnh cho ô này.";
        return Redirect("/admin/quang-cao");
    }

    [HttpPost("quang-cao/{id:long}/xoa")]
    public async Task<IActionResult> DeleteQuangCao(long id)
    {
        var count = await _db.Banners.CountAsync(x => x.ViTri == "ad_block");
        if (count <= 1)
        {
            TempData["AdminError"] = "Phải giữ lại ít nhất 1 ô quảng cáo.";
            return Redirect("/admin/quang-cao");
        }

        var item = await _db.Banners.FirstOrDefaultAsync(x => x.Id == id && x.ViTri == "ad_block");
        if (item != null)
        {
            _db.Banners.Remove(item);
            await _db.SaveChangesAsync();
            TempData["AdminMsg"] = "Đã xóa ô quảng cáo.";
        }
        return Redirect("/admin/quang-cao");
    }

    // ===== Popup chào mừng (sau đăng nhập) và popup đặt hàng thành công =====
    [HttpGet("popup")]
    public async Task<IActionResult> Popup() =>
        View(await _db.PopupContents.OrderBy(x => x.Ma).ToListAsync());

    [HttpPost("popup/{ma:regex(^(dang_nhap|dat_hang)$)}")]
    public async Task<IActionResult> UpdatePopup(
        string ma, string tieuDe, string? nhan, string? noiDung, string? nutChu, bool isActive, IFormFile? anh)
    {
        var item = await _db.PopupContents.FirstOrDefaultAsync(x => x.Ma == ma);
        if (item == null) return NotFound();

        if (string.IsNullOrWhiteSpace(tieuDe))
        {
            TempData["AdminError"] = "Tiêu đề popup không được để trống.";
            return Redirect("/admin/popup");
        }
        if (tieuDe.Trim().Length > 120 || nhan?.Trim().Length > 40 || noiDung?.Trim().Length > 300 || nutChu?.Trim().Length > 60)
        {
            TempData["AdminError"] = "Nội dung quá dài: nhãn tối đa 40, tiêu đề 120, nội dung 300, chữ trên nút 60 ký tự.";
            return Redirect("/admin/popup");
        }
        if (anh != null && anh.Length > 0 && !UploadHelper.TryGetImageExtension(anh, out _))
        {
            TempData["AdminError"] = "Ảnh phải là JPG, PNG, WEBP hoặc GIF và nhỏ hơn 8MB.";
            return Redirect("/admin/popup");
        }

        var uploaded = await StoreBannerImage(anh);
        item.Nhan = nhan?.Trim();
        item.TieuDe = tieuDe.Trim();
        item.NoiDung = noiDung?.Trim();
        item.NutChu = string.IsNullOrWhiteSpace(nutChu) ? null : nutChu.Trim();
        item.IsActive = isActive;
        if (uploaded != null) item.HinhAnh = uploaded;
        item.UpdatedAt = DateTime.Now;
        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = "Đã lưu popup.";
        return Redirect("/admin/popup");
    }

    [HttpPost("quang-cao/{id:long}")]
    public async Task<IActionResult> UpdateQuangCao(
        long id, string tieuDe, string? moTa, string? nhan, string? link, bool isActive, IFormFile? anh)
    {
        var item = await _db.Banners.FirstOrDefaultAsync(x => x.Id == id && x.ViTri == "ad_block");
        if (item == null) return NotFound();

        if (string.IsNullOrWhiteSpace(tieuDe))
        {
            TempData["AdminError"] = "Tiêu đề quảng cáo không được để trống.";
            return Redirect("/admin/quang-cao");
        }
        if (BannerTextError(tieuDe, moTa, nhan, link) is { } textError)
        {
            TempData["AdminError"] = textError;
            return Redirect("/admin/quang-cao");
        }
        if (!string.IsNullOrWhiteSpace(link) && UploadHelper.SafeLink(link) == null)
        {
            TempData["AdminError"] = "Liên kết chỉ được là đường dẫn nội bộ (bắt đầu bằng /) hoặc http(s).";
            return Redirect("/admin/quang-cao");
        }
        if (anh != null && anh.Length > 0 && !UploadHelper.TryGetImageExtension(anh, out _))
        {
            TempData["AdminError"] = "Ảnh phải là JPG, PNG, WEBP hoặc GIF và nhỏ hơn 8MB.";
            return Redirect("/admin/quang-cao");
        }

        var uploaded = await StoreBannerImage(anh);
        item.TieuDe = tieuDe.Trim();
        item.MoTa = moTa?.Trim();
        item.Nhan = nhan?.Trim();
        item.Link = UploadHelper.SafeLink(link) ?? "/products";
        item.IsActive = isActive;
        if (uploaded != null) item.HinhAnh = uploaded;
        item.UpdatedAt = DateTime.Now;
        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = $"Đã lưu ô quảng cáo \"{item.TieuDe}\".";
        return Redirect("/admin/quang-cao");
    }

    [HttpGet("don-hang")]
    public async Task<IActionResult> DonHang(string? status)
    {
        ViewBag.Status = status;
        var orders = await _orders.ListAsync(status, cancellationToken: HttpContext.RequestAborted);
        await UserLookup.FillAsync(HttpContext, orders, x => x.TaiKhoanId, (x, user) => x.TaiKhoan = user);
        return View(orders);
    }

    // Xuất Excel danh sách đơn (cùng bộ lọc trạng thái với trang Đơn hàng). Nhân viên cũng dùng được (đường dẫn /admin/don-hang).
    [HttpGet("don-hang/xuat-excel")]
    public async Task<IActionResult> DonHangExcel(string? status, CancellationToken cancellationToken)
    {
        var orders = await _orders.ListAsync(status, cancellationToken: cancellationToken);
        var title = "Danh sách đơn hàng" + (string.IsNullOrWhiteSpace(status) ? "" : " - " + ViewHelpers.StatusText(status)) + $" ({DateTime.Now:dd/MM/yyyy HH:mm})";
        return File(ExcelExport.Orders(orders, title), ExcelExport.ContentType, $"don-hang-{DateTime.Now:yyyyMMdd-HHmm}.xlsx");
    }

    // Hóa đơn PDF của một đơn (admin/nhân viên in kèm hàng). Khách tải bản của mình ở /don-hang/{ma}/hoa-don.
    [HttpGet("don-hang/{id:long}/hoa-don")]
    public async Task<IActionResult> DonHangInvoice(long id, CancellationToken cancellationToken)
    {
        var order = await _orders.GetAsync(id, cancellationToken);
        if (order == null || order.DeletedAt != null) return NotFound();
        return File(InvoicePdf.Build(order, Path.Combine(_env.WebRootPath, "assets", "images", "logo-yuki-icon.png")),
            "application/pdf", InvoicePdf.FileName(order));
    }

    [HttpGet("don-hang/{id:long}")]
    public async Task<IActionResult> DonHangShow(long id)
    {
        var order = await _orders.GetAsync(id, HttpContext.RequestAborted);
        if (order == null) return NotFound();
        await UserLookup.FillAsync(HttpContext, new[] { order }, x => x.TaiKhoanId, (x, user) => x.TaiKhoan = user);
        // Bản ghi giao dịch nằm ở database riêng của PaymentService: lấy qua API, không phản hồi thì báo trên trang.
        try
        {
            var payment = await _payments.GetByOrderAsync(order.Id, HttpContext.RequestAborted);
            if (payment != null)
                order.ThanhToan = new ThanhToan
                {
                    Id = payment.Id, DonHangId = payment.OrderId, MaGiaoDich = payment.TransactionCode, CongThanhToan = payment.Gateway,
                    SoTien = payment.Amount, TrangThai = payment.Status, ThoiGianThanhToan = payment.PaidAt,
                };
        }
        catch (Exception exception) when (PaymentApiClientExtensions.IsUnavailable(exception, HttpContext.RequestAborted))
        {
            _logger.LogWarning(exception, "PaymentService unavailable: cannot load payment of order {OrderCode}.", order.MaDonHang);
            ViewBag.PaymentUnavailable = true;
        }
        return View(order);
    }

    [HttpPost("don-hang/{id:long}/trang-thai")]
    public async Task<IActionResult> UpdateDonHangStatus(long id, string trangThai, string? returnUrl)
    {
        // Chỉ chấp nhận đường dẫn nội bộ cho returnUrl, tránh open-redirect
        // (Url.IsLocalUrl chặn cả dạng "/\evil.com" mà trình duyệt hiểu là trang ngoài).
        IActionResult Back() => Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl!) : Redirect($"/admin/don-hang/{id}");

        if (!OrderStock.Statuses.Contains(trangThai)) return BadRequest();

        var order = await _orders.GetAsync(id, HttpContext.RequestAborted);
        if (order != null && order.TrangThaiDonHang != trangThai)
        {
            var oldCode = order.TrangThaiDonHang;
            if (!OrderStock.CanChange(oldCode, trangThai))
            {
                TempData["AdminError"] = $"Không thể chuyển đơn {order.MaDonHang} từ \"{ViewHelpers.StatusText(oldCode)}\" sang \"{ViewHelpers.StatusText(trangThai)}\".";
                return Back();
            }
            if (OrderStock.AwaitingOnlinePayment(order) && OrderStock.IsShippingStatus(trangThai))
            {
                TempData["AdminError"] = $"Đơn {order.MaDonHang} thanh toán online nhưng khách chưa thanh toán nên chưa thể giao.";
                return Back();
            }
            // Khách đã gửi yêu cầu hoàn trả đang chờ duyệt: hoàn tiền phải đi qua màn "Hoàn trả" để yêu cầu
            // và đơn luôn khớp nhau (trước đây hoàn tay ở đây xong vẫn "Từ chối" được yêu cầu).
            if (trangThai == "da_hoan_tien"
                && await _db.YeuCauHoanTras.AnyAsync(x => x.DonHangId == order.Id && x.TrangThai == "cho_duyet"))
            {
                TempData["AdminError"] = $"Đơn {order.MaDonHang} đang có yêu cầu hoàn trả chờ duyệt. Vui lòng duyệt hoặc từ chối ở mục Hoàn trả.";
                return Back();
            }
            // Bước 1: OrderService đổi trạng thái có điều kiện "đang ở trạng thái cũ" (bấm lưu 2 lần hoặc 2 admin sửa cùng lúc
            // thì chỉ 1 request thành công), kèm phần thanh toán trong database đơn hàng.
            var changed = await _orders.ChangeStatusAsync(id, oldCode, trangThai, HttpContext.RequestAborted);
            if (!changed.Success || changed.Order == null)
            {
                TempData["AdminError"] = $"Đơn {order.MaDonHang} vừa được cập nhật ở nơi khác, vui lòng tải lại trang.";
                return Back();
            }
            order = changed.Order;

            // Bước 2 (sau khi đơn đã đổi xong): thông báo ở database WebMvc, rồi báo các service chủ dữ liệu khác.
            // Đơn rời trạng thái giữ hàng (hủy, hoặc đã giao -> hoàn tiền) thì trả kho ở CatalogService. Không có chiều
            // ngược lại vì OrderStock.CanChange không cho mở lại đơn đã hủy/đã hoàn tiền.
            var releaseStock = OrderStock.HoldsStock(oldCode) && !OrderStock.HoldsStock(trangThai);
            var refundPayment = trangThai == "da_hoan_tien" && changed.PaymentRefunded;
            var oldStatus = ViewHelpers.StatusText(oldCode);
            _db.ThongBaos.Add(new ThongBao
            {
                DoiTuong = "admin",
                Loai = "trang_thai_don",
                TieuDe = "Cập nhật đơn " + order.MaDonHang,
                NoiDung = $"Đơn {order.MaDonHang} đã chuyển từ \"{oldStatus}\" sang \"{ViewHelpers.StatusText(trangThai)}\".",
                Link = $"/admin/don-hang/{order.Id}",
                DaDoc = false,
                CreatedAt = DateTime.Now,
            });
            // Báo cho khách hàng biết đơn của họ vừa đổi trạng thái
            _db.ThongBaos.Add(new ThongBao
            {
                TaiKhoanId = order.TaiKhoanId,
                DoiTuong = "customer",
                Loai = "trang_thai_don",
                TieuDe = "Đơn hàng " + order.MaDonHang + " đã cập nhật",
                NoiDung = $"Đơn {order.MaDonHang} của bạn đã chuyển sang trạng thái \"{ViewHelpers.StatusText(trangThai)}\".",
                Link = $"/don-hang/{order.MaDonHang}",
                DaDoc = false,
                CreatedAt = DateTime.Now,
            });
            await _db.SaveChangesAsync();

            if (releaseStock)
                await _stock.ReleaseQuietlyAsync(order.MaDonHang, order.ChiTiets.StockLines(), requireReserved: false, _logger);
            if (trangThai == "da_huy" && order.MaGiamGiaId.HasValue)
                await _coupons.ReleaseQuietlyAsync(order.MaDonHang, _logger);
            if (trangThai == "da_huy")
                await _payments.QuietlyAsync(p => p.CancelForOrderAsync(order.Id, CancellationToken.None), _logger, order.MaDonHang);
            else if (trangThai == "da_giao")
                await _payments.QuietlyAsync(p => p.MarkCollectedAsync(order.Id, CancellationToken.None), _logger, order.MaDonHang);
            else if (refundPayment)
                await _payments.QuietlyAsync(p => p.RefundForOrderAsync(order.Id, CancellationToken.None), _logger, order.MaDonHang);
            HttpContext.RequestServices.GetService<OrderMailer>()?.Queue(order.MaDonHang, OrderMailKind.StatusChanged, trangThai);
        }
        return Back();
    }

    // POST /admin/don-hang/{id}/van-don — nhập hãng vận chuyển và mã vận đơn (admin hoặc nhân viên)
    [HttpPost("don-hang/{id:long}/van-don")]
    public async Task<IActionResult> UpdateVanDon(long id, string? donViVanChuyen, string? maVanDon)
    {
        var order = await _orders.GetAsync(id, HttpContext.RequestAborted);
        if (order == null || order.DeletedAt != null) return NotFound();
        donViVanChuyen = donViVanChuyen?.Trim();
        maVanDon = maVanDon?.Trim().ToUpperInvariant();

        var error = order.TrangThaiDonHang is "da_huy" or "da_hoan_tien" ? "Đơn đã kết thúc, không thể nhập mã vận đơn."
            : string.IsNullOrEmpty(donViVanChuyen) || !OrderStock.Carriers.Contains(donViVanChuyen) ? "Vui lòng chọn hãng vận chuyển."
            : donViVanChuyen != "Shop tự giao" && string.IsNullOrEmpty(maVanDon) ? "Vui lòng nhập mã vận đơn."
            : maVanDon?.Length > 50 || (maVanDon?.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_') ?? false)
                ? "Mã vận đơn chỉ gồm chữ, số, dấu - hoặc _, tối đa 50 ký tự."
            : null;
        if (error != null)
        {
            TempData["AdminError"] = error;
            return Redirect($"/admin/don-hang/{id}");
        }

        // Lưu ở OrderService (database đơn hàng); thông báo cho khách ghi ở database WebMvc.
        var saved = await _orders.UpdateShippingAsync(id, donViVanChuyen!, string.IsNullOrEmpty(maVanDon) ? null : maVanDon, HttpContext.RequestAborted);
        if (!saved.Success || saved.Order == null)
        {
            TempData["AdminError"] = saved.Message ?? "Chưa lưu được thông tin vận chuyển.";
            return Redirect($"/admin/don-hang/{id}");
        }
        order = saved.Order;
        if (saved.Changed)
        {
            _db.ThongBaos.Add(new ThongBao
            {
                TaiKhoanId = order.TaiKhoanId, DoiTuong = "customer", Loai = "trang_thai_don",
                TieuDe = "Đơn " + order.MaDonHang + " đã có thông tin vận chuyển",
                NoiDung = order.MaVanDon == null ? $"Đơn {order.MaDonHang} do {order.DonViVanChuyen!.ToLower()}."
                    : $"Đơn {order.MaDonHang} được giao qua {order.DonViVanChuyen}, mã vận đơn {order.MaVanDon}.",
                Link = $"/don-hang/{order.MaDonHang}", DaDoc = false, CreatedAt = DateTime.Now,
            });
            await _db.SaveChangesAsync();
        }
        if (saved.Changed && order.MaVanDon != null)
            HttpContext.RequestServices.GetService<OrderMailer>()?.Queue(order.MaDonHang, OrderMailKind.Tracking, order.MaVanDon);
        TempData["AdminMsg"] = "Đã lưu thông tin vận chuyển.";
        return Redirect($"/admin/don-hang/{id}");
    }

    // ===== Hoàn tiền / Hoàn hàng =====
    [HttpGet("hoan-tra")]
    public async Task<IActionResult> HoanTra(string? status)
    {
        var query = _db.YeuCauHoanTras.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.TrangThai == status);
        ViewBag.Status = status ?? "";
        var requests = await query.OrderByDescending(x => x.CreatedAt).ToListAsync();
        // Đơn nằm ở database của OrderService: lấy theo lô qua API rồi gắn vào từng yêu cầu để hiển thị.
        var orders = (await _orders.ByIdsAsync(requests.Select(x => x.DonHangId), HttpContext.RequestAborted)).ToDictionary(x => x.Id);
        foreach (var request in requests) request.DonHang = orders.GetValueOrDefault(request.DonHangId);
        await UserLookup.FillAsync(HttpContext, requests, x => x.TaiKhoanId, (x, user) => x.TaiKhoan = user);
        return View(requests);
    }

    [HttpPost("hoan-tra/{id:long}/duyet")]
    public async Task<IActionResult> DuyetHoanTra(long id)
    {
        var yc = await _db.YeuCauHoanTras.FirstOrDefaultAsync(x => x.Id == id);
        if (yc == null) return NotFound();
        if (yc.TrangThai != "cho_duyet")
        {
            TempData["AdminError"] = "Yêu cầu này đã được xử lý trước đó.";
            return Redirect("/admin/hoan-tra");
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        // Đổi trạng thái có điều kiện: bấm duyệt 2 lần liên tiếp thì chỉ lần đầu được hoàn kho.
        var claimed = await _db.YeuCauHoanTras.Where(x => x.Id == id && x.TrangThai == "cho_duyet")
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.TrangThai, "da_duyet"));
        if (claimed == 0)
        {
            TempData["AdminError"] = "Yêu cầu này đã được xử lý trước đó.";
            return Redirect("/admin/hoan-tra");
        }

        yc.TrangThai = "da_duyet";
        yc.XuLyLuc = DateTime.Now;

        // Đơn ở database của OrderService: chuyển "đã hoàn tiền" qua API khi yêu cầu đã được giữ (transaction trên chưa
        // commit). OrderService từ chối hoặc không phản hồi thì yêu cầu vẫn "chờ duyệt" (rollback).
        var refund = await _orders.ApproveRefundAsync(yc.DonHangId, HttpContext.RequestAborted);
        if (!refund.Success)
        {
            await transaction.RollbackAsync();
            TempData["AdminError"] = refund.Message ?? "Chưa chuyển được đơn sang hoàn tiền.";
            return Redirect("/admin/hoan-tra");
        }
        var order = refund.Order;
        var refundPayment = refund.PaymentRefunded;
        // Đơn còn giữ hàng (chưa hủy) thì trả kho qua API CatalogService sau khi commit.
        var releaseStock = OrderStock.HoldsStock(refund.PreviousStatus);
        if (order != null)
        {
            _db.ThongBaos.Add(new ThongBao
            {
                TaiKhoanId = order.TaiKhoanId, DoiTuong = "customer", Loai = "hoan_tra",
                TieuDe = "Yêu cầu hoàn tiền/hoàn hàng đã được duyệt",
                NoiDung = $"Đơn {order.MaDonHang} đã được duyệt hoàn {ViewHelpers.Vnd(yc.SoTienHoan)}. Shop sẽ hoàn tiền cho bạn trong thời gian sớm nhất.",
                Link = $"/don-hang/{order.MaDonHang}", DaDoc = false, CreatedAt = DateTime.Now,
            });
        }

        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        if (releaseStock && order != null)
            await _stock.ReleaseQuietlyAsync(order.MaDonHang, order.ChiTiets.StockLines(), requireReserved: false, _logger);
        // Bản ghi giao dịch nằm ở database riêng của PaymentService: chuyển "refunded" qua API sau khi commit.
        if (refundPayment && order != null)
            await _payments.QuietlyAsync(p => p.RefundForOrderAsync(order.Id, CancellationToken.None), _logger, order.MaDonHang);
        TempData["AdminMsg"] = "Đã duyệt yêu cầu và hoàn lại hàng vào kho.";
        return Redirect("/admin/hoan-tra");
    }

    [HttpPost("hoan-tra/{id:long}/tu-choi")]
    public async Task<IActionResult> TuChoiHoanTra(long id, string? ghiChu)
    {
        var yc = await _db.YeuCauHoanTras.FirstOrDefaultAsync(x => x.Id == id);
        if (yc == null) return NotFound();
        var donHang = await _orders.GetAsync(yc.DonHangId, HttpContext.RequestAborted); // đơn ở database của OrderService
        if (yc.TrangThai != "cho_duyet")
        {
            TempData["AdminError"] = "Yêu cầu này đã được xử lý trước đó.";
            return Redirect("/admin/hoan-tra");
        }
        if (string.IsNullOrWhiteSpace(ghiChu))
        {
            TempData["AdminError"] = "Vui lòng nhập lý do từ chối để khách hiểu rõ.";
            return Redirect("/admin/hoan-tra");
        }
        if (ghiChu.Trim().Length > 500)
        {
            TempData["AdminError"] = "Lý do từ chối tối đa 500 ký tự.";
            return Redirect("/admin/hoan-tra");
        }
        // Dữ liệu cũ (trước khi chặn hoàn tay): đơn đã hoàn tiền thì không thể "từ chối" yêu cầu hoàn trả nữa.
        if (donHang?.TrangThaiDonHang == "da_hoan_tien")
        {
            TempData["AdminError"] = $"Đơn {donHang.MaDonHang} đã được hoàn tiền nên không thể từ chối yêu cầu này.";
            return Redirect("/admin/hoan-tra");
        }

        yc.TrangThai = "tu_choi";
        yc.GhiChuAdmin = ghiChu.Trim();
        yc.XuLyLuc = DateTime.Now;

        if (donHang != null)
        {
            _db.ThongBaos.Add(new ThongBao
            {
                TaiKhoanId = donHang.TaiKhoanId, DoiTuong = "customer", Loai = "hoan_tra",
                TieuDe = "Yêu cầu hoàn tiền/hoàn hàng bị từ chối",
                NoiDung = $"Đơn {donHang.MaDonHang}: {yc.GhiChuAdmin}",
                Link = $"/don-hang/{donHang.MaDonHang}", DaDoc = false, CreatedAt = DateTime.Now,
            });
        }

        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = "Đã từ chối yêu cầu.";
        return Redirect("/admin/hoan-tra");
    }

    // ---------- Quản lý tài khoản ----------
    // Database per Service: tài khoản nằm ở database riêng của UserService. Trang admin chỉ gọi API api/users/...;
    // kiểm tra hợp lệ (email trùng, vai trò, mật khẩu) do UserService làm. UserService không phản hồi thì báo lỗi 503.
    private IActionResult UsersUnavailable(Exception exception)
    {
        _logger.LogWarning(exception, "UserService is unavailable for the admin account pages.");
        return StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    private IActionResult TaiKhoanFormError(string error, string action, string title, TaiKhoan model)
    {
        ViewBag.Error = error;
        ViewBag.FormAction = action;
        ViewBag.FormTitle = title;
        return View("TaiKhoanForm", model);
    }

    [HttpGet("tai-khoan")]
    public async Task<IActionResult> TaiKhoan(string? q)
    {
        ViewBag.Query = q;
        try
        {
            return View((await _users.ListAsync(q, 1000, HttpContext.RequestAborted)).Select(x => x.ToModel()).ToList());
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, HttpContext.RequestAborted))
        {
            return UsersUnavailable(exception);
        }
    }

    [HttpGet("tai-khoan/them")]
    public IActionResult TaiKhoanCreate()
    {
        ViewBag.FormAction = "/admin/tai-khoan";
        ViewBag.FormTitle = "Thêm tài khoản";
        return View("TaiKhoanForm", new TaiKhoan { IsActive = true, Role = "customer" });
    }

    public const string InvalidRoleMessage = "Vai trò không hợp lệ (chỉ có Khách hàng hoặc Quản trị viên).";
    [NonAction] public static bool IsValidRole(string? role) => role is "customer" or "admin" or StaffAccess.Role;

    [HttpPost("tai-khoan")]
    public async Task<IActionResult> StoreTaiKhoan(string hoTen, string email, string matKhau, string? soDienThoai, string role)
    {
        var model = new TaiKhoan { HoTen = hoTen, Email = email, SoDienThoai = soDienThoai, Role = IsValidRole(role) ? role : "customer" };
        // Mật khẩu kiểm tra theo chính sách của web (PasswordPolicy) trước khi gửi đi; phần còn lại UserService kiểm tra.
        if (!string.IsNullOrWhiteSpace(hoTen) && !string.IsNullOrWhiteSpace(email) && PasswordPolicy.Validate(matKhau) is { } passwordError)
            return TaiKhoanFormError(passwordError, "/admin/tai-khoan", "Thêm tài khoản", model);
        try
        {
            var result = await _users.AdminCreateAsync(hoTen, email, matKhau, soDienThoai, role, HttpContext.RequestAborted);
            if (!result.Success)
                return TaiKhoanFormError(result.Message ?? "Không thêm được tài khoản.", "/admin/tai-khoan", "Thêm tài khoản", model);
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, HttpContext.RequestAborted))
        {
            return TaiKhoanFormError(UserApi.UnavailableMessage, "/admin/tai-khoan", "Thêm tài khoản", model);
        }
        TempData["AdminMsg"] = "Đã thêm tài khoản.";
        return Redirect("/admin/tai-khoan");
    }

    [HttpGet("tai-khoan/{id:long}")]
    public async Task<IActionResult> TaiKhoanShow(long id)
    {
        TaiKhoan? item;
        try
        {
            item = (await _users.GetByIdAsync(id, HttpContext.RequestAborted))?.ToModel();
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, HttpContext.RequestAborted))
        {
            return UsersUnavailable(exception);
        }
        if (item == null) return NotFound();
        item.DiaChis = await _db.DiaChis.Where(x => x.TaiKhoanId == id).ToListAsync();
        ViewBag.DonHangs = await _orders.ListAsync(userId: id, take: 10, cancellationToken: HttpContext.RequestAborted);
        ViewBag.SoWishlist = await _db.Wishlists.CountAsync(x => x.TaiKhoanId == id);
        return View(item);
    }

    [HttpGet("tai-khoan/{id:long}/sua")]
    public async Task<IActionResult> TaiKhoanEdit(long id)
    {
        TaiKhoan? item;
        try
        {
            item = (await _users.GetByIdAsync(id, HttpContext.RequestAborted))?.ToModel();
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, HttpContext.RequestAborted))
        {
            return UsersUnavailable(exception);
        }
        if (item == null) return NotFound();
        ViewBag.FormAction = $"/admin/tai-khoan/{id}";
        ViewBag.FormTitle = "Sửa tài khoản";
        return View("TaiKhoanForm", item);
    }

    [HttpPost("tai-khoan/{id:long}")]
    public async Task<IActionResult> UpdateTaiKhoan(long id, string hoTen, string email, string? matKhauMoi, string? soDienThoai, string role, IFormFile? anh)
    {
        var action = $"/admin/tai-khoan/{id}";
        TaiKhoan? item;
        try
        {
            item = (await _users.GetByIdAsync(id, HttpContext.RequestAborted))?.ToModel();
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, HttpContext.RequestAborted))
        {
            return UsersUnavailable(exception);
        }
        if (item == null) return NotFound();
        if (anh != null && anh.Length > 0 && !UploadHelper.TryGetImageExtension(anh, out _))
            return TaiKhoanFormError("Ảnh đại diện phải là JPG, PNG, WEBP hoặc GIF và nhỏ hơn 8MB.", action, "Sửa tài khoản", item);
        var passwordChanged = !string.IsNullOrWhiteSpace(matKhauMoi);
        if (passwordChanged && PasswordPolicy.Validate(matKhauMoi) is { } passwordError)
            return TaiKhoanFormError(passwordError, action, "Sửa tài khoản", item);

        var avatarPath = await StoreAvatarImage(anh);
        try
        {
            var result = await _users.AdminUpdateAsync(id, hoTen, email, soDienThoai, role, matKhauMoi, avatarPath, HttpContext.RequestAborted);
            if (!result.Success)
                return TaiKhoanFormError(result.Message ?? "Không cập nhật được tài khoản.", action, "Sửa tài khoản", item);
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, HttpContext.RequestAborted))
        {
            return TaiKhoanFormError(UserApi.UnavailableMessage, action, "Sửa tài khoản", item);
        }

        // Đổi mật khẩu/quyền thì các phiên cũ của tài khoản đó hết hiệu lực ngay. Admin tự đổi mật khẩu
        // của chính mình thì cấp lại cookie để không tự đăng xuất.
        AccountSession.Forget(HttpContext.RequestServices, id);
        if (passwordChanged && User.FindFirstValue(ClaimTypes.NameIdentifier) == id.ToString())
            await AccountSession.SignInAsync(HttpContext, id);

        TempData["AdminMsg"] = "Đã cập nhật tài khoản.";
        return Redirect("/admin/tai-khoan");
    }

    [HttpPost("tai-khoan/{id:long}/xoa")]
    public async Task<IActionResult> DeleteTaiKhoan(long id)
    {
        try
        {
            var result = await _users.DeleteAsync(id, HttpContext.RequestAborted);
            if (result.Success)
            {
                AccountSession.Forget(HttpContext.RequestServices, id);
                TempData["AdminMsg"] = "Đã xóa tài khoản.";
            }
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, HttpContext.RequestAborted))
        {
            _logger.LogWarning(exception, "UserService unavailable: account {AccountId} was not deleted.", id);
            TempData["AdminError"] = UserApi.UnavailableMessage;
        }
        return Redirect("/admin/tai-khoan");
    }

    [HttpPost("tai-khoan/{id:long}/trang-thai")]
    public async Task<IActionResult> ToggleTaiKhoan(long id)
    {
        try
        {
            var result = await _users.ToggleActiveAsync(id, HttpContext.RequestAborted);
            if (result.Success)
                AccountSession.Forget(HttpContext.RequestServices, id); // khóa là bị đăng xuất ngay
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, HttpContext.RequestAborted))
        {
            _logger.LogWarning(exception, "UserService unavailable: account {AccountId} was not toggled.", id);
            TempData["AdminError"] = UserApi.UnavailableMessage;
        }
        return Redirect("/admin/tai-khoan");
    }

    // Danh mục thuộc database của CatalogService: đọc/ghi qua API quản trị (slug trùng do CatalogService kiểm tra).
    [HttpGet("danh-muc")]
    public async Task<IActionResult> DanhMuc()
    {
        ViewBag.ProductCounts = await _catalog.CategoryProductCountsAsync(HttpContext.RequestAborted);
        return View(await _catalog.CategoriesAsync(activeOnly: false, HttpContext.RequestAborted));
    }

    [HttpPost("danh-muc")]
    public async Task<IActionResult> StoreDanhMuc(string ten, string? slug, string? moTa, int thuTu = 0)
    {
        if (string.IsNullOrWhiteSpace(ten))
        {
            TempData["AdminError"] = "Vui lòng nhập tên danh mục.";
            return Redirect("/admin/danh-muc");
        }
        if (ten.Trim().Length > 100 || slug?.Length > 100 || thuTu is < 0 or > 999)
        {
            TempData["AdminError"] = "Tên và slug tối đa 100 ký tự, thứ tự từ 0 đến 999.";
            return Redirect("/admin/danh-muc");
        }
        var result = await _catalog.SaveCategoryAsync(null, ten.Trim(), NormalizeSlug(slug, ten), moTa, thuTu, HttpContext.RequestAborted);
        if (!result.Success)
        {
            TempData["AdminError"] = result.Message;
            return Redirect("/admin/danh-muc");
        }
        TempData["AdminMsg"] = $"Đã thêm danh mục \"{ten.Trim()}\".";
        return Redirect("/admin/danh-muc");
    }

    [HttpGet("danh-muc/{id:long}/sua")]
    public async Task<IActionResult> DanhMucEdit(long id)
    {
        var item = await _catalog.CategoryAsync(id, HttpContext.RequestAborted);
        return item == null ? NotFound() : View(item);
    }

    [HttpPost("danh-muc/{id:long}")]
    public async Task<IActionResult> UpdateDanhMuc(long id, string ten, string slug, int thuTu = 0)
    {
        var item = await _catalog.CategoryAsync(id, HttpContext.RequestAborted);
        if (item == null) return NotFound();
        if (string.IsNullOrWhiteSpace(ten) || string.IsNullOrWhiteSpace(slug))
        {
            ViewBag.Error = "Vui lòng nhập tên và slug.";
            return View("DanhMucEdit", item);
        }
        if (ten.Trim().Length > 100 || slug.Length > 100 || thuTu is < 0 or > 999)
        {
            ViewBag.Error = "Tên và slug tối đa 100 ký tự, thứ tự từ 0 đến 999.";
            return View("DanhMucEdit", item);
        }
        var result = await _catalog.SaveCategoryAsync(id, ten.Trim(), NormalizeSlug(slug, ten), null, thuTu, HttpContext.RequestAborted);
        if (!result.Success)
        {
            if (result.NotFound) return NotFound();
            ViewBag.Error = result.Message;
            return View("DanhMucEdit", item);
        }
        TempData["AdminMsg"] = "Đã cập nhật danh mục.";
        return Redirect("/admin/danh-muc");
    }

    [HttpPost("danh-muc/{id:long}/trang-thai")]
    public async Task<IActionResult> ToggleDanhMuc(long id)
    {
        await _catalog.ToggleCategoryAsync(id, HttpContext.RequestAborted);
        return Redirect("/admin/danh-muc");
    }

    // Mã giảm giá thuộc database riêng của CartService (Database per Service): trang admin chỉ hiển thị
    // và gửi thao tác qua API (ICouponApiClient), kiểm tra hợp lệ do CartService làm.
    [HttpGet("ma-giam-gia")]
    public async Task<IActionResult> MaGiamGia()
    {
        try
        {
            return View(await _coupons.ListAsync());
        }
        catch (Exception exception) when (CouponApiClientExtensions.IsUnavailable(exception))
        {
            _logger.LogWarning(exception, "CartService unavailable: cannot load coupons.");
            TempData["AdminError"] = CouponServiceDown;
            return View(new List<MaGiamGia>());
        }
    }

    private const string CouponServiceDown =
        "Dịch vụ mã giảm giá (CartService) đang không phản hồi nên chưa xem/sửa được mã. Vui lòng thử lại sau.";

    [HttpPost("ma-giam-gia")]
    public async Task<IActionResult> StoreMaGiamGia(
        string maCode, string loai, decimal giaTri, decimal giaTriDonToiThieu,
        int? soLanSuDungToiDa, DateTime? ngayBatDau, DateTime? ngayHetHan)
    {
        try
        {
            var result = await _coupons.CreateAsync(CouponRequest(maCode, loai, giaTri, giaTriDonToiThieu, soLanSuDungToiDa, ngayBatDau, ngayHetHan));
            TempData[result.Success ? "AdminMsg" : "AdminError"] = result.Message;
        }
        catch (Exception exception) when (CouponApiClientExtensions.IsUnavailable(exception))
        {
            _logger.LogWarning(exception, "CartService unavailable: cannot create coupon.");
            TempData["AdminError"] = CouponServiceDown;
        }
        return Redirect("/admin/ma-giam-gia");
    }

    private static CouponSaveApiRequest CouponRequest(
        string? maCode, string? loai, decimal giaTri, decimal giaTriDonToiThieu,
        int? soLanSuDungToiDa, DateTime? ngayBatDau, DateTime? ngayHetHan) => new()
    {
        MaCode = maCode,
        Loai = loai,
        GiaTri = giaTri,
        GiaTriDonToiThieu = giaTriDonToiThieu,
        SoLanSuDungToiDa = soLanSuDungToiDa,
        NgayBatDau = ngayBatDau,
        NgayHetHan = ngayHetHan
    };

    [HttpGet("ma-giam-gia/{id:long}/sua")]
    public async Task<IActionResult> MaGiamGiaEdit(long id)
    {
        try
        {
            var item = await _coupons.GetAsync(id);
            return item == null ? NotFound() : View(item);
        }
        catch (Exception exception) when (CouponApiClientExtensions.IsUnavailable(exception))
        {
            _logger.LogWarning(exception, "CartService unavailable: cannot load coupon {Id}.", id);
            TempData["AdminError"] = CouponServiceDown;
            return Redirect("/admin/ma-giam-gia");
        }
    }

    [HttpPost("ma-giam-gia/{id:long}")]
    public async Task<IActionResult> UpdateMaGiamGia(
        long id, string maCode, string loai, decimal giaTri, decimal giaTriDonToiThieu,
        int? soLanSuDungToiDa, DateTime? ngayBatDau, DateTime? ngayHetHan)
    {
        try
        {
            var result = await _coupons.UpdateAsync(id, CouponRequest(maCode, loai, giaTri, giaTriDonToiThieu, soLanSuDungToiDa, ngayBatDau, ngayHetHan));
            if (result.Success)
            {
                TempData["AdminMsg"] = result.Message;
                return Redirect("/admin/ma-giam-gia");
            }
            var item = await _coupons.GetAsync(id);
            if (item == null) return NotFound();
            ViewBag.Error = result.Message;
            return View("MaGiamGiaEdit", item);
        }
        catch (Exception exception) when (CouponApiClientExtensions.IsUnavailable(exception))
        {
            _logger.LogWarning(exception, "CartService unavailable: cannot update coupon {Id}.", id);
            TempData["AdminError"] = CouponServiceDown;
            return Redirect("/admin/ma-giam-gia");
        }
    }

    [HttpPost("ma-giam-gia/{id:long}/trang-thai")]
    public async Task<IActionResult> ToggleMaGiamGia(long id)
    {
        try
        {
            await _coupons.ToggleAsync(id);
        }
        catch (Exception exception) when (CouponApiClientExtensions.IsUnavailable(exception))
        {
            _logger.LogWarning(exception, "CartService unavailable: cannot toggle coupon {Id}.", id);
            TempData["AdminError"] = CouponServiceDown;
        }
        return Redirect("/admin/ma-giam-gia");
    }

    [HttpGet("lien-he")]
    public async Task<IActionResult> LienHe() =>
        View(await _db.LienHes.OrderByDescending(x => x.CreatedAt).ToListAsync());

    [HttpPost("lien-he/{id:long}/xu-ly")]
    public async Task<IActionResult> ToggleLienHe(long id)
    {
        var item = await _db.LienHes.FindAsync(id);
        if (item != null)
        {
            item.DaXuLy = !item.DaXuLy;
            item.UpdatedAt = DateTime.Now;
            await _db.SaveChangesAsync();
        }
        return Redirect("/admin/lien-he");
    }

    [HttpPost("lien-he/{id:long}/phan-hoi")]
    public async Task<IActionResult> ReplyLienHe(long id, string? noiDungPhanHoi)
    {
        var item = await _db.LienHes.FindAsync(id);
        if (item == null) return NotFound();
        if (string.IsNullOrWhiteSpace(noiDungPhanHoi))
        {
            TempData["AdminError"] = "Vui lòng nhập nội dung phản hồi.";
            return Redirect("/admin/lien-he");
        }

        try
        {
            var sent = await _emailSender.SendAsync(
                item.Email,
                "YukiGamingStore đã phản hồi yêu cầu của bạn",
                EmailTemplates.ContactReply(item.HoTen, item.ChuDe, noiDungPhanHoi),
                HttpContext.RequestAborted);
            if (sent == EmailSendResult.SavedToDevMailbox)
                TempData["AdminWarn"] = "Email thật chưa được cấu hình nên phản hồi mới lưu vào Hộp thư thử nghiệm (/dev/mailbox), khách chưa nhận được.";
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Could not send reply email for lien-he {Id}.", id);
            TempData["AdminError"] = "Không gửi được email phản hồi. Vui lòng thử lại.";
            return Redirect("/admin/lien-he");
        }

        item.PhanHoi = noiDungPhanHoi;
        item.PhanHoiAt = DateTime.Now;
        item.DaXuLy = true;
        item.UpdatedAt = DateTime.Now;
        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = TempData.Peek("AdminWarn") == null
            ? "Đã gửi phản hồi tới " + item.Email
            : "Đã lưu phản hồi cho " + item.Email;
        return Redirect("/admin/lien-he");
    }



    private async Task LoadProductFormData()
    {
        ViewBag.Categories = await _catalog.CategoriesAsync(activeOnly: true, HttpContext.RequestAborted);
        ViewBag.Brands = await _catalog.BrandsAsync(activeOnly: true, HttpContext.RequestAborted);
    }

    // Gửi sản phẩm (kèm màu và thao tác ảnh) tới CatalogService. Slug đã chuẩn hóa ở đây; CatalogService thêm -2, -3...
    // nếu trùng, kiểm tra danh mục/thương hiệu, đồng bộ tồn kho theo màu (Shared/ColorStockRules.cs).
    private Task<AdminSaveApiResult> SaveProductViaApiAsync(long? id, SanPham input, List<ProductVariantInput>? variants, string? imagePath,
        List<string> newImages, List<long>? removeImageIds, long? mainImageId, int? expectedStock = null) =>
        _catalog.SaveProductAsync(id, new
        {
            product = new
            {
                input.DanhMucId, input.ThuongHieuId, input.Ten, input.Slug, input.MoTaNgan, input.MoTaDayDu,
                input.GiaBan, input.GiaGoc, input.SoLuongTon, input.DiemDanhGia, input.SoLuongDanhGia,
                input.IsHot, input.IsSale, input.Tag, input.IsActive
            },
            variants = (variants ?? new List<ProductVariantInput>()).Select(v => new
            {
                v.Id, v.TenBienThe, v.MaHex, v.HinhAnhId, v.GiaChenhLech, v.SoLuongTon, v.IsActive
            }).ToList(),
            mainImagePath = imagePath,
            newImages,
            removeImageIds = removeImageIds ?? new List<long>(),
            mainImageId,
            expectedStock
        }, HttpContext.RequestAborted);

    // Lưu file ảnh tải lên vào wwwroot/uploads/products, trả về đường dẫn để gửi cho CatalogService.
    private async Task<List<string>> StoreUploadedImages(List<IFormFile>? files)
    {
        var saved = new List<string>();
        if (files == null || files.Count == 0) return saved;

        var uploadDir = Path.Combine(_env.WebRootPath, "uploads", "products");
        Directory.CreateDirectory(uploadDir);
        foreach (var file in files)
        {
            if (!UploadHelper.TryGetImageExtension(file, out var ext)) continue;
            var fileName = $"{DateTime.Now:yyyyMMddHHmmssfff}_{Guid.NewGuid():N}{ext}";
            await using (var stream = System.IO.File.Create(Path.Combine(uploadDir, fileName)))
            {
                await file.CopyToAsync(stream);
            }
            saved.Add($"uploads/products/{fileName}");
        }
        return saved;
    }

    // Xóa file ảnh (trong wwwroot) không còn dùng. Chỉ xóa trong thư mục uploads để đường dẫn lạ không xóa nhầm file khác.
    private void DeleteImageFiles(IEnumerable<string>? paths)
    {
        var root = Path.GetFullPath(Path.Combine(_env.WebRootPath, "uploads")) + Path.DirectorySeparatorChar;
        foreach (var relative in paths ?? Enumerable.Empty<string>())
        {
            var path = Path.GetFullPath(Path.Combine(_env.WebRootPath, relative.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
            if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(path)) System.IO.File.Delete(path);
        }
    }

    // Slug chỉ gồm a-z, 0-9 và "-" như các slug sẵn có: bỏ dấu tiếng Việt ("Chuột Gaming" -> "chuot-gaming").
    private static string NormalizeSlug(string? slug, string fallback)
    {
        slug = string.IsNullOrWhiteSpace(slug) ? fallback : slug;
        var decomposed = slug.Trim().ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var chars = decomposed
            .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            .Select(ch => ch is (>= 'a' and <= 'z') or (>= '0' and <= '9') ? ch : '-')
            .ToArray();
        var result = string.Join("-", new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return result.Length == 0 ? "san-pham" : result;
    }

    // Trùng slug thì CatalogService thêm -2, -3... khi lưu (AdminCatalogService.UniqueSlugAsync).

    public record RevenuePoint(string Label, decimal Amount, int Orders);

    public record DashboardModel(
        string Range, DateTime GeneratedAt,
        DashboardKpi Revenue, DashboardKpi Orders, DashboardKpi AverageOrder, DashboardKpi NewCustomers,
        DashboardTodo Todo,
        List<string> ChartLabels, List<decimal> ChartRevenue, List<int> ChartOrders,
        List<DashboardStatus> Statuses, List<DashboardProduct> TopProducts, List<DashboardOrder> RecentOrders,
        decimal TotalRevenue, int TotalOrders, int ProductCount, long LatestOrderId);
    public record DashboardKpi(decimal Value, decimal Previous, decimal? ChangePercent);
    public record DashboardTodo(int PendingOrders, int PendingRefunds, int UnhandledContacts, int LowStock);
    public record DashboardStatus(string Code, string Label, int Count);
    public record DashboardProduct(long Id, string Name, string Image, int Quantity, decimal Revenue);
    public record DashboardOrder(long Id, string Code, string Customer, decimal Total, string Status, string StatusText, DateTime? CreatedAt);

    public class ProductVariantInput
    {
        public long? Id { get; set; }
        public string? TenBienThe { get; set; }
        public string? MaHex { get; set; }
        public long? HinhAnhId { get; set; }
        public decimal GiaChenhLech { get; set; }
        // Tồn riêng của màu: chỉ dùng khi sản phẩm có từ 2 màu đang bán (Shared/ColorStockRules.cs).
        public int SoLuongTon { get; set; }
        public bool IsActive { get; set; } = true;
    }
}
