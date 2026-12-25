using System.Text;
using Microsoft.EntityFrameworkCore;
using YukiGamingStore.UserService.Models;

namespace YukiGamingStore.UserService.Data;

public sealed class UserDbContext(DbContextOptions<UserDbContext> options) : DbContext(options)
{
    public DbSet<TaiKhoan> TaiKhoans => Set<TaiKhoan>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        // Khớp db/31_rang_buoc_du_lieu.sql: 1 email = 1 tài khoản chưa xóa.
        modelBuilder.Entity<TaiKhoan>().HasIndex(item => item.Email).IsUnique()
            .HasDatabaseName("UX_tai_khoans_email").HasFilter("[deleted_at] IS NULL");
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
                property.SetColumnName(ToSnakeCase(property.Name));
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
