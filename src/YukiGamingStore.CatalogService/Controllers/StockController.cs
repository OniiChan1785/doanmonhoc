using Microsoft.AspNetCore.Mvc;
using YukiGamingStore.CatalogService.DTOs;
using YukiGamingStore.CatalogService.Services;

namespace YukiGamingStore.CatalogService.Controllers;

// Giữ/trả kho theo đơn hàng — OrderService gọi khi tạo/hủy đơn (saga đặt hàng); WebMvc gọi khi admin hủy đơn,
// duyệt hoàn trả, và khi nhập/hủy phiếu nhập kho. Mọi thay đổi tồn kho đều đi qua đây.
[ApiController]
[Route("api/catalog/stock")]
public sealed class StockController(IStockService stock) : ControllerBase
{
    [HttpPost("reserve")]
    public async Task<ActionResult<StockResult>> Reserve([FromBody] ReserveStockRequest request, CancellationToken cancellationToken) =>
        Ok(await stock.ReserveAsync(request, cancellationToken));

    [HttpPost("release")]
    public async Task<ActionResult<StockResult>> Release([FromBody] ReleaseStockRequest request, CancellationToken cancellationToken) =>
        Ok(await stock.ReleaseAsync(request, cancellationToken));

    [HttpPost("receive")]
    public async Task<ActionResult<StockResult>> Receive([FromBody] ReceiptStockRequest request, CancellationToken cancellationToken) =>
        Ok(await stock.ReceiveAsync(request, cancellationToken));

    [HttpPost("unreceive")]
    public async Task<ActionResult<StockResult>> Unreceive([FromBody] ReceiptStockRequest request, CancellationToken cancellationToken) =>
        Ok(await stock.UnreceiveAsync(request, cancellationToken));
}
