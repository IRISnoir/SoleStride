using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoleStride.Models;

public class OrderController : Controller
{
    private readonly SoleStrideDbContext _context;

    public OrderController(SoleStrideDbContext context)
    {
        _context = context;
    }

    private bool IsAdmin()
    {
        return HttpContext.Session.GetString("Role") == "Admin";
    }

    private bool IsStaff()
    {
        return HttpContext.Session.GetString("Role") == "Staff";
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var username = HttpContext.Session.GetString("Username");
        if (username == null) return RedirectToAction("Login", "Account", new { returnUrl = Request.Path + Request.QueryString });

        List<Order> orders;
        if (IsAdmin() || IsStaff())
        {
            orders = await _context.Orders.OrderByDescending(o => o.OrderDate).ToListAsync();
        }
        else
        {
            orders = await _context.Orders.Where(o => o.Username == username).OrderByDescending(o => o.OrderDate).ToListAsync();
        }
        return View(orders);
    }



    [HttpGet]
    public async Task<IActionResult> Details(int? id)
    {
        if (id == null)
            return NotFound();

        var username = HttpContext.Session.GetString("Username");

        if (username == null)
            return RedirectToAction("Login", "Account",
                new { returnUrl = Request.Path + Request.QueryString });

        var order = await _context.Orders
            .Include(o => o.OrderDetails)
            .ThenInclude(d => d.Product)
            .FirstOrDefaultAsync(o => o.OrderId == id);

        if (order == null)
            return NotFound();

        if (!IsAdmin() && !IsStaff() && order.Username != username)
            return RedirectToAction(nameof(Index));

        // Lấy các sản phẩm đang được giữ cho đơn hàng.
        var orderStocks = await _context.OrderStocks
            .Include(os => os.ShoeStock)
            .Include(os => os.OrderDetail)
            .Where(os => os.OrderDetail!.OrderId == id)
            .ToListAsync();

        int expectedStockCount = await _context.OrderDetails
            .Where(d => d.OrderId == id)
            .SumAsync(d => d.Quantity);

        var now = DateTime.UtcNow;

        var reservationTimes = orderStocks
            .Where(os => os.ShoeStock?.ReservedUntil != null)
            .Select(os => os.ShoeStock!.ReservedUntil!.Value)
            .ToList();

        // Kiểm tra toàn bộ sản phẩm vẫn còn được giữ hợp lệ.
        bool reservationValid =
            expectedStockCount > 0 &&
            orderStocks.Count == expectedStockCount &&
            orderStocks.All(os =>
                os.ShoeStock != null &&
                os.ShoeStock.Status ==
                    ShoeStock.InventoryStatus.Reserved &&
                os.ShoeStock.ReservedUntil.HasValue &&
                os.ShoeStock.ReservedUntil.Value > now);

        // Hỗ trợ cả VNPay và PayPal.
        bool canContinuePayment =
            order.Username == username &&
            (order.PaymentMethod == "VNPay" ||
             order.PaymentMethod == "PayPal") &&
            order.Status == "Pending" &&
            order.PaymentStatus == "Pending" &&
            reservationValid;

        ViewBag.CanContinuePayment = canContinuePayment;

        // Cung cấp thời gian hết hạn cho đồng hồ đếm ngược.
        if (canContinuePayment && reservationTimes.Any())
        {
            DateTime expiry = reservationTimes.Min();

            ViewBag.ReservedUntilUtcText =
                DateTime.SpecifyKind(expiry, DateTimeKind.Utc)
                    .ToString("yyyy-MM-ddTHH:mm:ssZ");
        }

        return View(order);
    }



    private async Task ReleaseOrderStocksAsync(Order order)
    {
        // Không tự động trả hàng nếu đơn đã thanh toán.
        if (order.PaymentStatus == "Paid")
            return;

        var orderDetails = await _context.OrderDetails
            .Where(od => od.OrderId == order.OrderId)
            .ToListAsync();

        var orderDetailIds = orderDetails
            .Select(od => od.OrderDetailId)
            .ToList();

        var orderStocks = await _context.OrderStocks
            .Where(os => orderDetailIds.Contains(os.OrderDetailId))
            .Include(os => os.ShoeStock)
            .ToListAsync();

        foreach (var orderStock in orderStocks)
        {
            var stock = orderStock.ShoeStock;

            if (stock != null)
            {
                if (order.PaymentMethod == "VNPay" &&
                    stock.Status == ShoeStock.InventoryStatus.Reserved)
                {
                    stock.Status = ShoeStock.InventoryStatus.Available;
                    stock.ReservedUntil = null;
                }
                else if (order.PaymentMethod == "COD" &&
                         stock.Status == ShoeStock.InventoryStatus.Sold)
                {
                    stock.Status = ShoeStock.InventoryStatus.Available;
                    stock.PurchaseDate = null;
                }
            }

            // Xóa liên kết hàng với đơn đã hủy.
            _context.OrderStocks.Remove(orderStock);
        }
    }



    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateStatus(
        int orderId,
        string status)
    {
        if (!IsAdmin() && !IsStaff())
            return Forbid();

        var allowedStatuses = new[]
        {
        "Pending",
        "Processing",
        "Shipped",
        "Delivered",
        "Cancelled"
    };

        if (!allowedStatuses.Contains(status))
            return BadRequest("Invalid order status.");

        var order = await _context.Orders
            .FirstOrDefaultAsync(o => o.OrderId == orderId);

        if (order == null)
            return NotFound();


        // Không cho Staff/Admin thay đổi trạng thái
        // khi đơn hàng vẫn còn thời gian giữ sản phẩm.
        var reservationCheckTime = DateTime.UtcNow;

        var hasActiveReservation = await _context.OrderStocks
            .AnyAsync(os =>
                os.OrderDetail != null &&
                os.OrderDetail.OrderId == orderId &&
                os.ShoeStock != null &&
                os.ShoeStock.Status == ShoeStock.InventoryStatus.Reserved &&
                os.ShoeStock.ReservedUntil != null &&
                os.ShoeStock.ReservedUntil > reservationCheckTime);

        if (hasActiveReservation)
        {
            TempData["OrderError"] =
                "This order is currently reserved. Its status cannot be changed until the reservation expires.";

            return RedirectToAction(nameof(Details), new { id = orderId });
        }


        if (order.Status == "Cancelled")
        {
            TempData["OrderError"] = "This order has already been cancelled.";
            return RedirectToAction(nameof(Details), new { id = orderId });
        }

        if (status == "Cancelled")
        {
            if (order.PaymentStatus == "Paid")
            {
                TempData["OrderError"] =
                    "This order has been paid. Please process a refund before cancellation.";

                return RedirectToAction(nameof(Details), new { id = orderId });
            }

            // Không cho hủy VNPay đang chờ thanh toán ở bước này.
            // Cần xử lý giao dịch đến muộn và giải phóng reservation đồng bộ.
            if (order.PaymentMethod == "VNPay" &&
                order.PaymentStatus == "Pending")
            {
                TempData["OrderError"] =
                    "This VNPay order is awaiting payment verification.";

                return RedirectToAction(nameof(Details), new { id = orderId });
            }

            await using var transaction =
                await _context.Database.BeginTransactionAsync();

            await ReleaseOrderStocksAsync(order);

            order.Status = "Cancelled";

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        else
        {
            order.Status = status;
            await _context.SaveChangesAsync();
        }

        return RedirectToAction(nameof(Details), new { id = orderId });
    }



    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelOrder(int orderId)
    {
        var username = HttpContext.Session.GetString("Username");

        if (username == null)
        {
            return RedirectToAction("Login", "Account");
        }

        var order = await _context.Orders
            .FirstOrDefaultAsync(o => o.OrderId == orderId);

        if (order == null)
            return NotFound();

        // Khách chỉ được hủy đơn của chính mình.
        if (order.Username != username)
            return Forbid();

        // Chỉ được hủy trước khi giao hàng.
        if (order.Status != "Pending" &&
            order.Status != "Processing")
        {
            TempData["OrderError"] =
                "This order can no longer be cancelled.";

            return RedirectToAction(nameof(Details), new { id = orderId });
        }

        if (order.PaymentStatus == "Paid")
        {
            TempData["OrderError"] =
                "This order has already been paid. Please contact support for a refund.";

            return RedirectToAction(nameof(Details), new { id = orderId });
        }

        // Chưa cho khách tự hủy VNPay Pending.
        // Tránh trường hợp VNPay báo thanh toán thành công sau khi hàng đã được trả kho.
        if (order.PaymentMethod == "VNPay" &&
            order.PaymentStatus == "Pending")
        {
            TempData["OrderError"] =
                "Your VNPay payment is still being verified.";

            return RedirectToAction(nameof(Details), new { id = orderId });
        }

        await using var transaction =
            await _context.Database.BeginTransactionAsync();

        await ReleaseOrderStocksAsync(order);

        order.Status = "Cancelled";

        await _context.SaveChangesAsync();
        await transaction.CommitAsync();

        TempData["OrderSuccess"] =
            "Order cancelled successfully.";

        return RedirectToAction(nameof(Details), new { id = orderId });
    }
}
