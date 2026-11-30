using System.Text;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.OrderService.Models;

namespace YukiGamingStore.OrderService.Data;

public sealed class OrderDbContext(DbContextOptions<OrderDbContext> options) : DbContext(options)
{
    public DbSet<DonHang> DonHangs => Set<DonHang>();
    public DbSet<ChiTietDonHang> ChiTietDonHangs => Set<ChiTietDonHang>();
    public DbSet<ThanhToan> ThanhToans => Set<ThanhToan>();
    public DbSet<SanPham> SanPhams => Set<SanPham>();
    public DbSet<BienTheSanPham> BienTheSanPhams => Set<BienTheSanPham>();
    public DbSet<ThongBao> ThongBaos => Set<ThongBao>();
    public DbSet<MaGiamGia> MaGiamGias => Set<MaGiamGia>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<DonHang>()
            .HasMany(order => order.ChiTiets)
            .WithOne(detail => detail.DonHang)
            .HasForeignKey(detail => detail.DonHangId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DonHang>()
            .HasOne(order => order.ThanhToan)
            .WithOne(payment => payment.DonHang)
            .HasForeignKey<ThanhToan>(payment => payment.DonHangId)
            .OnDelete(DeleteBehavior.Restrict);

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
