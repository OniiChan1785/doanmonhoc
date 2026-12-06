using System.Security;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.Models;

namespace YukiGamingStore.Controllers;

// robots.txt và sitemap.xml cho công cụ tìm kiếm (Google...). Địa chỉ lấy theo tên miền đang truy cập
// nên chạy đúng cả trên máy (localhost) lẫn trên Azure.
public class SeoController(YukiDbContext db) : Controller
{
    private string BaseUrl => $"{Request.Scheme}://{Request.Host}";

    // Không cho lập chỉ mục các trang riêng tư hoặc không có nội dung công khai.
    [HttpGet("/robots.txt")]
    [ResponseCache(Duration = 3600)]
    public IActionResult Robots() => Content(
        "User-agent: *\n" +
        "Disallow: /admin\n" +
        "Disallow: /gio-hang\n" +
        "Disallow: /thanh-toan\n" +
        "Disallow: /don-hang\n" +
        "Disallow: /nguoi-dung\n" +
        "Disallow: /thong-bao\n" +
        "Disallow: /dev/\n" +
        $"Sitemap: {BaseUrl}/sitemap.xml\n",
        "text/plain", Encoding.UTF8);

    [HttpGet("/sitemap.xml")]
    [ResponseCache(Duration = 3600)]
    public async Task<IActionResult> Sitemap(CancellationToken cancellationToken)
    {
        var pages = new List<(string Path, DateTime? Modified)>
        {
            ("/", null), ("/products", null), ("/products-2nd", null), ("/setups", null), ("/gioi-thieu", null),
            ("/lien-he", null), ("/chinh-sach-bao-hanh", null), ("/chinh-sach-doi-tra", null),
            ("/chinh-sach-van-chuyen", null), ("/chinh-sach-bao-mat", null), ("/dieu-khoan-su-dung", null),
        };
        pages.AddRange((await db.SanPhams.AsNoTracking()
                .Where(p => p.IsActive && p.DeletedAt == null)
                .Select(p => new { p.Slug, p.NgayCapNhat }).ToListAsync(cancellationToken))
            .Select(p => ("/products/" + Uri.EscapeDataString(p.Slug), p.NgayCapNhat)));
        pages.AddRange((await db.SanPham2nds.AsNoTracking()
                .Where(p => p.IsActive)
                .Select(p => new { p.Slug, p.NgayCapNhat }).ToListAsync(cancellationToken))
            .Select(p => ("/products-2nd/" + Uri.EscapeDataString(p.Slug), p.NgayCapNhat)));

        var xml = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n");
        foreach (var (path, modified) in pages)
        {
            xml.Append("  <url><loc>").Append(SecurityElement.Escape(BaseUrl + path)).Append("</loc>");
            if (modified.HasValue) xml.Append("<lastmod>").Append(modified.Value.ToString("yyyy-MM-dd")).Append("</lastmod>");
            xml.Append("</url>\n");
        }
        xml.Append("</urlset>\n");
        return Content(xml.ToString(), "application/xml", Encoding.UTF8);
    }
}
