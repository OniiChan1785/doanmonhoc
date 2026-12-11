using ClosedXML.Excel;
using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

// Xuất file Excel (.xlsx) cho trang quản trị: danh sách đơn, doanh thu theo năm, tồn kho sản phẩm.
// Mọi ô chữ ghi bằng SetValue(string) nên tên/ghi chú khách nhập bắt đầu bằng "=" vẫn chỉ là chữ, không thành công thức.
public static class ExcelExport
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const string MoneyFormat = "#,##0\"đ\"";

    public static byte[] Orders(IReadOnlyList<DonHang> orders, string title)
    {
        using var book = new XLWorkbook();

        var sheet = book.AddWorksheet("Don hang");
        var headers = new[] { "Mã đơn", "Ngày đặt", "Người nhận", "SĐT", "Email", "Địa chỉ", "Số SP", "Tạm tính", "Phí ship", "Giảm giá", "Tổng tiền", "Hình thức TT", "Thanh toán", "Trạng thái", "Hãng vận chuyển", "Mã vận đơn" };
        var row = WriteTitle(sheet, title, headers);
        foreach (var o in orders)
        {
            var c = 1;
            sheet.Cell(row, c++).SetValue(o.MaDonHang);
            SetDate(sheet.Cell(row, c++), o.CreatedAt);
            sheet.Cell(row, c++).SetValue(o.TenNguoiNhan);
            sheet.Cell(row, c++).SetValue(o.SdtNguoiNhan);
            sheet.Cell(row, c++).SetValue(o.EmailNguoiNhan ?? "");
            sheet.Cell(row, c++).SetValue(ViewHelpers.FullAddress(o.DiaChiGiaoHang, o.PhuongXa, o.QuanHuyen, o.TinhThanh));
            sheet.Cell(row, c++).SetValue(o.ChiTiets.Sum(i => i.SoLuong));
            SetMoney(sheet.Cell(row, c++), o.TamTinh);
            SetMoney(sheet.Cell(row, c++), o.PhiShip);
            SetMoney(sheet.Cell(row, c++), o.GiamGia);
            SetMoney(sheet.Cell(row, c++), o.TongTien);
            sheet.Cell(row, c++).SetValue(ViewHelpers.PaymentMethodShortText(o.PhuongThucThanhToan));
            sheet.Cell(row, c++).SetValue(ViewHelpers.PaymentStatus(o.PhuongThucThanhToan, o.TrangThaiThanhToan).Text);
            sheet.Cell(row, c++).SetValue(ViewHelpers.StatusText(o.TrangThaiDonHang));
            sheet.Cell(row, c++).SetValue(o.DonViVanChuyen ?? "");
            sheet.Cell(row, c++).SetValue(o.MaVanDon ?? "");
            row++;
        }
        sheet.Cell(row, 10).SetValue("Tổng cộng");
        sheet.Cell(row, 10).Style.Font.Bold = true;
        SetMoney(sheet.Cell(row, 11), orders.Sum(o => o.TongTien));
        sheet.Cell(row, 11).Style.Font.Bold = true;
        Finish(sheet, headers.Length);

        var detail = book.AddWorksheet("Chi tiet");
        var detailHeaders = new[] { "Mã đơn", "Ngày đặt", "Sản phẩm", "Màu", "Số lượng", "Đơn giá", "Thành tiền", "Trạng thái đơn" };
        row = WriteTitle(detail, title + " - chi tiết sản phẩm", detailHeaders);
        foreach (var o in orders)
        {
            foreach (var i in o.ChiTiets.OrderBy(i => i.Id))
            {
                detail.Cell(row, 1).SetValue(o.MaDonHang);
                SetDate(detail.Cell(row, 2), o.CreatedAt);
                detail.Cell(row, 3).SetValue(i.TenSanPham);
                detail.Cell(row, 4).SetValue(i.MauSac ?? "");
                detail.Cell(row, 5).SetValue(i.SoLuong);
                SetMoney(detail.Cell(row, 6), i.DonGia);
                SetMoney(detail.Cell(row, 7), i.ThanhTien);
                detail.Cell(row, 8).SetValue(ViewHelpers.StatusText(o.TrangThaiDonHang));
                row++;
            }
        }
        Finish(detail, detailHeaders.Length);

        return Save(book);
    }

    public static byte[] Revenue(int year, IReadOnlyList<DonHang> deliveredOrders)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet($"Doanh thu {year}");
        var headers = new[] { "Tháng", "Số đơn đã giao", "Doanh thu" };
        var row = WriteTitle(sheet, $"Doanh thu năm {year} (đơn đã giao, theo ngày đặt)", headers);
        for (var m = 1; m <= 12; m++)
        {
            var inMonth = deliveredOrders.Where(o => o.CreatedAt?.Month == m).ToList();
            sheet.Cell(row, 1).SetValue($"Tháng {m}");
            sheet.Cell(row, 2).SetValue(inMonth.Count);
            SetMoney(sheet.Cell(row, 3), inMonth.Sum(o => o.TongTien));
            row++;
        }
        sheet.Cell(row, 1).SetValue("Cả năm");
        sheet.Cell(row, 2).SetValue(deliveredOrders.Count);
        SetMoney(sheet.Cell(row, 3), deliveredOrders.Sum(o => o.TongTien));
        sheet.Range(row, 1, row, 3).Style.Font.Bold = true;
        Finish(sheet, headers.Length);

        var detail = book.AddWorksheet("Don da giao");
        var detailHeaders = new[] { "Mã đơn", "Ngày đặt", "Người nhận", "Hình thức TT", "Tổng tiền" };
        row = WriteTitle(detail, $"Đơn đã giao năm {year}", detailHeaders);
        foreach (var o in deliveredOrders.OrderBy(o => o.CreatedAt))
        {
            detail.Cell(row, 1).SetValue(o.MaDonHang);
            SetDate(detail.Cell(row, 2), o.CreatedAt);
            detail.Cell(row, 3).SetValue(o.TenNguoiNhan);
            detail.Cell(row, 4).SetValue(ViewHelpers.PaymentMethodShortText(o.PhuongThucThanhToan));
            SetMoney(detail.Cell(row, 5), o.TongTien);
            row++;
        }
        Finish(detail, detailHeaders.Length);
        return Save(book);
    }

    public static byte[] Products(IReadOnlyList<SanPham> products)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("San pham");
        var headers = new[] { "ID", "Tên sản phẩm", "Danh mục", "Thương hiệu", "Giá bán", "Tồn kho", "Đã bán", "Số màu", "Trạng thái" };
        var row = WriteTitle(sheet, $"Tồn kho sản phẩm ({DateTime.Now:dd/MM/yyyy HH:mm})", headers);
        foreach (var p in products)
        {
            var c = 1;
            sheet.Cell(row, c++).SetValue(p.Id);
            sheet.Cell(row, c++).SetValue(p.Ten);
            sheet.Cell(row, c++).SetValue(p.DanhMuc?.Ten ?? "");
            sheet.Cell(row, c++).SetValue(p.ThuongHieu?.Ten ?? "");
            SetMoney(sheet.Cell(row, c++), p.GiaBan);
            sheet.Cell(row, c++).SetValue(p.SoLuongTon);
            sheet.Cell(row, c++).SetValue(p.LuotBan);
            sheet.Cell(row, c++).SetValue(p.BienThes.Count(v => v.IsActive));
            sheet.Cell(row, c++).SetValue(p.IsActive ? "Đang bán" : "Đã ẩn");
            if (p.SoLuongTon <= 0) sheet.Range(row, 1, row, headers.Length).Style.Font.FontColor = XLColor.Red;
            row++;
        }
        Finish(sheet, headers.Length);

        var colors = book.AddWorksheet("Ton theo mau");
        var colorHeaders = new[] { "ID sản phẩm", "Tên sản phẩm", "Màu", "Chênh lệch giá", "Tồn theo màu", "Đang bán" };
        row = WriteTitle(colors, "Tồn kho theo màu (sản phẩm có từ 2 màu)", colorHeaders);
        foreach (var p in products.Where(p => ColorStock.Tracked(p.BienThes)))
        {
            foreach (var v in p.BienThes.OrderBy(v => v.Id))
            {
                colors.Cell(row, 1).SetValue(p.Id);
                colors.Cell(row, 2).SetValue(p.Ten);
                colors.Cell(row, 3).SetValue(v.TenBienThe);
                SetMoney(colors.Cell(row, 4), v.GiaChenhLech);
                colors.Cell(row, 5).SetValue(v.SoLuongTon);
                colors.Cell(row, 6).SetValue(v.IsActive ? "Có" : "Không");
                row++;
            }
        }
        Finish(colors, colorHeaders.Length);
        return Save(book);
    }

    // Dòng 1: tiêu đề; dòng 3: tên cột. Trả về dòng dữ liệu đầu tiên.
    private static int WriteTitle(IXLWorksheet sheet, string title, string[] headers)
    {
        sheet.Cell(1, 1).SetValue(title);
        sheet.Cell(1, 1).Style.Font.Bold = true;
        sheet.Cell(1, 1).Style.Font.FontSize = 14;
        for (var i = 0; i < headers.Length; i++) sheet.Cell(3, i + 1).SetValue(headers[i]);
        var head = sheet.Range(3, 1, 3, headers.Length);
        head.Style.Font.Bold = true;
        head.Style.Fill.BackgroundColor = XLColor.FromHtml("#ede9fe");
        head.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        return 4;
    }

    private static void Finish(IXLWorksheet sheet, int columns)
    {
        sheet.SheetView.FreezeRows(3);
        if (sheet.LastRowUsed()?.RowNumber() > 3)
            sheet.Range(3, 1, sheet.LastRowUsed()!.RowNumber(), columns).SetAutoFilter();
        sheet.Columns(1, columns).AdjustToContents(3, 500);
        foreach (var col in sheet.Columns(1, columns))
            if (col.Width > 60) col.Width = 60;
    }

    private static void SetMoney(IXLCell cell, decimal value)
    {
        cell.SetValue(value);
        cell.Style.NumberFormat.Format = MoneyFormat;
    }

    private static void SetDate(IXLCell cell, DateTime? value)
    {
        if (value is null) return;
        cell.SetValue(value.Value);
        cell.Style.DateFormat.Format = "dd/MM/yyyy HH:mm";
    }

    private static byte[] Save(XLWorkbook book)
    {
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }
}
