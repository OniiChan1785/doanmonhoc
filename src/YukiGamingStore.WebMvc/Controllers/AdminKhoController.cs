using System.Net.Mail;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Integrations.Admin;
using YukiGamingStore.Integrations.Catalog;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

// Nhà phân phối (logo hiện ở mục "Các hãng hợp tác" cuối trang chủ) và phiếu nhập hàng làm tăng tồn kho.
[Authorize(Roles = StaffAccess.AdminRoles)] // nhân viên chỉ mở được một số trang, xem StaffAccess
[StaffAccessFilter]
[AdminServiceUnavailableFilter] // sản phẩm đọc qua API CatalogService; service tắt thì báo 503
[Route("admin")]
public class AdminKhoController : Controller
{
    private static readonly string[] SupplierStatuses = { "active", "paused", "ended" };
    private const int MaxLineQuantity = 10000;
    private const int SuggestedRestockQuantity = 10;

    private readonly YukiDbContext _db;
    private readonly IWebHostEnvironment _env;
    private readonly IStockApiClient _stock;
    private readonly AdminCatalogApiClient _catalog;
    private readonly ILogger<AdminKhoController> _logger;

    public AdminKhoController(YukiDbContext db, IWebHostEnvironment env, IStockApiClient stock, AdminCatalogApiClient catalog, ILogger<AdminKhoController> logger)
    {
        _db = db;
        _env = env;
        _stock = stock;
        _catalog = catalog;
        _logger = logger;
    }

    private ViewResult AdminView(string name, object? model = null) => View($"~/Views/Admin/{name}.cshtml", model);

    // ===== Nhà phân phối =====

    [HttpGet("nha-phan-phoi")]
    public async Task<IActionResult> NhaPhanPhoi(CancellationToken cancellationToken)
    {
        var suppliers = await _db.NhaPhanPhois.AsNoTracking()
            .Where(x => x.DeletedAt == null)
            .OrderByDescending(x => x.HienTrangChu).ThenBy(x => x.ThuTu).ThenBy(x => x.Ten)
            .ToListAsync(cancellationToken);

        var receipts = await _db.PhieuNhaps.AsNoTracking()
            .Where(p => p.TrangThai == "hoan_tat")
            .GroupBy(p => p.NhaPhanPhoiId)
            .Select(g => new { Id = g.Key, Total = g.Sum(p => p.TongTien), Count = g.Count(), Last = g.Max(p => p.CreatedAt) })
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var productCounts = await _db.ChiTietPhieuNhaps.AsNoTracking()
            .Where(c => c.PhieuNhap!.TrangThai == "hoan_tat")
            .GroupBy(c => c.PhieuNhap!.NhaPhanPhoiId)
            .Select(g => new { Id = g.Key, Products = g.Select(c => c.SanPhamId).Distinct().Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Products, cancellationToken);

        var rows = suppliers.Select(s =>
        {
            receipts.TryGetValue(s.Id, out var r);
            return new SupplierRow(s, r?.Total ?? 0, r?.Count ?? 0, r?.Last, productCounts.GetValueOrDefault(s.Id));
        }).ToList();
        return AdminView("NhaPhanPhoi", rows);
    }

    [HttpGet("nha-phan-phoi/them")]
    public IActionResult NhaPhanPhoiCreate() =>
        SupplierForm(new NhaPhanPhoi { TrangThai = "active", HienTrangChu = true }, null);

    [HttpPost("nha-phan-phoi")]
    public async Task<IActionResult> StoreNhaPhanPhoi(NhaPhanPhoi input, IFormFile? logoFile, CancellationToken cancellationToken)
    {
        var item = new NhaPhanPhoi { Icon = "fa-solid fa-truck-field", CreatedAt = DateTime.Now };
        var error = await ApplySupplierInputAsync(item, input, logoFile, cancellationToken);
        if (error != null) return SupplierForm(input, error);

        _db.NhaPhanPhois.Add(item);
        await _db.SaveChangesAsync(cancellationToken);
        TempData["AdminMsg"] = $"Đã thêm nhà phân phối \"{item.Ten}\".";
        return Redirect("/admin/nha-phan-phoi");
    }

    [HttpGet("nha-phan-phoi/{id:long}/sua")]
    public async Task<IActionResult> NhaPhanPhoiEdit(long id, CancellationToken cancellationToken)
    {
        var item = await _db.NhaPhanPhois.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, cancellationToken);
        return item == null ? NotFound() : SupplierForm(item, null);
    }

    [HttpPost("nha-phan-phoi/{id:long}")]
    public async Task<IActionResult> UpdateNhaPhanPhoi(long id, NhaPhanPhoi input, IFormFile? logoFile, CancellationToken cancellationToken)
    {
        var item = await _db.NhaPhanPhois.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, cancellationToken);
        if (item == null) return NotFound();

        var error = await ApplySupplierInputAsync(item, input, logoFile, cancellationToken);
        if (error != null)
        {
            input.Id = id;
            input.Logo = item.Logo;
            return SupplierForm(input, error);
        }

        await _db.SaveChangesAsync(cancellationToken);
        TempData["AdminMsg"] = $"Đã cập nhật nhà phân phối \"{item.Ten}\".";
        return Redirect("/admin/nha-phan-phoi");
    }

    // Xóa mềm: phiếu nhập cũ vẫn giữ tên nhà phân phối để tra cứu lịch sử.
    [HttpPost("nha-phan-phoi/{id:long}/xoa")]
    public async Task<IActionResult> DeleteNhaPhanPhoi(long id, CancellationToken cancellationToken)
    {
        var item = await _db.NhaPhanPhois.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, cancellationToken);
        if (item != null)
        {
            item.DeletedAt = DateTime.Now;
            item.HienTrangChu = false;
            item.UpdatedAt = DateTime.Now;
            await _db.SaveChangesAsync(cancellationToken);
            TempData["AdminMsg"] = $"Đã xóa nhà phân phối \"{item.Ten}\".";
        }
        return Redirect("/admin/nha-phan-phoi");
    }

    [HttpPost("nha-phan-phoi/{id:long}/trang-chu")]
    public async Task<IActionResult> ToggleTrangChu(long id, CancellationToken cancellationToken)
    {
        var item = await _db.NhaPhanPhois.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, cancellationToken);
        if (item == null) return NotFound();
        if (!item.HienTrangChu && string.IsNullOrWhiteSpace(item.Logo))
        {
            TempData["AdminError"] = $"\"{item.Ten}\" chưa có logo nên chưa thể hiện ở trang chủ. Hãy sửa và tải logo lên trước.";
            return Redirect("/admin/nha-phan-phoi");
        }
        item.HienTrangChu = !item.HienTrangChu;
        item.UpdatedAt = DateTime.Now;
        await _db.SaveChangesAsync(cancellationToken);
        return Redirect("/admin/nha-phan-phoi");
    }

    private ViewResult SupplierForm(NhaPhanPhoi model, string? error)
    {
        ViewBag.Error = error;
        ViewBag.FormAction = model.Id > 0 ? $"/admin/nha-phan-phoi/{model.Id}" : "/admin/nha-phan-phoi";
        ViewBag.FormTitle = model.Id > 0 ? "Sửa nhà phân phối" : "Thêm nhà phân phối";
        return AdminView("NhaPhanPhoiForm", model);
    }

    // Kiểm tra hết rồi mới lưu logo lên đĩa, để form sai không để lại file mồ côi.
    private async Task<string?> ApplySupplierInputAsync(NhaPhanPhoi item, NhaPhanPhoi input, IFormFile? logoFile, CancellationToken cancellationToken)
    {
        var ten = input.Ten?.Trim() ?? "";
        var email = string.IsNullOrWhiteSpace(input.Email) ? null : input.Email.Trim();
        var website = string.IsNullOrWhiteSpace(input.Website) ? null : input.Website.Trim();
        var hasNewLogo = logoFile != null && logoFile.Length > 0;

        if (ten.Length == 0) return "Vui lòng nhập tên nhà phân phối.";
        if (ten.Length > 200) return "Tên nhà phân phối tối đa 200 ký tự.";
        if (await _db.NhaPhanPhois.AnyAsync(x => x.Ten == ten && x.DeletedAt == null && x.Id != item.Id, cancellationToken))
            return $"Đã có nhà phân phối tên \"{ten}\".";
        if (input.Sdt?.Trim().Length > 30) return "Số điện thoại tối đa 30 ký tự.";
        if (input.QuocGia?.Trim().Length > 100) return "Quốc gia tối đa 100 ký tự.";
        if (email?.Length > 254 || website?.Length > 500) return "Email hoặc website quá dài.";
        if (input.MoTa?.Trim().Length > 2000 || input.GhiChu?.Trim().Length > 2000) return "Mô tả và ghi chú tối đa 2.000 ký tự.";
        if (email != null && !MailAddress.TryCreate(email, out _)) return "Email không hợp lệ.";
        if (website != null && !(Uri.TryCreate(website, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"))
            return "Website phải là địa chỉ bắt đầu bằng http:// hoặc https://.";
        if (!SupplierStatuses.Contains(input.TrangThai)) return "Trạng thái hợp tác không hợp lệ.";
        if (input.ThuTu is < 0 or > 999) return "Thứ tự hiển thị phải từ 0 đến 999.";
        if (hasNewLogo && !UploadHelper.TryGetImageExtension(logoFile, out _))
            return "Logo phải là ảnh JPG, PNG, WEBP hoặc GIF và nhỏ hơn 8MB.";
        if (input.HienTrangChu && !hasNewLogo && string.IsNullOrWhiteSpace(item.Logo))
            return "Cần tải logo lên để hiển thị ở mục \"Các hãng hợp tác\" trên trang chủ.";

        if (hasNewLogo) item.Logo = await StoreLogoAsync(logoFile!, cancellationToken);
        item.Ten = ten;
        item.Email = email;
        item.Website = website;
        item.Sdt = input.Sdt?.Trim();
        item.QuocGia = input.QuocGia?.Trim();
        item.MoTa = input.MoTa?.Trim();
        item.GhiChu = input.GhiChu?.Trim();
        item.TrangThai = input.TrangThai;
        item.HopDongDen = input.HopDongDen;
        item.ThuTu = input.ThuTu;
        item.HienTrangChu = input.HienTrangChu;
        item.UpdatedAt = DateTime.Now;
        return null;
    }

    private async Task<string> StoreLogoAsync(IFormFile file, CancellationToken cancellationToken)
    {
        UploadHelper.TryGetImageExtension(file, out var ext);
        var uploadDir = Path.Combine(_env.WebRootPath, "uploads", "partners");
        Directory.CreateDirectory(uploadDir);
        var fileName = $"{DateTime.Now:yyyyMMddHHmmssfff}_{Guid.NewGuid():N}{ext}";
        await using (var stream = System.IO.File.Create(Path.Combine(uploadDir, fileName)))
        {
            await file.CopyToAsync(stream, cancellationToken);
        }
        return $"uploads/partners/{fileName}";
    }

    // ===== Nhập hàng =====

    [HttpGet("nhap-hang")]
    public async Task<IActionResult> NhapHang(long? ncc, CancellationToken cancellationToken)
    {
        var query = _db.PhieuNhaps.AsNoTracking().Include(p => p.NhaPhanPhoi).AsQueryable();
        if (ncc.HasValue) query = query.Where(p => p.NhaPhanPhoiId == ncc);

        var monthStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        ViewBag.Suppliers = await _db.NhaPhanPhois.AsNoTracking().Where(x => x.DeletedAt == null).OrderBy(x => x.Ten).ToListAsync(cancellationToken);
        ViewBag.Ncc = ncc;
        ViewBag.TongThangNay = await _db.PhieuNhaps.Where(p => p.TrangThai == "hoan_tat" && p.CreatedAt >= monthStart).SumAsync(p => p.TongTien, cancellationToken);
        ViewBag.SoPhieuThangNay = await _db.PhieuNhaps.CountAsync(p => p.TrangThai == "hoan_tat" && p.CreatedAt >= monthStart, cancellationToken);
        var receipts = await query.OrderByDescending(p => p.Id).Take(200).ToListAsync(cancellationToken);
        // Người tạo phiếu: tài khoản nằm ở UserService (database riêng), lấy tên qua API.
        await UserLookup.FillAsync(HttpContext, receipts, p => p.TaiKhoanId, (p, user) => p.TaiKhoan = user);
        return AdminView("NhapHang", receipts);
    }

    [HttpGet("nhap-hang/tao")]
    public async Task<IActionResult> NhapHangCreate(long? ncc, [FromQuery(Name = "sap-het")] string? sapHet, CancellationToken cancellationToken)
    {
        var lines = new List<NhapHangLine>();
        // Nhận cả "?sap-het=1" (link từ Dashboard) lẫn "?sap-het=true": bool của ASP.NET Core không hiểu "1".
        if (sapHet is "1" || string.Equals(sapHet, "true", StringComparison.OrdinalIgnoreCase))
        {
            var lastPrices = await LastImportPricesAsync(cancellationToken);
            lines = (await _catalog.ProductsAsync(lowStock: AdminController.LowStockThreshold, cancellationToken: cancellationToken))
                .Select(p => new NhapHangLine { SanPhamId = p.Id, SoLuong = SuggestedRestockQuantity })
                .ToList();
            foreach (var line in lines) line.DonGia = lastPrices.GetValueOrDefault(line.SanPhamId);
        }
        return await ReceiptForm(ncc, null, lines, null, cancellationToken);
    }

    [HttpPost("nhap-hang")]
    public async Task<IActionResult> StoreNhapHang(long nhaPhanPhoiId, string? ghiChu, List<NhapHangLine>? lines, CancellationToken cancellationToken)
    {
        lines = (lines ?? new List<NhapHangLine>()).Where(l => l.SanPhamId > 0).ToList();
        ghiChu = string.IsNullOrWhiteSpace(ghiChu) ? null : ghiChu.Trim();

        var supplier = await _db.NhaPhanPhois.AsNoTracking().FirstOrDefaultAsync(x => x.Id == nhaPhanPhoiId && x.DeletedAt == null, cancellationToken);
        var productIds = lines.Select(l => l.SanPhamId).Distinct().ToList();
        var productRows = (await _catalog.ProductsAsync(cancellationToken: cancellationToken))
            .Where(p => productIds.Contains(p.Id))
            .ToDictionary(p => p.Id);
        var products = productRows.ToDictionary(p => p.Key, p => p.Value.Ten);
        // Tồn theo màu (Helpers/ColorStock.cs): sản phẩm có từ 2 màu đang bán thì mỗi dòng phải chọn đúng 1 màu đang bán;
        // sản phẩm 0-1 màu thì bỏ màu, nhập chung cho sản phẩm.
        string? colorError = null;
        foreach (var line in lines)
        {
            if (!productRows.TryGetValue(line.SanPhamId, out var product)) continue;
            if (!ColorStock.Tracked(product.BienThes)) { line.MauSac = null; continue; }
            var variant = ColorStock.TrackedVariant(product.BienThes, line.MauSac);
            if (variant == null) { colorError ??= $"Hãy chọn màu cho \"{product.Ten}\" (sản phẩm này giữ tồn kho riêng từng màu)."; continue; }
            line.MauSac = variant.TenBienThe;
        }

        var error = supplier == null ? "Vui lòng chọn nhà phân phối."
            : supplier.TrangThai != "active" ? $"\"{supplier.Ten}\" đang tạm ngưng hoặc đã kết thúc hợp tác, không thể nhập hàng."
            : lines.Count == 0 ? "Hãy thêm ít nhất 1 sản phẩm vào phiếu nhập."
            : lines.Any(l => l.SoLuong < 1 || l.SoLuong > MaxLineQuantity) ? $"Số lượng mỗi dòng phải từ 1 đến {MaxLineQuantity:N0}."
            : lines.Any(l => l.DonGia <= 0) ? "Giá nhập mỗi dòng phải lớn hơn 0."
            : lines.Any(l => l.DonGia > AdminController.MaxPrice) ? $"Giá nhập mỗi dòng tối đa {ViewHelpers.Vnd(AdminController.MaxPrice)}."
            : products.Count != productIds.Count ? "Có sản phẩm không tồn tại hoặc đã bị xóa, vui lòng chọn lại."
            : ghiChu?.Length > 500 ? "Ghi chú tối đa 500 ký tự."
            : colorError;
        if (error != null) return await ReceiptForm(nhaPhanPhoiId, ghiChu, lines, error, cancellationToken);

        var now = DateTime.Now;
        var receipt = new PhieuNhap
        {
            // 4 ký tự ngẫu nhiên: 2 phiếu gửi cùng mili-giây không trùng mã (trùng mã thì sổ kho coi là một phiếu).
            MaPhieu = $"PN{now:yyMMddHHmmssfff}{Random.Shared.Next(0x10000):X4}",
            NhaPhanPhoiId = nhaPhanPhoiId,
            TaiKhoanId = long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null,
            GhiChu = ghiChu,
            TrangThai = "hoan_tat",
            CreatedAt = now,
        };
        foreach (var line in lines)
        {
            receipt.ChiTiets.Add(new ChiTietPhieuNhap
            {
                SanPhamId = line.SanPhamId,
                TenSanPham = products[line.SanPhamId],
                MauSac = line.MauSac,
                SoLuong = line.SoLuong,
                DonGia = line.DonGia,
                ThanhTien = line.SoLuong * line.DonGia
            });
        }
        receipt.TongSoLuong = receipt.ChiTiets.Sum(c => c.SoLuong);
        receipt.TongTien = receipt.ChiTiets.Sum(c => c.ThanhTien);

        // Tồn kho thuộc database của CatalogService: cộng kho qua API TRƯỚC, rồi mới lưu phiếu (database của WebMvc).
        // Hết thời gian chờ hoặc lưu phiếu lỗi thì trừ lại (bù trừ, chỉ trừ nếu đã cộng). Đã bắt đầu thì làm cho xong,
        // không dừng theo trình duyệt (CancellationToken.None). CatalogService ghi sổ theo mã phiếu nên gọi lại không cộng hai lần.
        var stockLines = lines.Select(l => new StockApiLine(l.SanPhamId, l.MauSac, l.SoLuong)).ToList();
        StockApiResult received;
        try
        {
            received = await _stock.ReceiveAsync(receipt.MaPhieu, stockLines, CancellationToken.None);
        }
        catch (Exception exception) when (StockApiClientExtensions.IsUnavailable(exception))
        {
            _logger.LogWarning(exception, "CatalogService unavailable while receiving stock for {ReceiptCode}.", receipt.MaPhieu);
            // Có thể kho đã cộng xong rồi mới mất kết nối: trừ lại để không có hàng nhập mà thiếu phiếu.
            var message = await UndoReceiveAsync(receipt.MaPhieu, stockLines)
                ? "Dịch vụ sản phẩm đang tạm thời không phản hồi nên chưa nhập được kho. Phiếu chưa được lưu, vui lòng thử lại sau ít phút."
                : $"Dịch vụ sản phẩm không phản hồi, phiếu {receipt.MaPhieu} chưa được lưu và chưa rõ kho đã cộng hay chưa. Hãy kiểm tra tồn kho các sản phẩm này trước khi nhập lại.";
            return await ReceiptForm(nhaPhanPhoiId, ghiChu, lines, message, cancellationToken);
        }
        if (!received.Success)
            return await ReceiptForm(nhaPhanPhoiId, ghiChu, lines, received.Message ?? "Chưa nhập được kho.", cancellationToken);

        try
        {
            _db.PhieuNhaps.Add(receipt);
            await _db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Saving receipt {ReceiptCode} failed after stock was received; undoing the stock.", receipt.MaPhieu);
            await UndoReceiveAsync(receipt.MaPhieu, stockLines);
            throw;
        }

        TempData["AdminMsg"] = $"Đã nhập kho phiếu {receipt.MaPhieu}: {receipt.TongSoLuong} sản phẩm, {ViewHelpers.Vnd(receipt.TongTien)}.";
        return Redirect($"/admin/nhap-hang/{receipt.Id}");
    }

    private async Task<bool> UndoReceiveAsync(string receiptCode, IReadOnlyList<StockApiLine> lines)
    {
        try
        {
            var undone = await _stock.UnreceiveAsync(receiptCode, lines, CancellationToken.None, requireReceived: true);
            if (!undone.Success)
                _logger.LogError("Could not undo stock of receipt {ReceiptCode}: {Message}", receiptCode, undone.Message);
            return undone.Success;
        }
        catch (Exception exception) when (StockApiClientExtensions.IsUnavailable(exception))
        {
            _logger.LogError(exception, "Could not undo stock of receipt {ReceiptCode}; fix it manually.", receiptCode);
            return false;
        }
    }

    [HttpGet("nhap-hang/{id:long}")]
    public async Task<IActionResult> NhapHangShow(long id, CancellationToken cancellationToken)
    {
        var receipt = await _db.PhieuNhaps.AsNoTracking()
            .Include(p => p.NhaPhanPhoi)
            .Include(p => p.ChiTiets)
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (receipt == null) return NotFound();
        // Sản phẩm (tên, tồn hiện tại) nằm ở database của CatalogService: lấy theo lô qua API.
        var products = (await _catalog.ProductsByIdsAsync(receipt.ChiTiets.Select(c => c.SanPhamId), cancellationToken)).ToDictionary(p => p.Id);
        foreach (var line in receipt.ChiTiets) line.SanPham = products.GetValueOrDefault(line.SanPhamId);
        await UserLookup.FillAsync(HttpContext, new[] { receipt }, p => p.TaiKhoanId, (p, user) => p.TaiKhoan = user);
        return AdminView("NhapHangShow", receipt);
    }

    // Hủy phiếu = trừ lại số đã nhập. Nếu hàng đó đã bán bớt (tồn kho không đủ để trừ) thì không cho hủy.
    [HttpPost("nhap-hang/{id:long}/huy")]
    public async Task<IActionResult> CancelNhapHang(long id, CancellationToken cancellationToken)
    {
        var receipt = await _db.PhieuNhaps.AsNoTracking().Include(p => p.ChiTiets).FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (receipt == null) return NotFound();

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTime.Now;
        // Đổi trạng thái có điều kiện: bấm hủy 2 lần liên tiếp thì chỉ lần đầu trừ kho.
        var claimed = await _db.PhieuNhaps.Where(p => p.Id == id && p.TrangThai == "hoan_tat")
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.TrangThai, "da_huy").SetProperty(p => p.HuyLuc, now), cancellationToken);
        if (claimed == 0)
        {
            TempData["AdminError"] = "Phiếu này đã được hủy trước đó.";
            return Redirect($"/admin/nhap-hang/{id}");
        }

        // Trừ lại kho qua API CatalogService (hết hàng để trừ thì CatalogService từ chối, không trừ gì).
        // Trạng thái phiếu chỉ được lưu "đã hủy" khi kho đã trừ xong; không thì rollback.
        StockApiResult undone;
        try
        {
            undone = await _stock.UnreceiveAsync(receipt.MaPhieu,
                receipt.ChiTiets.Select(c => new StockApiLine(c.SanPhamId, c.MauSac, c.SoLuong)).ToList(), cancellationToken);
        }
        catch (Exception exception) when (StockApiClientExtensions.IsUnavailable(exception) && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "CatalogService unavailable while cancelling receipt {ReceiptCode}.", receipt.MaPhieu);
            await transaction.RollbackAsync(cancellationToken);
            TempData["AdminError"] = "Dịch vụ sản phẩm đang tạm thời không phản hồi nên chưa hủy được phiếu. Vui lòng thử lại sau ít phút.";
            return Redirect($"/admin/nhap-hang/{id}");
        }
        if (!undone.Success)
        {
            await transaction.RollbackAsync(cancellationToken);
            TempData["AdminError"] = undone.Message ?? "Không thể hủy phiếu.";
            return Redirect($"/admin/nhap-hang/{id}");
        }
        await transaction.CommitAsync(cancellationToken);
        TempData["AdminMsg"] = $"Đã hủy phiếu {receipt.MaPhieu} và trừ lại tồn kho.";
        return Redirect($"/admin/nhap-hang/{id}");
    }

    private async Task<IActionResult> ReceiptForm(long? supplierId, string? ghiChu, List<NhapHangLine> lines, string? error, CancellationToken cancellationToken)
    {
        var lastPrices = await LastImportPricesAsync(cancellationToken);
        var products = (await _catalog.ProductsAsync(cancellationToken: cancellationToken)).OrderBy(p => p.Ten).ToList();

        ViewBag.Error = error;
        return AdminView("NhapHangForm", new ReceiptFormModel(
            await _db.NhaPhanPhois.AsNoTracking().Where(x => x.DeletedAt == null && x.TrangThai == "active").OrderBy(x => x.Ten).ToListAsync(cancellationToken),
            products.Select(p => new ReceiptProductOption(p.Id, p.Ten, p.SoLuongTon, p.GiaBan, lastPrices.GetValueOrDefault(p.Id), p.MainImagePath(),
                ColorStock.Tracked(p.BienThes)
                    ? ColorStock.Active(p.BienThes).Select(v => new ReceiptColorOption(v.TenBienThe, v.SoLuongTon)).ToList()
                    : new List<ReceiptColorOption>())).ToList(),
            supplierId, ghiChu, lines));
    }

    // Giá nhập gần nhất của từng sản phẩm, dùng để điền sẵn khi tạo phiếu mới.
    private Task<Dictionary<long, decimal>> LastImportPricesAsync(CancellationToken cancellationToken) =>
        _db.ChiTietPhieuNhaps.AsNoTracking()
            .Where(c => c.PhieuNhap!.TrangThai == "hoan_tat")
            .GroupBy(c => c.SanPhamId)
            .Select(g => new { Id = g.Key, Price = g.OrderByDescending(c => c.Id).Select(c => c.DonGia).First() })
            .ToDictionaryAsync(x => x.Id, x => x.Price, cancellationToken);

    public sealed class NhapHangLine
    {
        public long SanPhamId { get; set; }
        public int SoLuong { get; set; }
        public decimal DonGia { get; set; }
        public string? MauSac { get; set; }
    }

    public record SupplierRow(NhaPhanPhoi Item, decimal TongTienNhap, int SoPhieu, DateTime? LanNhapCuoi, int SoSanPham);
    public record ReceiptProductOption(long Id, string Ten, int Ton, decimal GiaBan, decimal GiaNhapGanNhat, string Anh, List<ReceiptColorOption> Mau);
    public record ReceiptColorOption(string Ten, int Ton);
    public record ReceiptFormModel(List<NhaPhanPhoi> Suppliers, List<ReceiptProductOption> Products, long? SupplierId, string? GhiChu, List<NhapHangLine> Lines);
}
