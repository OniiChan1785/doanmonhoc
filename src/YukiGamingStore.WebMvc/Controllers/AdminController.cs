using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Helpers;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

[Authorize(Roles = "admin")]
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
        ViewBag.TrangThaiCounts = await _db.DonHangs
            .Where(x => x.DeletedAt == null)
            .GroupBy(x => x.TrangThaiDonHang)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Status, g => g.Count);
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
    [IgnoreAntiforgeryToken]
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
        return View("SanPham2ndForm", new SanPham2nd { IsActive = true, NgayTao = DateTime.Now });
    }

    [HttpPost("san-pham-2nd")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> StoreSanPham2nd(SanPham2nd input)
    {
        if (string.IsNullOrWhiteSpace(input.Ten) || string.IsNullOrWhiteSpace(input.AnhChinh))
        {
            ViewBag.Error = "Vui lòng nhập tên và ảnh chính.";
            ViewBag.FormAction = "/admin/san-pham-2nd";
            ViewBag.FormTitle = "Thêm sản phẩm 2ND";
            return View("SanPham2ndForm", input);
        }

        input.Id = 0;
        input.Slug = NormalizeSlug(input.Slug, input.Ten);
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
        return View("SanPham2ndForm", item);
    }

    [HttpPost("san-pham-2nd/{id:long}")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> UpdateSanPham2nd(long id, SanPham2nd input)
    {
        var item = await _db.SanPham2nds.FindAsync(id);
        if (item == null) return NotFound();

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
        item.Tag = input.Tag;
        item.AnhChinh = input.AnhChinh;
        item.AnhPhu = input.AnhPhu;
        item.IsActive = input.IsActive;
        item.NgayCapNhat = DateTime.Now;
        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = "Đã cập nhật sản phẩm 2ND.";
        return Redirect("/admin/san-pham-2nd");
    }

    [HttpPost("san-pham-2nd/{id:long}/trang-thai")]
    [IgnoreAntiforgeryToken]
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
        if (order != null && order.TrangThaiDonHang != trangThai)
        {
            var oldStatus = ViewHelpers.StatusText(order.TrangThaiDonHang);
            order.TrangThaiDonHang = trangThai;
            order.UpdatedAt = DateTime.Now;
            if (trangThai == "da_giao") order.TrangThaiThanhToan = "da_thanh_toan";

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

            await _db.SaveChangesAsync();
        }
        return Redirect($"/admin/don-hang/{id}");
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

    [HttpPost("tai-khoan")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> StoreTaiKhoan(string hoTen, string email, string matKhau, string? soDienThoai, string role)
    {
        if (string.IsNullOrWhiteSpace(hoTen) || string.IsNullOrWhiteSpace(email))
        {
            ViewBag.Error = "Vui lòng nhập họ tên và email.";
            ViewBag.FormAction = "/admin/tai-khoan";
            ViewBag.FormTitle = "Thêm tài khoản";
            return View("TaiKhoanForm", new TaiKhoan { HoTen = hoTen, Email = email, SoDienThoai = soDienThoai, Role = role });
        }
        if (await _db.TaiKhoans.AnyAsync(x => x.Email == email && x.DeletedAt == null))
        {
            ViewBag.Error = "Email này đã được sử dụng.";
            ViewBag.FormAction = "/admin/tai-khoan";
            ViewBag.FormTitle = "Thêm tài khoản";
            return View("TaiKhoanForm", new TaiKhoan { HoTen = hoTen, Email = email, SoDienThoai = soDienThoai, Role = role });
        }
        if (string.IsNullOrEmpty(matKhau) || matKhau.Length < 8)
        {
            ViewBag.Error = "Mật khẩu tối thiểu 8 ký tự.";
            ViewBag.FormAction = "/admin/tai-khoan";
            ViewBag.FormTitle = "Thêm tài khoản";
            return View("TaiKhoanForm", new TaiKhoan { HoTen = hoTen, Email = email, SoDienThoai = soDienThoai, Role = role });
        }

        _db.TaiKhoans.Add(new TaiKhoan
        {
            HoTen = hoTen,
            Email = email,
            MatKhau = BCrypt.Net.BCrypt.HashPassword(matKhau),
            SoDienThoai = soDienThoai,
            Role = string.IsNullOrWhiteSpace(role) ? "customer" : role,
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
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> UpdateTaiKhoan(long id, string hoTen, string email, string? matKhauMoi, string? soDienThoai, string role)
    {
        var item = await _db.TaiKhoans.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null);
        if (item == null) return NotFound();
        if (string.IsNullOrWhiteSpace(hoTen) || string.IsNullOrWhiteSpace(email))
        {
            ViewBag.Error = "Vui lòng nhập họ tên và email.";
            ViewBag.FormAction = $"/admin/tai-khoan/{id}";
            ViewBag.FormTitle = "Sửa tài khoản";
            return View("TaiKhoanForm", item);
        }
        if (await _db.TaiKhoans.AnyAsync(x => x.Id != id && x.Email == email && x.DeletedAt == null))
        {
            ViewBag.Error = "Email này đã được tài khoản khác sử dụng.";
            ViewBag.FormAction = $"/admin/tai-khoan/{id}";
            ViewBag.FormTitle = "Sửa tài khoản";
            return View("TaiKhoanForm", item);
        }

        item.HoTen = hoTen;
        item.Email = email;
        item.SoDienThoai = soDienThoai;
        if (item.Role != "admin")
            item.Role = string.IsNullOrWhiteSpace(role) ? item.Role : role;
        if (!string.IsNullOrWhiteSpace(matKhauMoi))
        {
            if (matKhauMoi.Length < 8)
            {
                ViewBag.Error = "Mật khẩu mới tối thiểu 8 ký tự.";
                ViewBag.FormAction = $"/admin/tai-khoan/{id}";
                ViewBag.FormTitle = "Sửa tài khoản";
                return View("TaiKhoanForm", item);
            }
            item.MatKhau = BCrypt.Net.BCrypt.HashPassword(matKhauMoi);
        }
        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = "Đã cập nhật tài khoản.";
        return Redirect("/admin/tai-khoan");
    }

    [HttpPost("tai-khoan/{id:long}/xoa")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> DeleteTaiKhoan(long id)
    {
        var item = await _db.TaiKhoans.FindAsync(id);
        if (item != null && item.Role != "admin")
        {
            item.DeletedAt = DateTime.Now;
            item.IsActive = false;
            await _db.SaveChangesAsync();
            TempData["AdminMsg"] = "Đã xóa tài khoản.";
        }
        return Redirect("/admin/tai-khoan");
    }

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

    [HttpGet("danh-muc/{id:long}/sua")]
    public async Task<IActionResult> DanhMucEdit(long id)
    {
        var item = await _db.DanhMucs.FindAsync(id);
        return item == null ? NotFound() : View(item);
    }

    [HttpPost("danh-muc/{id:long}")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> UpdateDanhMuc(long id, string ten, string slug, int thuTu = 0)
    {
        var item = await _db.DanhMucs.FindAsync(id);
        if (item == null) return NotFound();
        if (string.IsNullOrWhiteSpace(ten) || string.IsNullOrWhiteSpace(slug))
        {
            ViewBag.Error = "Vui lòng nhập tên và slug.";
            return View("DanhMucEdit", item);
        }

        item.Ten = ten;
        item.Slug = slug;
        item.ThuTu = thuTu;
        await _db.SaveChangesAsync();
        TempData["AdminMsg"] = "Đã cập nhật danh mục.";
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
    public async Task<IActionResult> StoreMaGiamGia(
        string maCode, string loai, decimal giaTri, decimal giaTriDonToiThieu,
        int? soLanSuDungToiDa, DateTime? ngayBatDau, DateTime? ngayHetHan)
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
                NgayBatDau = ngayBatDau,
                NgayHetHan = ngayHetHan,
                TrangThai = true,
                CreatedAt = DateTime.Now,
                UpdatedAt = DateTime.Now
            });
            await _db.SaveChangesAsync();
        }
        return Redirect("/admin/ma-giam-gia");
    }

    [HttpGet("ma-giam-gia/{id:long}/sua")]
    public async Task<IActionResult> MaGiamGiaEdit(long id)
    {
        var item = await _db.MaGiamGias.FindAsync(id);
        return item == null ? NotFound() : View(item);
    }

    [HttpPost("ma-giam-gia/{id:long}")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> UpdateMaGiamGia(
        long id, string maCode, string loai, decimal giaTri, decimal giaTriDonToiThieu,
        int? soLanSuDungToiDa, DateTime? ngayBatDau, DateTime? ngayHetHan)
    {
        var item = await _db.MaGiamGias.FindAsync(id);
        if (item == null) return NotFound();
        if (string.IsNullOrWhiteSpace(maCode))
        {
            ViewBag.Error = "Vui lòng nhập mã.";
            return View("MaGiamGiaEdit", item);
        }

        item.MaCode = maCode.Trim().ToUpperInvariant();
        item.Loai = string.IsNullOrWhiteSpace(loai) ? "phan_tram" : loai;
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

    [HttpPost("lien-he/{id:long}/phan-hoi")]
    [IgnoreAntiforgeryToken]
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
            await _emailSender.SendAsync(
                item.Email,
                "YukiGamingStore đã phản hồi yêu cầu của bạn",
                $"""
                <p>Xin chào {item.HoTen},</p>
                <p>Cảm ơn bạn đã liên hệ với YukiGamingStore. Đây là phản hồi cho yêu cầu "{item.ChuDe}" của bạn:</p>
                <blockquote>{noiDungPhanHoi}</blockquote>
                <p>— Đội ngũ YukiGamingStore</p>
                """,
                HttpContext.RequestAborted);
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
        TempData["AdminMsg"] = "Đã gửi phản hồi tới " + item.Email;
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
