using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Models;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Controllers;

[Authorize(Roles = StaffAccess.AdminRoles)] // nhân viên chỉ mở được một số trang, xem StaffAccess
[StaffAccessFilter]
[Route("admin")]
public class AdminController : Controller
{
    private readonly YukiDbContext _db;
    private readonly IWebHostEnvironment _env;
    private readonly IEmailSender _emailSender;
    private readonly ILogger<AdminController> _logger;
    public AdminController(YukiDbContext db, IWebHostEnvironment env, IEmailSender emailSender, ILogger<AdminController> logger)
    {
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

        var orders = await _db.DonHangs.AsNoTracking()
            .Where(x => x.DeletedAt == null && x.CreatedAt >= previousFrom && x.CreatedAt < end)
            .Select(x => new OrderSnapshot(x.CreatedAt!.Value, x.TrangThaiDonHang, x.TongTien))
            .ToListAsync(cancellationToken);
        var current = orders.Where(x => x.CreatedAt >= from).ToList();
        var previous = orders.Where(x => x.CreatedAt < from).ToList();

        static decimal Revenue(List<OrderSnapshot> list) => list.Where(x => x.Status == "da_giao").Sum(x => x.Total);
        static decimal AverageOrder(List<OrderSnapshot> list)
        {
            var delivered = list.Where(x => x.Status == "da_giao").ToList();
            return delivered.Count == 0 ? 0 : Math.Round(delivered.Average(x => x.Total));
        }

        var newCustomers = await _db.TaiKhoans.CountAsync(
            x => x.Role == "customer" && x.DeletedAt == null && x.NgayTao >= from && x.NgayTao < end, cancellationToken);
        var previousCustomers = await _db.TaiKhoans.CountAsync(
            x => x.Role == "customer" && x.DeletedAt == null && x.NgayTao >= previousFrom && x.NgayTao < from, cancellationToken);

        var buckets = monthly
            ? Enumerable.Range(0, 12).Select(i => (Label: from.AddMonths(i).ToString("MM/yy"), Start: from.AddMonths(i), End: from.AddMonths(i + 1))).ToList()
            : Enumerable.Range(0, (end - from).Days).Select(i => (Label: from.AddDays(i).ToString("dd/MM"), Start: from.AddDays(i), End: from.AddDays(i + 1))).ToList();

        var statusCounts = await _db.DonHangs.AsNoTracking()
            .Where(x => x.DeletedAt == null)
            .GroupBy(x => x.TrangThaiDonHang)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Status, g => g.Count, cancellationToken);

        var topProducts = await _db.ChiTietDonHangs.AsNoTracking()
            .Where(ct => ct.DonHang!.DeletedAt == null
                && ct.DonHang.CreatedAt >= from && ct.DonHang.CreatedAt < end
                && ct.DonHang.TrangThaiDonHang != "da_huy" && ct.DonHang.TrangThaiDonHang != "da_hoan_tien")
            .GroupBy(ct => ct.SanPhamId)
            .Select(g => new
            {
                Id = g.Key,
                Name = g.Max(x => x.TenSanPham),
                Image = g.Max(x => x.AnhSanPham),
                Quantity = g.Sum(x => x.SoLuong),
                Revenue = g.Sum(x => x.ThanhTien)
            })
            .OrderByDescending(x => x.Quantity).ThenByDescending(x => x.Revenue)
            .Take(5)
            .ToListAsync(cancellationToken);

        var recentOrders = await _db.DonHangs.AsNoTracking()
            .Where(x => x.DeletedAt == null)
            .OrderByDescending(x => x.Id)
            .Take(6)
            .Select(x => new
            {
                x.Id, x.MaDonHang, Customer = x.TaiKhoan != null ? x.TaiKhoan.HoTen : x.TenNguoiNhan,
                x.TongTien, x.TrangThaiDonHang, x.CreatedAt
            })
            .ToListAsync(cancellationToken);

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
                LowStock: await _db.SanPhams.CountAsync(x => x.DeletedAt == null && x.IsActive && x.SoLuongTon <= LowStockThreshold, cancellationToken)),
            ChartLabels: buckets.Select(b => b.Label).ToList(),
            ChartRevenue: buckets.Select(b => current.Where(o => o.Status == "da_giao" && o.CreatedAt >= b.Start && o.CreatedAt < b.End).Sum(o => o.Total)).ToList(),
            ChartOrders: buckets.Select(b => current.Count(o => o.CreatedAt >= b.Start && o.CreatedAt < b.End)).ToList(),
            Statuses: OrderStock.Statuses.Select(s => new DashboardStatus(s, ViewHelpers.StatusText(s), statusCounts.GetValueOrDefault(s))).ToList(),
            TopProducts: topProducts.Select(p => new DashboardProduct(p.Id, p.Name ?? "", ViewHelpers.Asset(p.Image), p.Quantity, p.Revenue)).ToList(),
            RecentOrders: recentOrders.Select(o => new DashboardOrder(o.Id, o.MaDonHang, o.Customer, o.TongTien,
                o.TrangThaiDonHang, ViewHelpers.StatusText(o.TrangThaiDonHang), o.CreatedAt)).ToList(),
            TotalRevenue: await _db.DonHangs.Where(x => x.DeletedAt == null && x.TrangThaiDonHang == "da_giao").SumAsync(x => x.TongTien, cancellationToken),
            TotalOrders: statusCounts.Values.Sum(),
            ProductCount: await _db.SanPhams.CountAsync(x => x.DeletedAt == null, cancellationToken),
            LatestOrderId: recentOrders.Count > 0 ? recentOrders[0].Id : 0);
    }

    // % thay đổi so với kỳ trước; null khi kỳ trước bằng 0 (không chia được, giao diện ghi "mới").
    private static DashboardKpi Kpi(decimal value, decimal previous) =>
        new(value, previous, previous == 0 ? null : Math.Round((value - previous) / previous * 100, 1));

    [HttpGet("doanh-thu")]
    public async Task<IActionResult> DoanhThu(int? year)
    {
        var selectedYear = year ?? DateTime.Now.Year;
        var orders = await _db.DonHangs
            .Where(x => x.TrangThaiDonHang == "da_giao" && x.CreatedAt != null && x.CreatedAt.Value.Year == selectedYear)
            .ToListAsync();

        ViewBag.Year = selectedYear;
        ViewBag.Months = Enumerable.Range(1, 12)
            .Select(m => new RevenuePoint($"T{m}", orders.Where(x => x.CreatedAt!.Value.Month == m).Sum(x => x.TongTien), orders.Count(x => x.CreatedAt!.Value.Month == m)))
            .ToList();
        ViewBag.Total = orders.Sum(x => x.TongTien);
        ViewBag.CompletedOrders = orders.Count;
        ViewBag.Users = await _db.TaiKhoans.CountAsync(x => x.Role == "customer" && x.DeletedAt == null);
        return View();
    }

    // Xuất Excel doanh thu 12 tháng của năm đang xem (cùng số liệu trang Doanh thu: đơn đã giao, theo ngày đặt).
    [HttpGet("doanh-thu/xuat-excel")]
    public async Task<IActionResult> DoanhThuExcel(int? year, CancellationToken cancellationToken)
    {
        var selectedYear = year ?? DateTime.Now.Year;
        var orders = await _db.DonHangs.AsNoTracking()
            .Where(x => x.TrangThaiDonHang == "da_giao" && x.CreatedAt != null && x.CreatedAt.Value.Year == selectedYear)
            .ToListAsync(cancellationToken);
        return File(ExcelExport.Revenue(selectedYear, orders), ExcelExport.ContentType, $"doanh-thu-{selectedYear}.xlsx");
    }

    // Xuất Excel tồn kho: mỗi sản phẩm một dòng + sheet tồn theo màu.
    [HttpGet("san-pham/xuat-excel")]
    public async Task<IActionResult> SanPhamExcel(CancellationToken cancellationToken)
    {
        var products = await _db.SanPhams.AsNoTracking()
            .Include(x => x.DanhMuc).Include(x => x.ThuongHieu).Include(x => x.BienThes)
            .Where(x => x.DeletedAt == null)
            .OrderBy(x => x.Ten)
            .ToListAsync(cancellationToken);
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

        ViewBag.SanPhams = await _db.SanPhams
            .Where(x => x.DeletedAt == null && (x.Ten.Contains(q) || x.Slug.Contains(q)))
            .OrderByDescending(x => x.NgayTao)
            .Take(8)
            .ToListAsync();

        ViewBag.DonHangs = await _db.DonHangs.Include(x => x.TaiKhoan)
            .Where(x => x.DeletedAt == null && x.MaDonHang.Contains(q))
            .OrderByDescending(x => x.CreatedAt)
            .Take(8)
            .ToListAsync();

        ViewBag.TaiKhoans = await _db.TaiKhoans
            .Where(x => x.DeletedAt == null && (x.HoTen.Contains(q) || x.Email.Contains(q)))
            .OrderByDescending(x => x.NgayTao)
            .Take(8)
            .ToListAsync();

        return View();
    }

    [HttpGet("san-pham")]
    public async Task<IActionResult> SanPham(string? q)
    {
        var query = _db.SanPhams.Include(x => x.DanhMuc).Include(x => x.ThuongHieu).Include(x => x.HinhAnhs).Where(x => x.DeletedAt == null);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(x => x.Ten.Contains(q) || x.Slug.Contains(q));
        ViewBag.Query = q;
        return View(await query.OrderByDescending(x => x.NgayTao).ToListAsync());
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

        input.Id = 0;
        input.Slug = await UniqueSlugAsync(NormalizeSlug(input.Slug, input.Ten), s => _db.SanPhams.AnyAsync(x => x.Slug == s));
        input.NgayTao = DateTime.Now;
        input.NgayCapNhat = DateTime.Now;
        _db.SanPhams.Add(input);
        await _db.SaveChangesAsync();
        await UpsertMainImage(input.Id, imagePath);
        await StoreUploadedImages(input.Id, hinhAnh);
        await SaveProductVariants(input, variants);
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
        if (input.DanhMucId <= 0 || !_db.DanhMucs.Any(x => x.Id == input.DanhMucId)) return "Vui lòng chọn danh mục.";
        if (input.ThuongHieuId is { } brandId && !_db.ThuongHieus.Any(x => x.Id == brandId)) return "Thương hiệu không hợp lệ.";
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
        var item = await _db.SanPhams
            .Include(x => x.HinhAnhs)
            .Include(x => x.BienThes)
            .FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null);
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
    public async Task<IActionResult> UpdateSanPham(long id, SanPham input, string? imagePath, List<IFormFile>? hinhAnh, List<long>? xoaAnh, List<ProductVariantInput>? variants, long? anhChinhId)
    {
        var item = await _db.SanPhams
            .Include(x => x.HinhAnhs)
            .Include(x => x.BienThes)
            .FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null);
        if (item == null) return NotFound();

        ModelState.Remove(nameof(Models.SanPham.Slug));
        var error = ProductFormError(input, variants);
        if (error != null)
        {
            TempData["AdminError"] = error;
            return Redirect($"/admin/san-pham/{id}/sua");
        }

        item.DanhMucId = input.DanhMucId;
        item.ThuongHieuId = input.ThuongHieuId;
        item.Ten = input.Ten;
        item.Slug = await UniqueSlugAsync(NormalizeSlug(input.Slug, input.Ten), s => _db.SanPhams.AnyAsync(x => x.Slug == s && x.Id != id));
        item.MoTaNgan = input.MoTaNgan;
        item.MoTaDayDu = input.MoTaDayDu;
        item.GiaBan = input.GiaBan;
        item.GiaGoc = input.GiaGoc;
        item.SoLuongTon = input.SoLuongTon;
        item.DiemDanhGia = input.DiemDanhGia;
        item.SoLuongDanhGia = input.SoLuongDanhGia;
        item.IsHot = input.IsHot;
        item.IsSale = input.IsSale;
        item.Tag = input.Tag;
        item.IsActive = input.IsActive;
        item.NgayCapNhat = DateTime.Now;

        await DeleteProductImages(item, xoaAnh);
        await UpsertMainImage(item.Id, imagePath);
        await StoreUploadedImages(item.Id, hinhAnh);
        await SetMainImage(item.Id, anhChinhId);
        await SaveProductVariants(item, variants);
        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = "Đã cập nhật sản phẩm.";
        return Redirect("/admin/san-pham");
    }

    [HttpPost("san-pham/{id:long}/xoa")]
    public async Task<IActionResult> DeleteSanPham(long id)
    {
        var item = await _db.SanPhams.FindAsync(id);
        if (item != null)
        {
            item.DeletedAt = DateTime.Now;
            item.IsActive = false;
            item.NgayCapNhat = DateTime.Now;
            await _db.SaveChangesAsync();
            TempData["AdminMsg"] = "Đã xóa sản phẩm khỏi danh sách.";
        }
        return Redirect("/admin/san-pham");
    }

    [HttpPost("san-pham/{id}/trang-thai")]
    public async Task<IActionResult> ToggleSanPham(long id)
    {
        var item = await _db.SanPhams.FindAsync(id);
        if (item != null)
        {
            item.IsActive = !item.IsActive;
            item.NgayCapNhat = DateTime.Now;
            await _db.SaveChangesAsync();
        }
        return Redirect("/admin/san-pham");
    }

    [HttpGet("san-pham-2nd")]
    public async Task<IActionResult> SanPham2nd(string? q)
    {
        var query = _db.SanPham2nds.AsQueryable();
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(x => x.Ten.Contains(q) || x.Slug.Contains(q));
        ViewBag.Query = q;
        return View(await query.OrderByDescending(x => x.NgayTao).ToListAsync());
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

        input.Id = 0;
        input.Slug = await UniqueSlugAsync(NormalizeSlug(input.Slug, input.Ten), s => _db.SanPham2nds.AnyAsync(x => x.Slug == s));
        input.AnhChinh = uploaded[0];
        input.AnhPhu = uploaded.Count > 1 ? string.Join("|", uploaded.Skip(1)) : null;
        input.NgayTao = DateTime.Now;
        input.NgayCapNhat = DateTime.Now;
        _db.SanPham2nds.Add(input);
        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = "Đã thêm sản phẩm 2ND.";
        return Redirect("/admin/san-pham-2nd");
    }

    [HttpGet("san-pham-2nd/{id:long}/sua")]
    public async Task<IActionResult> SanPham2ndEdit(long id)
    {
        var item = await _db.SanPham2nds.FindAsync(id);
        if (item == null) return NotFound();
        ViewBag.FormAction = $"/admin/san-pham-2nd/{id}";
        ViewBag.FormTitle = "Sửa sản phẩm 2ND";
        ViewBag.ExistingImages = GalleryPaths(item.AnhChinh, item.AnhPhu);
        return View("SanPham2ndForm", item);
    }

    [HttpPost("san-pham-2nd/{id:long}")]
    public async Task<IActionResult> UpdateSanPham2nd(long id, SanPham2nd input, List<IFormFile>? hinhAnh, List<string>? xoaAnh, string? anhChinhPath)
    {
        var item = await _db.SanPham2nds.FindAsync(id);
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
        item.Slug = await UniqueSlugAsync(NormalizeSlug(input.Slug, input.Ten), s => _db.SanPham2nds.AnyAsync(x => x.Slug == s && x.Id != id));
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
        item.NgayCapNhat = DateTime.Now;
        await _db.SaveChangesAsync();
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
        var item = await _db.SanPham2nds.FindAsync(id);
        if (item != null)
        {
            item.IsActive = !item.IsActive;
            item.NgayCapNhat = DateTime.Now;
            await _db.SaveChangesAsync();
        }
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
        ViewBag.Categories = await _db.DanhMucs.Where(x => x.IsActive).OrderBy(x => x.ThuTu).ToListAsync();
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
            ViewBag.Categories = await _db.DanhMucs.Where(x => x.IsActive).OrderBy(x => x.ThuTu).ToListAsync();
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
        ViewBag.Categories = await _db.DanhMucs.Where(x => x.IsActive).OrderBy(x => x.ThuTu).ToListAsync();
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
            ViewBag.Categories = await _db.DanhMucs.Where(x => x.IsActive).OrderBy(x => x.ThuTu).ToListAsync();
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

        ViewBag.Categories = await _db.DanhMucs.Where(x => x.IsActive).OrderBy(x => x.ThuTu).ToListAsync();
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
        var query = _db.DonHangs.Include(x => x.TaiKhoan).Include(x => x.ChiTiets).Where(x => x.DeletedAt == null);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.TrangThaiDonHang == status);
        ViewBag.Status = status;
        return View(await query.OrderByDescending(x => x.CreatedAt).ToListAsync());
    }

    // Xuất Excel danh sách đơn (cùng bộ lọc trạng thái với trang Đơn hàng). Nhân viên cũng dùng được (đường dẫn /admin/don-hang).
    [HttpGet("don-hang/xuat-excel")]
    public async Task<IActionResult> DonHangExcel(string? status, CancellationToken cancellationToken)
    {
        var query = _db.DonHangs.AsNoTracking().Include(x => x.ChiTiets).Where(x => x.DeletedAt == null);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.TrangThaiDonHang == status);
        var orders = await query.OrderByDescending(x => x.CreatedAt).ToListAsync(cancellationToken);
        var title = "Danh sách đơn hàng" + (string.IsNullOrWhiteSpace(status) ? "" : " - " + ViewHelpers.StatusText(status)) + $" ({DateTime.Now:dd/MM/yyyy HH:mm})";
        return File(ExcelExport.Orders(orders, title), ExcelExport.ContentType, $"don-hang-{DateTime.Now:yyyyMMdd-HHmm}.xlsx");
    }

    // Hóa đơn PDF của một đơn (admin/nhân viên in kèm hàng). Khách tải bản của mình ở /don-hang/{ma}/hoa-don.
    [HttpGet("don-hang/{id:long}/hoa-don")]
    public async Task<IActionResult> DonHangInvoice(long id, CancellationToken cancellationToken)
    {
        var order = await _db.DonHangs.AsNoTracking().Include(x => x.ChiTiets)
            .FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, cancellationToken);
        if (order == null) return NotFound();
        return File(InvoicePdf.Build(order, Path.Combine(_env.WebRootPath, "assets", "images", "logo-yuki-icon.png")),
            "application/pdf", InvoicePdf.FileName(order));
    }

    [HttpGet("don-hang/{id:long}")]
    public async Task<IActionResult> DonHangShow(long id)
    {
        var order = await _db.DonHangs.Include(x => x.TaiKhoan).Include(x => x.ChiTiets).Include(x => x.ThanhToan)
            .FirstOrDefaultAsync(x => x.Id == id);
        return order == null ? NotFound() : View(order);
    }

    [HttpPost("don-hang/{id:long}/trang-thai")]
    public async Task<IActionResult> UpdateDonHangStatus(long id, string trangThai, string? returnUrl)
    {
        // Chỉ chấp nhận đường dẫn nội bộ cho returnUrl, tránh open-redirect
        // (Url.IsLocalUrl chặn cả dạng "/\evil.com" mà trình duyệt hiểu là trang ngoài).
        IActionResult Back() => Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl!) : Redirect($"/admin/don-hang/{id}");

        if (!OrderStock.Statuses.Contains(trangThai)) return BadRequest();

        var order = await _db.DonHangs.Include(x => x.ChiTiets).FirstOrDefaultAsync(x => x.Id == id);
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
            await using var transaction = await _db.Database.BeginTransactionAsync();

            // Đổi trạng thái có điều kiện: bấm lưu 2 lần hoặc 2 admin sửa cùng lúc thì chỉ 1 request xử lý kho.
            var claimed = await _db.DonHangs.Where(x => x.Id == id && x.TrangThaiDonHang == oldCode)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.TrangThaiDonHang, trangThai));
            if (claimed == 0)
            {
                TempData["AdminError"] = $"Đơn {order.MaDonHang} vừa được cập nhật ở nơi khác, vui lòng tải lại trang.";
                return Back();
            }

            // Đơn rời trạng thái giữ hàng (hủy, hoặc đã giao -> hoàn tiền) thì hoàn kho. Không có chiều ngược lại
            // vì OrderStock.CanChange không cho mở lại đơn đã hủy/đã hoàn tiền.
            if (OrderStock.HoldsStock(oldCode) && !OrderStock.HoldsStock(trangThai))
                await OrderStock.ReleaseAsync(_db, order.ChiTiets);

            // Hủy đơn -> trả lượt mã giảm giá, vô hiệu thanh toán chờ xử lý (giống khách tự hủy).
            // Đơn hoàn tiền (da_hoan_tien) đã được giao/sử dụng mã nên không trả lượt.
            if (trangThai == "da_huy")
                await OrderStock.ReleaseCouponAndPaymentAsync(_db, order);

            var oldStatus = ViewHelpers.StatusText(oldCode);
            order.TrangThaiDonHang = trangThai;
            order.UpdatedAt = DateTime.Now;
            if (trangThai == "da_giao")
            {
                order.TrangThaiThanhToan = "da_thanh_toan";
                await OrderStock.MarkPaymentPaidAsync(_db, order);
            }
            else if (trangThai == "da_hoan_tien")
            {
                await OrderStock.MarkPaymentRefundedAsync(_db, order);
            }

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
            await transaction.CommitAsync();
            HttpContext.RequestServices.GetService<OrderMailer>()?.Queue(order.MaDonHang, OrderMailKind.StatusChanged, trangThai);
        }
        return Back();
    }

    // POST /admin/don-hang/{id}/van-don — nhập hãng vận chuyển và mã vận đơn (admin hoặc nhân viên)
    [HttpPost("don-hang/{id:long}/van-don")]
    public async Task<IActionResult> UpdateVanDon(long id, string? donViVanChuyen, string? maVanDon)
    {
        var order = await _db.DonHangs.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null);
        if (order == null) return NotFound();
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

        var changed = order.DonViVanChuyen != donViVanChuyen || order.MaVanDon != (string.IsNullOrEmpty(maVanDon) ? null : maVanDon);
        order.DonViVanChuyen = donViVanChuyen;
        order.MaVanDon = string.IsNullOrEmpty(maVanDon) ? null : maVanDon;
        order.UpdatedAt = DateTime.Now;
        if (changed)
        {
            _db.ThongBaos.Add(new ThongBao
            {
                TaiKhoanId = order.TaiKhoanId, DoiTuong = "customer", Loai = "trang_thai_don",
                TieuDe = "Đơn " + order.MaDonHang + " đã có thông tin vận chuyển",
                NoiDung = order.MaVanDon == null ? $"Đơn {order.MaDonHang} do {order.DonViVanChuyen!.ToLower()}."
                    : $"Đơn {order.MaDonHang} được giao qua {order.DonViVanChuyen}, mã vận đơn {order.MaVanDon}.",
                Link = $"/don-hang/{order.MaDonHang}", DaDoc = false, CreatedAt = DateTime.Now,
            });
        }
        await _db.SaveChangesAsync();
        if (changed && order.MaVanDon != null)
            HttpContext.RequestServices.GetService<OrderMailer>()?.Queue(order.MaDonHang, OrderMailKind.Tracking, order.MaVanDon);
        TempData["AdminMsg"] = "Đã lưu thông tin vận chuyển.";
        return Redirect($"/admin/don-hang/{id}");
    }

    // ===== Hoàn tiền / Hoàn hàng =====
    [HttpGet("hoan-tra")]
    public async Task<IActionResult> HoanTra(string? status)
    {
        var query = _db.YeuCauHoanTras.Include(x => x.DonHang).Include(x => x.TaiKhoan).AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.TrangThai == status);
        ViewBag.Status = status ?? "";
        return View(await query.OrderByDescending(x => x.CreatedAt).ToListAsync());
    }

    [HttpPost("hoan-tra/{id:long}/duyet")]
    public async Task<IActionResult> DuyetHoanTra(long id)
    {
        var yc = await _db.YeuCauHoanTras.Include(x => x.DonHang).ThenInclude(d => d!.ChiTiets)
            .FirstOrDefaultAsync(x => x.Id == id);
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

        var order = yc.DonHang;
        if (order != null)
        {
            // Hoàn lại hàng vào kho vì khách trả hàng (trừ khi đơn đã được hoàn kho trước đó, ví dụ admin đã hủy).
            if (OrderStock.HoldsStock(order.TrangThaiDonHang))
                await OrderStock.ReleaseAsync(_db, order.ChiTiets);

            await OrderStock.MarkPaymentRefundedAsync(_db, order);
            order.TrangThaiDonHang = "da_hoan_tien";
            order.UpdatedAt = DateTime.Now;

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
        TempData["AdminMsg"] = "Đã duyệt yêu cầu và hoàn lại hàng vào kho.";
        return Redirect("/admin/hoan-tra");
    }

    [HttpPost("hoan-tra/{id:long}/tu-choi")]
    public async Task<IActionResult> TuChoiHoanTra(long id, string? ghiChu)
    {
        var yc = await _db.YeuCauHoanTras.Include(x => x.DonHang).FirstOrDefaultAsync(x => x.Id == id);
        if (yc == null) return NotFound();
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
        if (yc.DonHang?.TrangThaiDonHang == "da_hoan_tien")
        {
            TempData["AdminError"] = $"Đơn {yc.DonHang.MaDonHang} đã được hoàn tiền nên không thể từ chối yêu cầu này.";
            return Redirect("/admin/hoan-tra");
        }

        yc.TrangThai = "tu_choi";
        yc.GhiChuAdmin = ghiChu.Trim();
        yc.XuLyLuc = DateTime.Now;

        if (yc.DonHang != null)
        {
            _db.ThongBaos.Add(new ThongBao
            {
                TaiKhoanId = yc.DonHang.TaiKhoanId, DoiTuong = "customer", Loai = "hoan_tra",
                TieuDe = "Yêu cầu hoàn tiền/hoàn hàng bị từ chối",
                NoiDung = $"Đơn {yc.DonHang.MaDonHang}: {yc.GhiChuAdmin}",
                Link = $"/don-hang/{yc.DonHang.MaDonHang}", DaDoc = false, CreatedAt = DateTime.Now,
            });
        }

        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = "Đã từ chối yêu cầu.";
        return Redirect("/admin/hoan-tra");
    }

    [HttpGet("tai-khoan")]
    public async Task<IActionResult> TaiKhoan(string? q)
    {
        var query = _db.TaiKhoans.Where(x => x.DeletedAt == null);
        if (!string.IsNullOrWhiteSpace(q))
            query = query.Where(x => x.HoTen.Contains(q) || x.Email.Contains(q));
        ViewBag.Query = q;
        return View(await query.OrderByDescending(x => x.NgayTao).ToListAsync());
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
        if (string.IsNullOrWhiteSpace(hoTen) || string.IsNullOrWhiteSpace(email))
        {
            ViewBag.Error = "Vui lòng nhập họ tên và email.";
            ViewBag.FormAction = "/admin/tai-khoan";
            ViewBag.FormTitle = "Thêm tài khoản";
            return View("TaiKhoanForm", new TaiKhoan { HoTen = hoTen, Email = email, SoDienThoai = soDienThoai, Role = role });
        }
        if (AccountRules.ValidateEmail(email) is { } emailError)
        {
            ViewBag.Error = emailError;
            ViewBag.FormAction = "/admin/tai-khoan";
            ViewBag.FormTitle = "Thêm tài khoản";
            return View("TaiKhoanForm", new TaiKhoan { HoTen = hoTen, Email = email, SoDienThoai = soDienThoai, Role = role });
        }
        if (!AccountRules.TryNormalizePhone(soDienThoai, out soDienThoai) || AccountRules.ValidateFullName(hoTen) != null)
        {
            ViewBag.Error = AccountRules.ValidateFullName(hoTen) ?? AccountRules.InvalidPhoneMessage;
            ViewBag.FormAction = "/admin/tai-khoan";
            ViewBag.FormTitle = "Thêm tài khoản";
            return View("TaiKhoanForm", new TaiKhoan { HoTen = hoTen, Email = email, SoDienThoai = soDienThoai, Role = role });
        }
        // Chỉ có 2 vai trò. Trước đây giá trị lạ (form sửa tay, vd "superadmin") âm thầm thành tài khoản khách.
        if (!IsValidRole(role))
        {
            ViewBag.Error = InvalidRoleMessage;
            ViewBag.FormAction = "/admin/tai-khoan";
            ViewBag.FormTitle = "Thêm tài khoản";
            return View("TaiKhoanForm", new TaiKhoan { HoTen = hoTen, Email = email, SoDienThoai = soDienThoai, Role = "customer" });
        }
        email = email.Trim();
        if (await _db.TaiKhoans.AnyAsync(x => x.Email == email && x.DeletedAt == null))
        {
            ViewBag.Error = "Email này đã được sử dụng.";
            ViewBag.FormAction = "/admin/tai-khoan";
            ViewBag.FormTitle = "Thêm tài khoản";
            return View("TaiKhoanForm", new TaiKhoan { HoTen = hoTen, Email = email, SoDienThoai = soDienThoai, Role = role });
        }
        if (PasswordPolicy.Validate(matKhau) is { } passwordError)
        {
            ViewBag.Error = passwordError;
            ViewBag.FormAction = "/admin/tai-khoan";
            ViewBag.FormTitle = "Thêm tài khoản";
            return View("TaiKhoanForm", new TaiKhoan { HoTen = hoTen, Email = email, SoDienThoai = soDienThoai, Role = role });
        }

        _db.TaiKhoans.Add(new TaiKhoan
        {
            HoTen = hoTen.Trim(),
            Email = email,
            MatKhau = BCrypt.Net.BCrypt.HashPassword(matKhau),
            SoDienThoai = soDienThoai,
            Role = role,
            HangThanhVien = "bronze",
            IsActive = true,
            NgayTao = DateTime.Now
        });
        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = "Đã thêm tài khoản.";
        return Redirect("/admin/tai-khoan");
    }

    [HttpGet("tai-khoan/{id:long}")]
    public async Task<IActionResult> TaiKhoanShow(long id)
    {
        var item = await _db.TaiKhoans
            .Include(x => x.DiaChis)
            .FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null);
        if (item == null) return NotFound();
        ViewBag.DonHangs = await _db.DonHangs.Where(x => x.TaiKhoanId == id && x.DeletedAt == null)
            .OrderByDescending(x => x.CreatedAt).Take(10).ToListAsync();
        ViewBag.SoWishlist = await _db.Wishlists.CountAsync(x => x.TaiKhoanId == id);
        return View(item);
    }

    [HttpGet("tai-khoan/{id:long}/sua")]
    public async Task<IActionResult> TaiKhoanEdit(long id)
    {
        var item = await _db.TaiKhoans.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null);
        if (item == null) return NotFound();
        ViewBag.FormAction = $"/admin/tai-khoan/{id}";
        ViewBag.FormTitle = "Sửa tài khoản";
        return View("TaiKhoanForm", item);
    }

    [HttpPost("tai-khoan/{id:long}")]
    public async Task<IActionResult> UpdateTaiKhoan(long id, string hoTen, string email, string? matKhauMoi, string? soDienThoai, string role, IFormFile? anh)
    {
        var item = await _db.TaiKhoans.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null);
        if (item == null) return NotFound();
        if (anh != null && anh.Length > 0 && !UploadHelper.TryGetImageExtension(anh, out _))
        {
            ViewBag.Error = "Ảnh đại diện phải là JPG, PNG, WEBP hoặc GIF và nhỏ hơn 8MB.";
            ViewBag.FormAction = $"/admin/tai-khoan/{id}";
            ViewBag.FormTitle = "Sửa tài khoản";
            return View("TaiKhoanForm", item);
        }
        if (string.IsNullOrWhiteSpace(hoTen) || string.IsNullOrWhiteSpace(email))
        {
            ViewBag.Error = "Vui lòng nhập họ tên và email.";
            ViewBag.FormAction = $"/admin/tai-khoan/{id}";
            ViewBag.FormTitle = "Sửa tài khoản";
            return View("TaiKhoanForm", item);
        }
        if (AccountRules.ValidateEmail(email) is { } emailError)
        {
            ViewBag.Error = emailError;
            ViewBag.FormAction = $"/admin/tai-khoan/{id}";
            ViewBag.FormTitle = "Sửa tài khoản";
            return View("TaiKhoanForm", item);
        }
        if (!AccountRules.TryNormalizePhone(soDienThoai, out soDienThoai) || AccountRules.ValidateFullName(hoTen) != null)
        {
            ViewBag.Error = AccountRules.ValidateFullName(hoTen) ?? AccountRules.InvalidPhoneMessage;
            ViewBag.FormAction = $"/admin/tai-khoan/{id}";
            ViewBag.FormTitle = "Sửa tài khoản";
            return View("TaiKhoanForm", item);
        }
        email = email.Trim();
        if (await _db.TaiKhoans.AnyAsync(x => x.Id != id && x.Email == email && x.DeletedAt == null))
        {
            ViewBag.Error = "Email này đã được tài khoản khác sử dụng.";
            ViewBag.FormAction = $"/admin/tai-khoan/{id}";
            ViewBag.FormTitle = "Sửa tài khoản";
            return View("TaiKhoanForm", item);
        }
        if (!IsValidRole(role))
        {
            ViewBag.Error = InvalidRoleMessage;
            ViewBag.FormAction = $"/admin/tai-khoan/{id}";
            ViewBag.FormTitle = "Sửa tài khoản";
            return View("TaiKhoanForm", item);
        }

        item.HoTen = hoTen.Trim();
        item.Email = email;
        item.SoDienThoai = soDienThoai;
        if (item.Role != "admin") // không hạ quyền tài khoản admin (form khóa ô vai trò của admin)
            item.Role = role;
        var passwordChanged = !string.IsNullOrWhiteSpace(matKhauMoi);
        if (passwordChanged)
        {
            if (PasswordPolicy.Validate(matKhauMoi) is { } passwordError)
            {
                ViewBag.Error = passwordError;
                ViewBag.FormAction = $"/admin/tai-khoan/{id}";
                ViewBag.FormTitle = "Sửa tài khoản";
                return View("TaiKhoanForm", item);
            }
            item.MatKhau = BCrypt.Net.BCrypt.HashPassword(matKhauMoi);
            item.SoLanDangNhapSai = 0;
            item.KhoaDangNhapDen = null;
        }
        var avatarPath = await StoreAvatarImage(anh);
        if (avatarPath != null) item.Avatar = avatarPath;
        await _db.SaveChangesAsync();

        // Đổi mật khẩu/quyền thì các phiên cũ của tài khoản đó hết hiệu lực ngay. Admin tự đổi mật khẩu
        // của chính mình thì cấp lại cookie để không tự đăng xuất.
        AccountSession.Forget(HttpContext.RequestServices, id);
        if (passwordChanged && User.FindFirstValue(ClaimTypes.NameIdentifier) == id.ToString())
            await AccountSession.SignInAsync(HttpContext, _db, id);

        TempData["AdminMsg"] = "Đã cập nhật tài khoản.";
        return Redirect("/admin/tai-khoan");
    }

    [HttpPost("tai-khoan/{id:long}/xoa")]
    public async Task<IActionResult> DeleteTaiKhoan(long id)
    {
        var item = await _db.TaiKhoans.FindAsync(id);
        if (item != null && item.Role != "admin")
        {
            item.DeletedAt = DateTime.Now;
            item.IsActive = false;
            await _db.SaveChangesAsync();
            AccountSession.Forget(HttpContext.RequestServices, id);
            TempData["AdminMsg"] = "Đã xóa tài khoản.";
        }
        return Redirect("/admin/tai-khoan");
    }

    [HttpPost("tai-khoan/{id:long}/trang-thai")]
    public async Task<IActionResult> ToggleTaiKhoan(long id)
    {
        var item = await _db.TaiKhoans.FindAsync(id);
        if (item != null && item.Role != "admin")
        {
            item.IsActive = !item.IsActive;
            await _db.SaveChangesAsync();
            AccountSession.Forget(HttpContext.RequestServices, id); // khóa là bị đăng xuất ngay
        }
        return Redirect("/admin/tai-khoan");
    }

    [HttpGet("danh-muc")]
    public async Task<IActionResult> DanhMuc() =>
        View(await _db.DanhMucs.Include(x => x.SanPhams).OrderBy(x => x.ThuTu).ToListAsync());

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
        var normalized = NormalizeSlug(slug, ten);
        if (await _db.DanhMucs.AnyAsync(x => x.Slug == normalized))
        {
            TempData["AdminError"] = $"Slug \"{normalized}\" đã được danh mục khác sử dụng.";
            return Redirect("/admin/danh-muc");
        }

        _db.DanhMucs.Add(new DanhMuc { Ten = ten.Trim(), Slug = normalized, MoTa = moTa, ThuTu = thuTu, IsActive = true, NgayTao = DateTime.Now });
        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = $"Đã thêm danh mục \"{ten.Trim()}\".";
        return Redirect("/admin/danh-muc");
    }

    [HttpGet("danh-muc/{id:long}/sua")]
    public async Task<IActionResult> DanhMucEdit(long id)
    {
        var item = await _db.DanhMucs.FindAsync(id);
        return item == null ? NotFound() : View(item);
    }

    [HttpPost("danh-muc/{id:long}")]
    public async Task<IActionResult> UpdateDanhMuc(long id, string ten, string slug, int thuTu = 0)
    {
        var item = await _db.DanhMucs.FindAsync(id);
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
        var normalized = NormalizeSlug(slug, ten);
        if (await _db.DanhMucs.AnyAsync(x => x.Slug == normalized && x.Id != id))
        {
            ViewBag.Error = $"Slug \"{normalized}\" đã được danh mục khác sử dụng.";
            return View("DanhMucEdit", item);
        }

        item.Ten = ten.Trim();
        item.Slug = normalized;
        item.ThuTu = thuTu;
        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = "Đã cập nhật danh mục.";
        return Redirect("/admin/danh-muc");
    }

    [HttpPost("danh-muc/{id:long}/trang-thai")]
    public async Task<IActionResult> ToggleDanhMuc(long id)
    {
        var item = await _db.DanhMucs.FindAsync(id);
        if (item != null)
        {
            item.IsActive = !item.IsActive;
            await _db.SaveChangesAsync();
        }
        return Redirect("/admin/danh-muc");
    }

    [HttpGet("ma-giam-gia")]
    public async Task<IActionResult> MaGiamGia() =>
        View(await _db.MaGiamGias.Where(x => x.DeletedAt == null).OrderByDescending(x => x.CreatedAt).ToListAsync());

    [HttpPost("ma-giam-gia")]
    public async Task<IActionResult> StoreMaGiamGia(
        string maCode, string loai, decimal giaTri, decimal giaTriDonToiThieu,
        int? soLanSuDungToiDa, DateTime? ngayBatDau, DateTime? ngayHetHan)
    {
        var error = await ValidateCouponAsync(null, maCode, loai, giaTri, giaTriDonToiThieu, soLanSuDungToiDa, ngayBatDau, ngayHetHan);
        if (error != null)
        {
            TempData["AdminError"] = error;
            return Redirect("/admin/ma-giam-gia");
        }

        var code = maCode.Trim().ToUpperInvariant();
        _db.MaGiamGias.Add(new MaGiamGia
        {
            MaCode = code,
            Loai = loai,
            GiaTri = giaTri,
            GiaTriDonToiThieu = giaTriDonToiThieu,
            SoLanSuDungToiDa = soLanSuDungToiDa,
            NgayBatDau = ngayBatDau,
            NgayHetHan = ngayHetHan,
            TrangThai = true,
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now
        });
        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = $"Đã thêm mã {code}.";
        return Redirect("/admin/ma-giam-gia");
    }

    // Mã trùng thì khi khách nhập chỉ một trong hai được áp dụng; % > 100 hoặc hạn ngược thì mã vô nghĩa.
    private async Task<string?> ValidateCouponAsync(
        long? id, string? maCode, string? loai, decimal giaTri, decimal giaTriDonToiThieu,
        int? soLanSuDungToiDa, DateTime? ngayBatDau, DateTime? ngayHetHan)
    {
        var code = maCode?.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(code)) return "Vui lòng nhập mã.";
        if (code.Length > 50) return "Mã giảm giá tối đa 50 ký tự.";
        if (code.Any(char.IsWhiteSpace)) return "Mã giảm giá không được chứa khoảng trắng.";
        if (loai is not ("phan_tram" or "so_tien")) return "Loại mã không hợp lệ.";
        if (giaTri <= 0) return "Giá trị giảm phải lớn hơn 0.";
        if (loai == "phan_tram" && giaTri > 100) return "Giảm theo phần trăm tối đa 100%.";
        if (giaTri > 99_999_999m) return $"Giá trị giảm tối đa {ViewHelpers.Vnd(99_999_999m)}.";
        if (giaTriDonToiThieu > MaxPrice) return $"Giá trị đơn tối thiểu không được quá {ViewHelpers.Vnd(MaxPrice)}.";
        if (giaTriDonToiThieu < 0) return "Giá trị đơn tối thiểu không được âm.";
        if (soLanSuDungToiDa is <= 0) return "Giới hạn lượt dùng phải lớn hơn 0 (bỏ trống nếu không giới hạn).";
        if (ngayBatDau.HasValue && ngayHetHan.HasValue && ngayHetHan.Value.Date < ngayBatDau.Value.Date)
            return "Ngày hết hạn phải bằng hoặc sau ngày bắt đầu.";
        if (await _db.MaGiamGias.AnyAsync(x => x.MaCode == code && x.DeletedAt == null && x.Id != (id ?? 0)))
            return $"Mã {code} đã tồn tại.";
        return null;
    }

    [HttpGet("ma-giam-gia/{id:long}/sua")]
    public async Task<IActionResult> MaGiamGiaEdit(long id)
    {
        var item = await _db.MaGiamGias.FindAsync(id);
        return item == null ? NotFound() : View(item);
    }

    [HttpPost("ma-giam-gia/{id:long}")]
    public async Task<IActionResult> UpdateMaGiamGia(
        long id, string maCode, string loai, decimal giaTri, decimal giaTriDonToiThieu,
        int? soLanSuDungToiDa, DateTime? ngayBatDau, DateTime? ngayHetHan)
    {
        var item = await _db.MaGiamGias.FindAsync(id);
        if (item == null) return NotFound();
        var error = await ValidateCouponAsync(id, maCode, loai, giaTri, giaTriDonToiThieu, soLanSuDungToiDa, ngayBatDau, ngayHetHan);
        if (error != null)
        {
            ViewBag.Error = error;
            return View("MaGiamGiaEdit", item);
        }

        item.MaCode = maCode.Trim().ToUpperInvariant();
        item.Loai = loai;
        item.GiaTri = giaTri;
        item.GiaTriDonToiThieu = giaTriDonToiThieu;
        item.SoLanSuDungToiDa = soLanSuDungToiDa;
        item.NgayBatDau = ngayBatDau;
        item.NgayHetHan = ngayHetHan;
        item.UpdatedAt = DateTime.Now;
        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = "Đã cập nhật mã giảm giá.";
        return Redirect("/admin/ma-giam-gia");
    }

    [HttpPost("ma-giam-gia/{id:long}/trang-thai")]
    public async Task<IActionResult> ToggleMaGiamGia(long id)
    {
        var item = await _db.MaGiamGias.FindAsync(id);
        if (item != null)
        {
            item.TrangThai = !item.TrangThai;
            item.UpdatedAt = DateTime.Now;
            await _db.SaveChangesAsync();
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
        ViewBag.Categories = await _db.DanhMucs.Where(x => x.IsActive).OrderBy(x => x.ThuTu).ThenBy(x => x.Ten).ToListAsync();
        ViewBag.Brands = await _db.ThuongHieus.Where(x => x.IsActive).OrderBy(x => x.Ten).ToListAsync();
    }

    private async Task UpsertMainImage(long productId, string? imagePath)
    {
        imagePath = imagePath?.Trim().TrimStart('/');
        if (string.IsNullOrWhiteSpace(imagePath)) return;

        var image = await _db.HinhAnhSanPhams
            .OrderByDescending(x => x.IsMain)
            .ThenBy(x => x.ThuTu)
            .FirstOrDefaultAsync(x => x.SanPhamId == productId);
        if (image == null)
        {
            _db.HinhAnhSanPhams.Add(new HinhAnhSanPham { SanPhamId = productId, DuongDan = imagePath, IsMain = true, ThuTu = 1 });
        }
        else
        {
            image.DuongDan = imagePath;
            image.IsMain = true;
        }
        await _db.SaveChangesAsync();
    }

    // Admin chọn 1 ảnh có sẵn (trong các ảnh đã upload) làm ảnh chính thay vì luôn là ảnh đầu tiên.
    private async Task SetMainImage(long productId, long? anhChinhId)
    {
        if (anhChinhId == null) return;
        var images = await _db.HinhAnhSanPhams.Where(x => x.SanPhamId == productId).ToListAsync();
        if (!images.Any(x => x.Id == anhChinhId.Value)) return;
        foreach (var img in images) img.IsMain = img.Id == anhChinhId.Value;
        await _db.SaveChangesAsync();
    }

    private async Task StoreUploadedImages(long productId, List<IFormFile>? files)
    {
        if (files == null || files.Count == 0) return;

        var uploadDir = Path.Combine(_env.WebRootPath, "uploads", "products");
        Directory.CreateDirectory(uploadDir);
        var hasMain = await _db.HinhAnhSanPhams.AnyAsync(x => x.SanPhamId == productId && x.IsMain);
        var nextOrder = await _db.HinhAnhSanPhams
            .Where(x => x.SanPhamId == productId)
            .Select(x => (int?)x.ThuTu)
            .MaxAsync() ?? 0;

        foreach (var file in files)
        {
            if (!UploadHelper.TryGetImageExtension(file, out var ext)) continue;
            var fileName = $"{DateTime.Now:yyyyMMddHHmmssfff}_{Guid.NewGuid():N}{ext}";
            var absolutePath = Path.Combine(uploadDir, fileName);
            await using (var stream = System.IO.File.Create(absolutePath))
            {
                await file.CopyToAsync(stream);
            }

            _db.HinhAnhSanPhams.Add(new HinhAnhSanPham
            {
                SanPhamId = productId,
                DuongDan = $"uploads/products/{fileName}",
                IsMain = !hasMain,
                ThuTu = ++nextOrder
            });
            hasMain = true;
        }

        await _db.SaveChangesAsync();
    }

    private async Task DeleteProductImages(SanPham product, List<long>? imageIds)
    {
        if (imageIds == null || imageIds.Count == 0) return;

        var deleting = product.HinhAnhs.Where(x => imageIds.Contains(x.Id)).ToList();
        foreach (var image in deleting)
        {
            var path = Path.Combine(_env.WebRootPath, image.DuongDan.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
            _db.HinhAnhSanPhams.Remove(image);
        }

        await _db.SaveChangesAsync();
    }

    // Tồn theo màu (Shared/ColorStockRules.cs): từ 2 màu đang bán thì tồn của sản phẩm = tổng tồn các màu đang bán
    // (ô "Tồn kho" chung bị bỏ qua); 0-1 màu thì màu (nếu có) lấy đúng tồn của sản phẩm cho khớp khi sau này thêm màu.
    private async Task SaveProductVariants(SanPham product, List<ProductVariantInput>? variants)
    {
        var productId = product.Id;
        variants ??= new List<ProductVariantInput>();
        var existing = await _db.BienTheSanPhams.Where(x => x.SanPhamId == productId).ToListAsync();
        var submitted = variants.Where(x => !string.IsNullOrWhiteSpace(x.TenBienThe)).ToList();
        var submittedIds = submitted.Where(x => x.Id.HasValue).Select(x => x.Id!.Value).ToHashSet();

        foreach (var variant in existing.Where(x => !submittedIds.Contains(x.Id)).ToList())
        {
            _db.BienTheSanPhams.Remove(variant);
        }

        foreach (var input in submitted)
        {
            var item = input.Id.HasValue ? existing.FirstOrDefault(x => x.Id == input.Id.Value) : null;
            if (item == null)
            {
                item = new BienTheSanPham { SanPhamId = productId };
                _db.BienTheSanPhams.Add(item);
            }

            item.TenBienThe = input.TenBienThe!.Trim();
            item.MaHex = string.IsNullOrWhiteSpace(input.MaHex) ? "#1a1a1a" : input.MaHex;
            item.HinhAnhId = input.HinhAnhId;
            item.GiaChenhLech = input.GiaChenhLech;
            item.SoLuongTon = Math.Max(input.SoLuongTon, 0);
            item.IsActive = input.IsActive;
        }

        var activeVariants = _db.ChangeTracker.Entries<BienTheSanPham>()
            .Where(e => e.Entity.SanPhamId == productId && e.State != EntityState.Deleted && e.Entity.IsActive)
            .Select(e => e.Entity).ToList();
        if (YukiGamingStore.Shared.ColorStockRules.IsTracked(activeVariants.Count))
            product.SoLuongTon = activeVariants.Sum(v => v.SoLuongTon);
        else
            foreach (var variant in activeVariants) variant.SoLuongTon = product.SoLuongTon;

        await _db.SaveChangesAsync();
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

    // Trùng slug thì thêm -2, -3...: hai sản phẩm cùng slug thì trang chi tiết chỉ mở được một cái,
    // còn bảng san_pham_2nd có ràng buộc UNIQUE nên trùng sẽ lỗi khi lưu.
    private static async Task<string> UniqueSlugAsync(string baseSlug, Func<string, Task<bool>> isTaken)
    {
        var slug = baseSlug;
        for (var n = 2; await isTaken(slug); n++) slug = $"{baseSlug}-{n}";
        return slug;
    }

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
