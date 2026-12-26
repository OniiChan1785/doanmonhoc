using System.Text;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.CatalogService.Models;

namespace YukiGamingStore.CatalogService.Data;

public class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public DbSet<SanPham> SanPhams => Set<SanPham>();
    public DbSet<SanPham2nd> SanPham2nds => Set<SanPham2nd>();
    public DbSet<DanhMuc> DanhMucs => Set<DanhMuc>();
    public DbSet<ThuongHieu> ThuongHieus => Set<ThuongHieu>();
    public DbSet<HinhAnhSanPham> HinhAnhSanPhams => Set<HinhAnhSanPham>();
    public DbSet<BienTheSanPham> BienTheSanPhams => Set<BienTheSanPham>();
    public DbSet<ThongSoSanPham> ThongSoSanPhams => Set<ThongSoSanPham>();
    public DbSet<KhoTheoDon> KhoTheoDons => Set<KhoTheoDon>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        // Khớp db/31_rang_buoc_du_lieu.sql: đường dẫn (slug) không trùng nhau.
        modelBuilder.Entity<SanPham>().HasIndex(item => item.Slug).IsUnique().HasDatabaseName("UX_san_phams_slug");
        modelBuilder.Entity<SanPham2nd>().HasIndex(item => item.Slug).IsUnique();
        modelBuilder.Entity<DanhMuc>().HasIndex(item => item.Slug).IsUnique().HasDatabaseName("UX_danh_mucs_slug");
        modelBuilder.Entity<ThuongHieu>().HasIndex(item => item.Slug).IsUnique().HasDatabaseName("UX_thuong_hieu_slug");
        // Khớp db/31: 1 sản phẩm không có 2 màu trùng tên.
        modelBuilder.Entity<BienTheSanPham>().HasIndex(item => new { item.SanPhamId, item.TenBienThe }).IsUnique()
            .HasDatabaseName("UX_bien_the_san_pham_ten");

        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                property.SetColumnName(ToSnakeCase(property.Name));
                if ((property.ClrType == typeof(decimal) || property.ClrType == typeof(decimal?))
                    && property.GetPrecision() is null)
                {
                    property.SetPrecision(18);
                    property.SetScale(2);
                }
            }

            foreach (var foreignKey in entity.GetForeignKeys())
                foreignKey.DeleteBehavior = DeleteBehavior.Restrict;
        }

        // Xóa ảnh thì màu đang dùng ảnh đó tự bỏ liên kết (db/31). Đặt sau vòng lặp trên để không bị đổi thành Restrict.
        modelBuilder.Entity<BienTheSanPham>().HasOne<HinhAnhSanPham>().WithMany()
            .HasForeignKey(item => item.HinhAnhId).OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("FK_bien_the_san_pham_hinh_anh");
    }

    private static string ToSnakeCase(string name)
    {
        var result = new StringBuilder();
        for (var index = 0; index < name.Length; index++)
        {
            var character = name[index];
            if (char.IsUpper(character))
            {
                if (index > 0)
                    result.Append('_');
                result.Append(char.ToLowerInvariant(character));
            }
            else
            {
                result.Append(character);
            }
        }

        return result.ToString();
    }
}
