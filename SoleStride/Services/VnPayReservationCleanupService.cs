
using System.Data;
using Microsoft.EntityFrameworkCore;
using SoleStride.Models;

namespace SoleStride.Services
{
    public class VnPayReservationCleanupService
    {
        private readonly SoleStrideDbContext _context;

        public VnPayReservationCleanupService(
            SoleStrideDbContext context)
        {
            _context = context;
        }

        public async Task CleanupExpiredReservationsAsync(
            CancellationToken cancellationToken = default)
        {
            var now = DateTime.UtcNow;

            await using var transaction =
                await _context.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable,
                    cancellationToken);

            try
            {
                // Tìm các đơn VNPay hoặc PayPal đang Pending
                // có ít nhất một sản phẩm đã hết hạn giữ hàng.
                var expiredOrderIds = await _context.OrderStocks
                    .Where(os =>
                        os.OrderDetail != null &&
                        os.ShoeStock != null &&
                        os.ShoeStock.Status ==
                            ShoeStock.InventoryStatus.Reserved &&
                        os.ShoeStock.ReservedUntil.HasValue &&
                        os.ShoeStock.ReservedUntil.Value <= now &&
                        _context.Orders.Any(o =>
                            o.OrderId == os.OrderDetail.OrderId &&
                            (o.PaymentMethod == "VNPay" ||
                             o.PaymentMethod == "PayPal") &&
                            o.Status == "Pending" &&
                            o.PaymentStatus == "Pending"))
                    .Select(os => os.OrderDetail!.OrderId)
                    .Distinct()
                    .ToListAsync(cancellationToken);

                if (expiredOrderIds.Count == 0)
                {
                    await transaction.CommitAsync(cancellationToken);
                    return;
                }

                // Lấy những đơn vẫn đủ điều kiện hết hạn.
                var orders = await _context.Orders
                    .Where(o =>
                        expiredOrderIds.Contains(o.OrderId) &&
                        (o.PaymentMethod == "VNPay" ||
                         o.PaymentMethod == "PayPal") &&
                        o.Status == "Pending" &&
                        o.PaymentStatus == "Pending")
                    .ToListAsync(cancellationToken);

                var validOrderIds = orders
                    .Select(o => o.OrderId)
                    .ToHashSet();

                // Lấy TOÀN BỘ sản phẩm thuộc các đơn hết hạn.
                var orderStocks = await _context.OrderStocks
                    .Include(os => os.ShoeStock)
                    .Include(os => os.OrderDetail)
                    .Where(os =>
                        os.OrderDetail != null &&
                        validOrderIds.Contains(os.OrderDetail.OrderId))
                    .ToListAsync(cancellationToken);

                foreach (var orderStock in orderStocks)
                {
                    var stock = orderStock.ShoeStock;

                    // Chỉ giải phóng hàng đang Reserved.
                    // Không thay đổi hàng đã Sold.
                    if (stock != null &&
                        stock.Status ==
                            ShoeStock.InventoryStatus.Reserved)
                    {
                        stock.Status =
                            ShoeStock.InventoryStatus.Available;

                        stock.ReservedUntil = null;
                    }

                    // Xóa liên kết giữ hàng của đơn đã hết hạn.
                    _context.OrderStocks.Remove(orderStock);
                }

                // Cập nhật trạng thái đơn hàng.
                foreach (var order in orders)
                {
                    order.PaymentStatus = "Expired";
                    order.Status = "Cancelled";
                }

                await _context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch
            {
                await transaction.RollbackAsync(cancellationToken);
                throw;
            }
        }
    }
}
