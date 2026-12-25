using System.Text;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.CartService.Models;

namespace YukiGamingStore.CartService.Data;

public sealed class CartDbContext(DbContextOptions<CartDbContext> options) : DbContext(options)
{
    public DbSet<MaGiamGia> MaGiamGias => Set<MaGiamGia>();
    public DbSet<LuotDungMaGiamGia> LuotDungMaGiamGias => Set<LuotDungMaGiamGia>();
    public DbSet<GioHang> GioHangs => Set<GioHang>();
    public DbSet<GioHangItem> GioHangItems => Set<GioHangItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        // Khớp db/31_rang_buoc_du_lieu.sql: không có 2 mã giảm giá (chưa xóa) trùng nhau.
        modelBuilder.Entity<MaGiamGia>().HasIndex(item => item.MaCode).IsUnique()
            .HasDatabaseName("UX_ma_giam_gias_ma_code").HasFilter("[deleted_at] IS NULL");
        modelBuilder.Entity<GioHang>().HasMany(cart => cart.Items).WithOne()
            .HasForeignKey(item => item.GioHangId).OnDelete(DeleteBehavior.Cascade);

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
        }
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
