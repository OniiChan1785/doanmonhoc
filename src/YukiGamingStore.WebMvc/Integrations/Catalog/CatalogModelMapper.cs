using YukiGamingStore.Models;
using YukiGamingStore.Web.Models;

namespace YukiGamingStore.Integrations.Catalog;

public static class CatalogModelMapper
{
    public static SanPham ToModel(this ProductApiItem item) => new()
    {
        Id = item.Id,
        Ten = item.Name,
        Slug = item.Slug,
        MoTaNgan = item.ShortDescription,
        GiaBan = item.Price,
        GiaGoc = item.OriginalPrice,
        GiaTu = item.LowestPrice > 0 ? item.LowestPrice : null,
        GiaDen = item.HighestPrice > 0 ? item.HighestPrice : null,
        SoLuongTon = item.Stock,
        DiemDanhGia = item.Rating,
        SoLuongDanhGia = item.ReviewCount,
        IsHot = item.IsHot,
        IsSale = item.IsSale,
        IsActive = true,
        DanhMuc = new DanhMuc { Ten = item.CategoryName, Slug = item.CategorySlug },
        ThuongHieu = string.IsNullOrWhiteSpace(item.BrandName)
            ? null
            : new ThuongHieu { Ten = item.BrandName, Slug = item.BrandSlug ?? "" },
        HinhAnhs = string.IsNullOrWhiteSpace(item.MainImage)
            ? new List<HinhAnhSanPham>()
            : new List<HinhAnhSanPham>
            {
                new() { SanPhamId = item.Id, DuongDan = item.MainImage, IsMain = true }
            }
    };

    public static SanPham ToModel(this ProductApiDetail item) => new()
    {
        Id = item.Id,
        Ten = item.Name,
        Slug = item.Slug,
        MoTaNgan = item.ShortDescription,
        MoTaDayDu = item.Description,
        GiaBan = item.Price,
        GiaGoc = item.OriginalPrice,
        SoLuongTon = item.Stock,
        LuotXem = item.ViewCount,
        LuotBan = item.SoldCount,
        DiemDanhGia = item.Rating,
        SoLuongDanhGia = item.ReviewCount,
        IsHot = item.IsHot,
        IsSale = item.IsSale,
        IsActive = true,
        DanhMuc = new DanhMuc { Ten = item.CategoryName, Slug = item.CategorySlug },
        ThuongHieu = string.IsNullOrWhiteSpace(item.BrandName)
            ? null
            : new ThuongHieu { Ten = item.BrandName, Slug = item.BrandSlug ?? "" },
        HinhAnhs = item.Images.Select(image => new HinhAnhSanPham
        {
            Id = image.Id,
            SanPhamId = item.Id,
            DuongDan = image.Path,
            ThuTu = image.Order,
            IsMain = image.IsMain
        }).ToList(),
        BienThes = item.Variants.Select(variant => new BienTheSanPham
        {
            Id = variant.Id,
            SanPhamId = item.Id,
            TenBienThe = variant.Name,
            MaHex = variant.HexColor,
            HinhAnhId = variant.ImageId,
            GiaChenhLech = variant.PriceAdjustment,
            SoLuongTon = variant.Stock,
            IsActive = true
        }).ToList(),
        ThongSos = item.Specifications.Select(specification => new ThongSoSanPham
        {
            Id = specification.Id,
            SanPhamId = item.Id,
            Ten = specification.Name,
            GiaTri = specification.Value,
            ThuTu = specification.Order
        }).ToList()
    };

    public static SanPham2nd ToModel(this SecondHandProductApiItem item) => new()
    {
        Id = item.Id,
        Ten = item.Name,
        Slug = item.Slug,
        DanhMucTen = item.CategoryName,
        DanhMucSlug = item.CategorySlug,
        ThuongHieu = item.BrandName,
        MoTaNgan = item.ShortDescription,
        GiaBan = item.Price,
        GiaGoc = item.OriginalPrice,
        SoLuongTon = item.Stock,
        TinhTrang = item.Condition,
        Tag = item.Tag,
        AnhChinh = item.MainImage,
        DiemDanhGia = item.Rating,
        SoLuongDanhGia = item.ReviewCount,
        IsActive = true
    };

    public static SanPham2nd ToModel(this SecondHandProductApiDetail item) => new()
    {
        Id = item.Id,
        Ten = item.Name,
        Slug = item.Slug,
        DanhMucTen = item.CategoryName,
        DanhMucSlug = item.CategorySlug,
        ThuongHieu = item.BrandName,
        MoTaNgan = item.ShortDescription,
        MoTaDayDu = item.Description,
        GiaBan = item.Price,
        GiaGoc = item.OriginalPrice,
        SoLuongTon = item.Stock,
        TinhTrang = item.Condition,
        Tag = item.Tag,
        AnhChinh = item.Images.FirstOrDefault() ?? "",
        AnhPhu = string.Join('|', item.Images.Skip(1)),
        DiemDanhGia = item.Rating,
        SoLuongDanhGia = item.ReviewCount,
        LuotXem = item.ViewCount,
        IsActive = true
    };

    public static CatCount ToModel(this CategoryApiItem item) => new()
    {
        Slug = item.Slug,
        Ten = item.Name,
        Icon = item.Icon,
        Count = item.ProductCount
    };
}
