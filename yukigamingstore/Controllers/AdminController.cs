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
    public AdminController(YukiDbContext db) => _db = db;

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

    public record RevenuePoint(string Label, decimal Amount, int Orders);
}
