using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

// Hóa đơn bán hàng dạng PDF cho một đơn (khách tải ở trang đơn của mình, admin/nhân viên in ở trang quản trị).
// Đây là chứng từ cửa hàng tự lập, KHÔNG phải hóa đơn điện tử GTGT (cần đăng ký với cơ quan thuế) — ghi rõ ở chân trang.
// Font Lato đi kèm gói QuestPDF, có đủ dấu tiếng Việt, chạy được cả trên Windows lẫn Linux (Azure) mà không cần cài font.
// Thông tin liên hệ của cửa hàng (SĐT, địa chỉ...) để trống như footer trang web cho tới khi có số liệu thật.
public static class InvoicePdf
{
    private const string Accent = "#7c3aed";

    public static string FileName(DonHang order) => $"hoa-don-{order.MaDonHang}.pdf";

    public static byte[] Build(DonHang order, string? logoPath)
    {
        var items = order.ChiTiets.OrderBy(i => i.Id).ToList();
        var created = order.CreatedAt ?? DateTime.Now;
        var payment = ViewHelpers.PaymentStatus(order.PhuongThucThanhToan, order.TrangThaiThanhToan).Text;

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(style => style.FontFamily("Lato").FontSize(10).FontColor(Colors.Grey.Darken4));

            page.Header().Row(row =>
            {
                if (!string.IsNullOrEmpty(logoPath) && File.Exists(logoPath))
                    row.ConstantItem(46).Height(46).Image(logoPath).FitArea();
                row.RelativeItem().PaddingLeft(10).Column(col =>
                {
                    col.Item().Text("YUKI GAMING STORE").FontSize(16).Bold().FontColor(Accent);
                    col.Item().Text("Gaming gear chính hãng").FontSize(9).FontColor(Colors.Grey.Darken1);
                });
                row.ConstantItem(190).AlignRight().Column(col =>
                {
                    col.Item().AlignRight().Text("HÓA ĐƠN BÁN HÀNG").FontSize(14).Bold();
                    col.Item().AlignRight().Text($"Mã đơn: {order.MaDonHang}").SemiBold();
                    col.Item().AlignRight().Text($"Ngày đặt: {created:dd/MM/yyyy HH:mm}").FontSize(9);
                });
            });

            page.Content().PaddingTop(18).Column(col =>
            {
                col.Spacing(12);

                col.Item().Row(row =>
                {
                    row.RelativeItem().Element(Box).Column(c =>
                    {
                        c.Item().Text("Người nhận").Bold().FontColor(Accent);
                        c.Item().Text(order.TenNguoiNhan);
                        c.Item().Text($"SĐT: {order.SdtNguoiNhan}");
                        if (!string.IsNullOrWhiteSpace(order.EmailNguoiNhan)) c.Item().Text($"Email: {order.EmailNguoiNhan}");
                        c.Item().Text("Địa chỉ: " + ViewHelpers.FullAddress(order.DiaChiGiaoHang, order.PhuongXa, order.QuanHuyen, order.TinhThanh));
                    });
                    row.ConstantItem(12);
                    row.RelativeItem().Element(Box).Column(c =>
                    {
                        c.Item().Text("Thanh toán & giao hàng").Bold().FontColor(Accent);
                        c.Item().Text($"Hình thức: {ViewHelpers.PaymentMethodText(order.PhuongThucThanhToan)}");
                        c.Item().Text($"Thanh toán: {payment}");
                        c.Item().Text($"Trạng thái đơn: {ViewHelpers.StatusText(order.TrangThaiDonHang)}");
                        if (!string.IsNullOrWhiteSpace(order.MaVanDon))
                            c.Item().Text($"Vận đơn: {order.DonViVanChuyen} - {order.MaVanDon}");
                    });
                });

                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(28);
                        c.RelativeColumn(5);
                        c.RelativeColumn(2);
                        c.ConstantColumn(34);
                        c.RelativeColumn(2.2f);
                        c.RelativeColumn(2.4f);
                    });
                    table.Header(h =>
                    {
                        h.Cell().Element(Head).Text("STT");
                        h.Cell().Element(Head).Text("Sản phẩm");
                        h.Cell().Element(Head).Text("Màu");
                        h.Cell().Element(Head).AlignRight().Text("SL");
                        h.Cell().Element(Head).AlignRight().Text("Đơn giá");
                        h.Cell().Element(Head).AlignRight().Text("Thành tiền");
                    });
                    for (var i = 0; i < items.Count; i++)
                    {
                        var item = items[i];
                        table.Cell().Element(Cell).Text((i + 1).ToString());
                        table.Cell().Element(Cell).Text(item.TenSanPham);
                        table.Cell().Element(Cell).Text(string.IsNullOrWhiteSpace(item.MauSac) ? "-" : item.MauSac);
                        table.Cell().Element(Cell).AlignRight().Text(item.SoLuong.ToString());
                        table.Cell().Element(Cell).AlignRight().Text(ViewHelpers.Vnd(item.DonGia));
                        table.Cell().Element(Cell).AlignRight().Text(ViewHelpers.Vnd(item.ThanhTien));
                    }
                });

                col.Item().AlignRight().Width(240).Column(c =>
                {
                    c.Item().Element(TotalRow("Tạm tính", ViewHelpers.Vnd(order.TamTinh)));
                    c.Item().Element(TotalRow("Phí vận chuyển", order.PhiShip == 0 ? "Miễn phí" : ViewHelpers.Vnd(order.PhiShip)));
                    if (order.GiamGia > 0)
                        c.Item().Element(TotalRow("Giảm giá", "-" + ViewHelpers.Vnd(order.GiamGia)));
                    c.Item().PaddingTop(4).BorderTop(1).BorderColor(Colors.Grey.Lighten1).PaddingTop(6).Row(r =>
                    {
                        r.RelativeItem().Text("TỔNG CỘNG").Bold();
                        r.RelativeItem().AlignRight().Text(ViewHelpers.Vnd(order.TongTien)).Bold().FontSize(13).FontColor(Accent);
                    });
                });

                if (!string.IsNullOrWhiteSpace(order.GhiChu))
                    col.Item().Text($"Ghi chú: {order.GhiChu}").Italic().FontSize(9);
            });

            page.Footer().Column(col =>
            {
                col.Item().BorderTop(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingTop(6)
                    .Text("Cảm ơn bạn đã mua sắm tại Yuki Gaming Store.").FontSize(9);
                col.Item().Text("Chứng từ bán hàng do cửa hàng lập, không thay thế hóa đơn điện tử GTGT.")
                    .FontSize(8).FontColor(Colors.Grey.Darken1);
                col.Item().AlignRight().Text(t =>
                {
                    t.DefaultTextStyle(s => s.FontSize(8).FontColor(Colors.Grey.Darken1));
                    t.Span($"In lúc {DateTime.Now:dd/MM/yyyy HH:mm} - Trang ");
                    t.CurrentPageNumber();
                    t.Span("/");
                    t.TotalPages();
                });
            });
        })).GeneratePdf();
    }

    private static IContainer Box(IContainer c) =>
        c.Border(0.5f).BorderColor(Colors.Grey.Lighten2).Background(Colors.Grey.Lighten5).Padding(10);

    private static IContainer Head(IContainer c) =>
        c.Background(Colors.Grey.Lighten3).PaddingVertical(6).PaddingHorizontal(4).DefaultTextStyle(s => s.SemiBold());

    private static IContainer Cell(IContainer c) =>
        c.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(6).PaddingHorizontal(4);

    private static Action<IContainer> TotalRow(string label, string value) => c => c.PaddingVertical(2).Row(r =>
    {
        r.RelativeItem().Text(label);
        r.RelativeItem().AlignRight().Text(value);
    });
}
