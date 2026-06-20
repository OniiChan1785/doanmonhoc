using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

public class SetupController : Controller
{
    private readonly YukiDbContext _db;
    public SetupController(YukiDbContext db) => _db = db;

    [HttpGet("/setups")]
    public async Task<IActionResult> Index()
    {
        var setups = await _db.Setups.OrderBy(s => s.ThuTu).ThenBy(s => s.Id).ToListAsync();
        return View(setups);
    }
}
