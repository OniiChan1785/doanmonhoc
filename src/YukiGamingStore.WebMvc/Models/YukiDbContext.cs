using System.Text;
using Microsoft.EntityFrameworkCore;

namespace YukiGamingStore.Models;

public class YukiDbContext : DbContext
{
    public YukiDbContext(DbContextOptions<YukiDbContext> options) : base(options) { }

    public DbSet<TaiKhoan> TaiKhoans => Set<TaiKhoan>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<DiaChi> DiaChis => Set<DiaChi>();
    public DbSet<Wishlist> Wishlists => Set<Wishlist>();
    public DbSet<DanhMuc> DanhMucs => Set<DanhMuc>();
    public DbSet<ThuongHieu> ThuongHieus => Set<ThuongHieu>();
    public DbSet<SanPham> SanPhams => Set<SanPham>();
    public DbSet<SanPham2nd> SanPham2nds => Set<SanPham2nd>();
    public DbSet<HinhAnhSanPham> HinhAnhSanPhams => Set<HinhAnhSanPham>();
    public DbSet<BienTheSanPham> BienTheSanPhams => Set<BienTheSanPham>();
    public DbSet<ThongSoSanPham> ThongSoSanPhams => Set<ThongSoSanPham>();
    public DbSet<DanhGiaSanPham> DanhGiaSanPhams => Set<DanhGiaSanPham>();
    public DbSet<GioHang> GioHangs => Set<GioHang>();
    public DbSet<GioHangItem> GioHangItems => Set<GioHangItem>();
    public DbSet<MaGiamGia> MaGiamGias => Set<MaGiamGia>();
    public DbSet<DonHang> DonHangs => Set<DonHang>();
    public DbSet<ChiTietDonHang> ChiTietDonHangs => Set<ChiTietDonHang>();
    public DbSet<ThanhToan> ThanhToans => Set<ThanhToan>();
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
