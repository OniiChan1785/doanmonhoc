using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

[Authorize(Roles = "admin")]
[Route("admin")]
public class AdminController : Controller
{
    private readonly YukiDbContext _db;
    private readonly IWebHostEnvironment _env;
    public AdminController(YukiDbContext db, IWebHostEnvironment env)
    {
        _db = db;
        _env = env;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        ViewBag.DoanhThu = await _db.DonHangs.Where(x => x.TrangThaiDonHang == "da_giao").SumAsync(x => x.TongTien);
        ViewBag.SoDon = await _db.DonHangs.CountAsync(x => x.DeletedAt == null);
        ViewBag.ChoXuLy = await _db.DonHangs.CountAsync(x => x.TrangThaiDonHang == "cho_xac_nhan" && x.DeletedAt == null);
        ViewBag.SoSanPham = await _db.SanPhams.CountAsync(x => x.DeletedAt == null);
        ViewBag.SoNguoiDung = await _db.TaiKhoans.CountAsync(x => x.DeletedAt == null);
        ViewBag.DonMoi = await _db.DonHangs.Include(x => x.TaiKhoan)
            .Where(x => x.DeletedAt == null)
            .OrderByDescending(x => x.CreatedAt)
            .Take(6)
            .ToListAsync();
        ViewBag.DoanhThu7Ngay = await RevenueDays(7);
        return View();
    }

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
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> StoreSanPham(SanPham input, string? imagePath, List<IFormFile>? hinhAnh, List<ProductVariantInput>? variants)
    {
        if (!ModelState.IsValid)
        {
            await LoadProductFormData();
            ViewBag.FormAction = "/admin/san-pham";
            ViewBag.FormTitle = "Thêm sản phẩm";
            ViewBag.ImagePath = imagePath ?? "";
            ViewBag.Variants = variants ?? new List<ProductVariantInput>();
            return View("SanPhamForm", input);
        }

        input.Id = 0;
        input.Slug = NormalizeSlug(input.Slug, input.Ten);
        input.NgayTao = DateTime.Now;
        input.NgayCapNhat = DateTime.Now;
        _db.SanPhams.Add(input);
        await _db.SaveChangesAsync();
        await UpsertMainImage(input.Id, imagePath);
        await StoreUploadedImages(input.Id, hinhAnh);
        await SaveProductVariants(input.Id, variants);
        TempData["AdminMsg"] = "Đã thêm sản phẩm mới.";
        return Redirect("/admin/san-pham");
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
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> UpdateSanPham(long id, SanPham input, string? imagePath, List<IFormFile>? hinhAnh, List<long>? xoaAnh, List<ProductVariantInput>? variants)
    {
        var item = await _db.SanPhams
            .Include(x => x.HinhAnhs)
            .Include(x => x.BienThes)
            .FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null);
        if (item == null) return NotFound();

        item.DanhMucId = input.DanhMucId;
        item.ThuongHieuId = input.ThuongHieuId;
        item.Ten = input.Ten;
        item.Slug = NormalizeSlug(input.Slug, input.Ten);
        item.MoTaNgan = input.MoTaNgan;
        item.MoTaDayDu = input.MoTaDayDu;
        item.GiaBan = input.GiaBan;
        item.GiaGoc = input.GiaGoc;
        item.SoLuongTon = input.SoLuongTon;
        item.DiemDanhGia = input.DiemDanhGia;
        item.SoLuongDanhGia = input.SoLuongDanhGia;
        item.IsHot = input.IsHot;
        item.IsSale = input.IsSale;
        item.IsActive = input.IsActive;
        item.NgayCapNhat = DateTime.Now;

        await DeleteProductImages(item, xoaAnh);
        await UpsertMainImage(item.Id, imagePath);
        await StoreUploadedImages(item.Id, hinhAnh);
        await SaveProductVariants(item.Id, variants);
        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = "Đã cập nhật sản phẩm.";
        return Redirect("/admin/san-pham");
    }

    [HttpPost("san-pham/{id:long}/xoa")]
    [IgnoreAntiforgeryToken]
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
    [IgnoreAntiforgeryToken]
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

    [HttpGet("don-hang")]
    public async Task<IActionResult> DonHang(string? status)
    {
        var query = _db.DonHangs.Include(x => x.TaiKhoan).Where(x => x.DeletedAt == null);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.TrangThaiDonHang == status);
        ViewBag.Status = status;
        return View(await query.OrderByDescending(x => x.CreatedAt).ToListAsync());
    }

    [HttpGet("don-hang/{id:long}")]
    public async Task<IActionResult> DonHangShow(long id)
    {
        var order = await _db.DonHangs.Include(x => x.TaiKhoan).Include(x => x.ChiTiets).FirstOrDefaultAsync(x => x.Id == id);
        return order == null ? NotFound() : View(order);
    }

    [HttpPost("don-hang/{id:long}/trang-thai")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> UpdateDonHangStatus(long id, string trangThai)
    {
        var order = await _db.DonHangs.FindAsync(id);
        if (order != null)
        {
            order.TrangThaiDonHang = trangThai;
            order.UpdatedAt = DateTime.Now;
            if (trangThai == "da_giao") order.TrangThaiThanhToan = "da_thanh_toan";
            await _db.SaveChangesAsync();
        }
        return Redirect($"/admin/don-hang/{id}");
    }

    [HttpGet("tai-khoan")]
    public async Task<IActionResult> TaiKhoan() =>
        View(await _db.TaiKhoans.Where(x => x.DeletedAt == null).OrderByDescending(x => x.NgayTao).ToListAsync());

    [HttpPost("tai-khoan/{id:long}/trang-thai")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> ToggleTaiKhoan(long id)
    {
        var item = await _db.TaiKhoans.FindAsync(id);
        if (item != null && item.Role != "admin")
        {
            item.IsActive = !item.IsActive;
            await _db.SaveChangesAsync();
        }
        return Redirect("/admin/tai-khoan");
    }

    [HttpGet("danh-muc")]
    public async Task<IActionResult> DanhMuc() =>
        View(await _db.DanhMucs.Include(x => x.SanPhams).OrderBy(x => x.ThuTu).ToListAsync());

    [HttpPost("danh-muc")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> StoreDanhMuc(string ten, string slug, string? moTa, int thuTu = 0)
    {
        if (!string.IsNullOrWhiteSpace(ten) && !string.IsNullOrWhiteSpace(slug))
        {
            _db.DanhMucs.Add(new DanhMuc { Ten = ten, Slug = slug, MoTa = moTa, ThuTu = thuTu, IsActive = true, NgayTao = DateTime.Now });
            await _db.SaveChangesAsync();
        }
        return Redirect("/admin/danh-muc");
    }

    [HttpPost("danh-muc/{id:long}/trang-thai")]
    [IgnoreAntiforgeryToken]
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
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> StoreMaGiamGia(string maCode, string loai, decimal giaTri, decimal giaTriDonToiThieu, int? soLanSuDungToiDa)
    {
        if (!string.IsNullOrWhiteSpace(maCode))
        {
            _db.MaGiamGias.Add(new MaGiamGia
            {
                MaCode = maCode.Trim().ToUpperInvariant(),
                Loai = string.IsNullOrWhiteSpace(loai) ? "phan_tram" : loai,
                GiaTri = giaTri,
                GiaTriDonToiThieu = giaTriDonToiThieu,
                SoLanSuDungToiDa = soLanSuDungToiDa,
                TrangThai = true,
                CreatedAt = DateTime.Now,
                UpdatedAt = DateTime.Now
            });
            await _db.SaveChangesAsync();
        }
        return Redirect("/admin/ma-giam-gia");
    }

    [HttpPost("ma-giam-gia/{id:long}/trang-thai")]
    [IgnoreAntiforgeryToken]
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
    [IgnoreAntiforgeryToken]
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

    [HttpGet("nha-phan-phoi")]
    public async Task<IActionResult> NhaPhanPhoi() =>
        View(await _db.NhaPhanPhois.Where(x => x.DeletedAt == null).OrderBy(x => x.Ten).ToListAsync());

    [HttpPost("nha-phan-phoi")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> StoreNhaPhanPhoi(string ten, string? email, string? sdt, string? quocGia, string? ghiChu)
    {
        if (!string.IsNullOrWhiteSpace(ten))
        {
            _db.NhaPhanPhois.Add(new NhaPhanPhoi
            {
                Ten = ten,
                Email = email,
                Sdt = sdt,
                QuocGia = quocGia,
                GhiChu = ghiChu,
                Icon = "fa-solid fa-truck-field",
                TrangThai = "active",
                CreatedAt = DateTime.Now,
                UpdatedAt = DateTime.Now
            });
            await _db.SaveChangesAsync();
        }
        return Redirect("/admin/nha-phan-phoi");
    }

    private async Task<List<RevenuePoint>> RevenueDays(int days)
    {
        var from = DateTime.Today.AddDays(-(days - 1));
        var orders = await _db.DonHangs
            .Where(x => x.TrangThaiDonHang == "da_giao" && x.CreatedAt >= from)
            .ToListAsync();
        return Enumerable.Range(0, days)
            .Select(i =>
            {
                var day = from.AddDays(i);
                var dayOrders = orders.Where(x => x.CreatedAt?.Date == day.Date).ToList();
                return new RevenuePoint(day.ToString("dd/MM"), dayOrders.Sum(x => x.TongTien), dayOrders.Count);
            })
            .ToList();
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

        foreach (var file in files.Where(x => x.Length > 0 && x.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)))
        {
            var ext = Path.GetExtension(file.FileName);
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

    private async Task SaveProductVariants(long productId, List<ProductVariantInput>? variants)
    {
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
            item.SoLuongTon = input.SoLuongTon;
            item.IsActive = input.IsActive;
        }

        await _db.SaveChangesAsync();
    }

    private static string NormalizeSlug(string? slug, string fallback)
    {
        slug = string.IsNullOrWhiteSpace(slug) ? fallback : slug;
        slug = slug.Trim().ToLowerInvariant();
        var chars = slug.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray();
        return string.Join("-", new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
    }

    public record RevenuePoint(string Label, decimal Amount, int Orders);

    public class ProductVariantInput
    {
        public long? Id { get; set; }
        public string? TenBienThe { get; set; }
        public string? MaHex { get; set; }
        public long? HinhAnhId { get; set; }
        public decimal GiaChenhLech { get; set; }
        public int SoLuongTon { get; set; }
        public bool IsActive { get; set; } = true;
    }
}
