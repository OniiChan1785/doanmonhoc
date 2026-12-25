using System.Text;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.PaymentService.Models;

namespace YukiGamingStore.PaymentService.Data;

public sealed class PaymentDbContext(DbContextOptions<PaymentDbContext> options) : DbContext(options)
{
    public DbSet<ThanhToan> ThanhToans => Set<ThanhToan>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        // Khớp db/31_rang_buoc_du_lieu.sql: 1 mã giao dịch ngân hàng chỉ dùng cho 1 đơn.
        modelBuilder.Entity<ThanhToan>().HasIndex(item => item.MaGiaoDich).IsUnique()
            .HasDatabaseName("UX_thanh_toans_ma_giao_dich").HasFilter("[ma_giao_dich] IS NOT NULL");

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
