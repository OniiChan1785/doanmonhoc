using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

public class DonHangController : Controller
{
    private readonly YukiDbContext _db;
    public DonHangController(YukiDbContext db) => _db = db;

    // GET /don-hang/thanh-cong/{ma} — trang đặt hàng thành công (công khai)
    [HttpGet("/don-hang/thanh-cong/{ma}")]
    public async Task<IActionResult> Success(string ma)
    {
        var don = await _db.DonHangs.FirstOrDefaultAsync(d => d.MaDonHang == ma);
        if (don == null) return NotFound();
        return View(don);
    }

    // GET /don-hang — lịch sử đơn hàng của tôi
    [HttpGet("/don-hang")]
    [Authorize]
    public async Task<IActionResult> Index(string? status)
    {
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var q = _db.DonHangs.Include(d => d.ChiTiets)
            .Where(d => d.TaiKhoanId == uid && d.DeletedAt == null);
        if (!string.IsNullOrEmpty(status)) q = q.Where(d => d.TrangThaiDonHang == status);
        var list = await q.OrderByDescending(d => d.Id).ToListAsync();
        ViewBag.Status = status ?? "";
        return View(list);
    }

    // GET /don-hang/{ma} — chi tiết đơn
    [HttpGet("/don-hang/{ma}")]
    [Authorize]
    public async Task<IActionResult> Show(string ma)
    {
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var don = await _db.DonHangs.Include(d => d.ChiTiets)
            .FirstOrDefaultAsync(d => d.MaDonHang == ma && d.TaiKhoanId == uid);
        if (don == null) return NotFound();
        return View(don);
    }

    // POST /don-hang/{ma}/huy — hủy đơn
    [HttpPost("/don-hang/{ma}/huy")]
    [Authorize]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Cancel(string ma)
    {
        var uid = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var don = await _db.DonHangs.FirstOrDefaultAsync(d => d.MaDonHang == ma && d.TaiKhoanId == uid);
        if (don == null) return NotFound();
        if (don.TrangThaiDonHang is "cho_xac_nhan" or "dang_chuan_bi")
        {
            don.TrangThaiDonHang = "da_huy";
            don.UpdatedAt = DateTime.Now;
            await _db.SaveChangesAsync();
            TempData["OrderMsg"] = "Đã hủy đơn hàng.";
        }
        else
        {
            TempData["OrderErr"] = "Đơn hàng không thể hủy ở trạng thái hiện tại.";
        }
        return Redirect("/don-hang/" + ma);
    }
}
