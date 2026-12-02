
using System.Data;
using Microsoft.EntityFrameworkCore;
using SoleStride.Models;

namespace SoleStride.Services
{
    public class VnPayReservationCleanupService
    {
        private readonly SoleStrideDbContext _context;

        public VnPayReservationCleanupService(SoleStrideDbContext context)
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
                // Tìm các đơn VNPay đang Pending có sản phẩm
                // đã Reserved quá thời hạn.
                var expiredOrderIds = await _context.OrderStocks
                    .Where(os =>
                        os.OrderDetail != null &&
                        os.ShoeStock != null &&
                        os.ShoeStock.Status ==
                            ShoeStock.InventoryStatus.Reserved &&
                        os.ShoeStock.ReservedUntil != null &&
                        os.ShoeStock.ReservedUntil <= now &&
                        _context.Orders.Any(o =>
                            o.OrderId == os.OrderDetail.OrderId &&
                            o.PaymentMethod == "VNPay" &&
                            o.PaymentStatus == "Pending"))
                    .Select(os => os.OrderDetail!.OrderId)
                    .Distinct()
                    .ToListAsync(cancellationToken);

                if (expiredOrderIds.Count == 0)
                {
                    await transaction.CommitAsync(cancellationToken);
                    return;
                }

                var orders = await _context.Orders
                    .Where(o =>
                        expiredOrderIds.Contains(o.OrderId) &&
                        o.PaymentMethod == "VNPay" &&
                        o.PaymentStatus == "Pending")
                    .ToListAsync(cancellationToken);

                var validOrderIds = orders
                    .Select(o => o.OrderId)
                    .ToHashSet();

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

                    if (stock != null &&
                        stock.Status == ShoeStock.InventoryStatus.Reserved &&
                        stock.ReservedUntil != null &&
                        stock.ReservedUntil <= now)
                    {
                        stock.Status = ShoeStock.InventoryStatus.Available;
                        stock.ReservedUntil = null;
                    }

                    _context.OrderStocks.Remove(orderStock);
                }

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
