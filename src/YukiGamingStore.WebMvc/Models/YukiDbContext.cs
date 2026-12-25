using System.Text;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

// Database riêng của WebMvc (Database per Service). Sản phẩm, danh mục, thương hiệu, hàng 2ND (CatalogService),
// đơn hàng (OrderService), tài khoản (UserService), giỏ/mã giảm giá (CartService), giao dịch (PaymentService)
// KHÔNG phải bảng của context này: các lớp đó chỉ là model hiển thị, dữ liệu lấy qua API của service sở hữu.
public class YukiDbContext : DbContext
{
    public YukiDbContext(DbContextOptions<YukiDbContext> options) : base(options) { }

    // Chỉ cho lớp con trong test: test SQLite giả lập database của CatalogService/OrderService ngay trong context này.
    protected YukiDbContext(DbContextOptions options) : base(options) { }

    // Lớp con trong test bật lên để ánh xạ thêm bảng của CatalogService/OrderService. Ứng dụng thật luôn là false.
    protected virtual bool MapServiceTables => false;

    public DbSet<DiaChi> DiaChis => Set<DiaChi>();
    public DbSet<Wishlist> Wishlists => Set<Wishlist>();
    public DbSet<DanhGiaSanPham> DanhGiaSanPhams => Set<DanhGiaSanPham>();
    public DbSet<Banner> Banners => Set<Banner>();
    public DbSet<PopupContent> PopupContents => Set<PopupContent>();
    public DbSet<Setup> Setups => Set<Setup>();
    public DbSet<NhaPhanPhoi> NhaPhanPhois => Set<NhaPhanPhoi>();
    public DbSet<PhieuNhap> PhieuNhaps => Set<PhieuNhap>();
    public DbSet<ChiTietPhieuNhap> ChiTietPhieuNhaps => Set<ChiTietPhieuNhap>();
    public DbSet<LienHe> LienHes => Set<LienHe>();
    public DbSet<ThongBao> ThongBaos => Set<ThongBao>();
    public DbSet<LichSuDiem> LichSuDiems => Set<LichSuDiem>();
    public DbSet<YeuCauHoanTra> YeuCauHoanTras => Set<YeuCauHoanTra>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        // Tài khoản nằm ở database riêng của UserService (Database per Service): không phải bảng của context này.
        // Các thuộc tính TaiKhoan trên đơn hàng, đánh giá... chỉ để hiển thị, điền qua API (UserLookup).
        b.Ignore<TaiKhoan>();
        // Sản phẩm (CatalogService) và đơn hàng (OrderService) cũng vậy: điền qua API (Integrations/Storefront, Admin).
        if (!MapServiceTables)
        {
            b.Ignore<DanhMuc>();
            b.Ignore<ThuongHieu>();
            b.Ignore<SanPham>();
            b.Ignore<SanPham2nd>();
            b.Ignore<HinhAnhSanPham>();
            b.Ignore<BienTheSanPham>();
            b.Ignore<ThongSoSanPham>();
            b.Ignore<DonHang>();
            b.Ignore<ChiTietDonHang>();
        }

        // Khớp db/31_rang_buoc_du_lieu.sql: mỗi khách 1 đánh giá, 1 lượt yêu thích cho 1 sản phẩm; mỗi đơn 1 yêu cầu hoàn trả.
        b.Entity<DanhGiaSanPham>().HasIndex(x => new { x.TaiKhoanId, x.SanPhamId }).IsUnique().HasDatabaseName("UX_danh_gia_khach_san_pham");
        b.Entity<Wishlist>().HasIndex(x => new { x.TaiKhoanId, x.SanPhamId }).IsUnique().HasDatabaseName("UX_wishlists_khach_san_pham");
        b.Entity<YeuCauHoanTra>().HasIndex(x => x.DonHangId).IsUnique().HasDatabaseName("UX_yeu_cau_hoan_tra_don");

        foreach (var entity in b.Model.GetEntityTypes())
        {
            foreach (var prop in entity.GetProperties())
                prop.SetColumnName(ToSnake(prop.Name));

            foreach (var prop in entity.GetProperties())
                if ((prop.ClrType == typeof(decimal) || prop.ClrType == typeof(decimal?)) && prop.GetPrecision() == null)
                { prop.SetPrecision(18); prop.SetScale(2); }

            foreach (var fk in entity.GetForeignKeys())
                fk.DeleteBehavior = DeleteBehavior.Restrict;
        }
    }

    private static string ToSnake(string name)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (char.IsUpper(c)) { if (i > 0) sb.Append('_'); sb.Append(char.ToLowerInvariant(c)); }
            else sb.Append(c);
        }
        return sb.ToString();
    }
}
