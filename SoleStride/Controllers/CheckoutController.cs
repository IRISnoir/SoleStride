using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SoleStride.Helpers;
using SoleStride.Models;
using SoleStride.Services;
using System.Text.Json;
using System.Transactions;

public class CheckoutController : Controller
{
    private readonly SoleStrideDbContext _context;
    private readonly IVnPayService _vnPayService;
    private readonly VnPayConfig _vnPayConfig;

    public CheckoutController(
    SoleStrideDbContext context,
    IVnPayService vnPayService,
    IOptions<VnPayConfig> vnPayConfig)
    {
        _context = context;
        _vnPayService = vnPayService;
        _vnPayConfig = vnPayConfig.Value;
    }

    private List<CartItem> GetCart()
    {
        var data = HttpContext.Session.GetString("Cart");

        return data == null
            ? new List<CartItem>()
            : JsonSerializer.Deserialize<List<CartItem>>(data)
                ?? new List<CartItem>();
    }

    private void SaveCart(List<CartItem> cart)
    {
        HttpContext.Session.SetString(
            "Cart",
            JsonSerializer.Serialize(cart));
    }


    private async Task<List<CartItem>> GetCartWithCurrentPricesAsync()
    {
        var cart = GetCart();

        if (!cart.Any())
            return cart;

        var productIds = cart
            .Select(c => c.ProductId)
            .Distinct()
            .ToList();

        var shoesList = await _context.Shoes
            .Where(s => productIds.Contains(s.ProductId))
            .ToListAsync();

        var shoesDictionary = shoesList.ToDictionary(
            s => s.ProductId
        );

        foreach (var item in cart.ToList())
        {
            if (!shoesDictionary.TryGetValue(
                item.ProductId, out var shoes))
            {
                cart.Remove(item);
                continue;
            }

            item.ShoesName = shoes.ShoesName;
            item.ImageUrl = shoes.ImageUrl;
            item.Price = shoes.Price;
            item.SalePercentage = shoes.SalePercentage;
        }

        SaveCart(cart);

        return cart;
    }

    private static bool TryParseOrderId(
    string transactionRef,
    out int orderId)
    {
        int separatorIndex = transactionRef.IndexOf('_');

        string orderIdText = separatorIndex >= 0
            ? transactionRef.Substring(0, separatorIndex)
            : transactionRef;

        return int.TryParse(orderIdText, out orderId);
    }

    // =========================
    // CHECKOUT
    // =========================

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var username = HttpContext.Session.GetString("Username");

        if (username == null)
        {
            return RedirectToAction(
                "Login",
                "Account",
                new
                {
                    returnUrl = Request.Path + Request.QueryString
                });
        }

        var cart = await GetCartWithCurrentPricesAsync();

        if (!cart.Any())
        {
            return RedirectToAction("Index", "Cart");
        }

        // Lấy sổ địa chỉ của user đang đăng nhập
        var addresses = await _context.Addresses
            .Where(a => a.Username == username)
            .OrderByDescending(a => a.IsDefault)
            .ThenByDescending(a => a.AddressId)
            .ToListAsync();

        // Gửi danh sách địa chỉ sang View
        ViewBag.Addresses = addresses;

        return View(cart);
    }

    // =========================
    // CREATE ADDRESS
    // =========================

    [HttpGet]
    public IActionResult CreateAddress()
    {
        var username = HttpContext.Session.GetString("Username");

        if (username == null)
        {
            return RedirectToAction("Login", "Account");
        }

        ViewBag.DefaultName = username;

        return View("CreateAddress");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateAddress(Address address)
    {
        var username = HttpContext.Session.GetString("Username");

        if (username == null)
        {
            return RedirectToAction("Login", "Account");
        }

        if (!ModelState.IsValid)
        {
            foreach (var error in ModelState.Values.SelectMany(v => v.Errors))
            {
                Console.WriteLine("ERROR: " + error.ErrorMessage);
            }

            return View("CreateAddress", address);
        }

        address.Username = username;

        // Nếu chưa có địa chỉ nào thì tự động làm mặc định
        var hasAddress = await _context.Addresses
            .AnyAsync(a => a.Username == username);

        if (!hasAddress)
        {
            address.IsDefault = true;
        }

        // Nếu địa chỉ mới là mặc định
        if (address .IsDefault)
        {
            var oldAddresses = await _context.Addresses
                .Where(a => a.Username == username)
                .ToListAsync();

            foreach (var item in oldAddresses)
            {
                item.IsDefault = false;
            }
        }

        _context.Addresses.Add(address);

        await _context.SaveChangesAsync();

        TempData["AddressSuccess"] = "Address added successfully.";

        return RedirectToAction("Index", "Checkout");
    }

    // =========================
    // EDIT ADDRESS
    // =========================

    [HttpGet]
    public async Task<IActionResult> EditAddress(int id)
    {
        var username = HttpContext.Session.GetString("Username");

        if (username == null)
        {
            return RedirectToAction("Login", "Account");
        }

        var address = await _context.Addresses
            .FirstOrDefaultAsync(a =>
                a.AddressId == id &&
                a.Username == username);

        if (address == null)
        {
            return NotFound();
        }

        return View(address);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditAddress(
        int id,
        string recipientName,
        string phone,
        string addressLine,
        bool isDefault)
    {
        var username = HttpContext.Session.GetString("Username");

        if (username == null)
        {
            return RedirectToAction("Login", "Account");
        }

        var address = await _context.Addresses
            .FirstOrDefaultAsync(a =>
                a.AddressId == id &&
                a.Username == username);

        if (address == null)
        {
            return NotFound();
        }

        if (string.IsNullOrWhiteSpace(recipientName) ||
            string.IsNullOrWhiteSpace(phone) ||
            string.IsNullOrWhiteSpace(addressLine))
        {
            TempData["AddressError"] =
                "Please fill in all address information.";

            return RedirectToAction(
                nameof(EditAddress),
                new { id });
        }

        address.RecipientName = recipientName;
        address.Phone = phone;
        address.AddressLine = addressLine;

        if (isDefault)
        {
            var otherAddresses = await _context.Addresses
                .Where(a =>
                    a.Username == username &&
                    a.AddressId != id)
                .ToListAsync();

            foreach (var item in otherAddresses)
            {
                item.IsDefault = false;
            }

            address.IsDefault = true;
        }

        await _context.SaveChangesAsync();

        TempData["AddressSuccess"] =
            "Address updated successfully.";

        return RedirectToAction(nameof(Index));
    }

    // =========================
    // DELETE ADDRESS
    // =========================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAddress(int id)
    {
        var username = HttpContext.Session.GetString("Username");

        if (username == null)
        {
            return RedirectToAction("Login", "Account");
        }

        var address = await _context.Addresses
            .FirstOrDefaultAsync(a =>
                a.AddressId == id &&
                a.Username == username);

        if (address == null)
        {
            return NotFound();
        }

        bool wasDefault = address.IsDefault;

        _context.Addresses.Remove(address);

        await _context.SaveChangesAsync();

        // Nếu xoá địa chỉ mặc định,
        // chọn địa chỉ đầu tiên làm mặc định
        if (wasDefault)
        {
            var newDefault = await _context.Addresses
                .Where(a => a.Username == username)
                .OrderByDescending(a => a.AddressId)
                .FirstOrDefaultAsync();

            if (newDefault != null)
            {
                newDefault.IsDefault = true;

                await _context.SaveChangesAsync();
            }
        }

        TempData["AddressSuccess"] =
            "Address deleted successfully.";

        return RedirectToAction(nameof(Index));
    }

    // =========================
    // SET DEFAULT ADDRESS
    // =========================


    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PlaceOrder(
        int addressId,
        string? customerNote,
        string paymentMethod)
    {
        var username = HttpContext.Session.GetString("Username");

        if (username == null)
        {
            return RedirectToAction("Login", "Account");
        }

        if (paymentMethod != "COD" && paymentMethod != "VNPay")
        {
            TempData["CheckoutError"] = "Invalid payment method.";
            return RedirectToAction(nameof(Index));
        }

        var cart = await GetCartWithCurrentPricesAsync();

        if (!cart.Any())
            return RedirectToAction("Index", "Cart");

        foreach (var item in cart)
        {
            if (item.Quantity <= 0 || item.Price <= 0)
            {
                TempData["CheckoutError"] =
                    "Invalid product information in your cart.";
                return RedirectToAction("Index", "Cart");
            }

            if (item.SalePercentage.HasValue &&
                (item.SalePercentage.Value < 0 ||
                 item.SalePercentage.Value > 100))
            {
                TempData["CheckoutError"] =
                    "Invalid product discount information.";
                return RedirectToAction(nameof(Index));
            }
        }

        var address = await _context.Addresses
            .FirstOrDefaultAsync(a =>
                a.AddressId == addressId &&
                a.Username == username);

        if (address == null)
        {
            TempData["CheckoutError"] =
                "Please select a valid shipping address.";
            return RedirectToAction(nameof(Index));
        }

        await using var transaction =
            await _context.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.Serializable);

        try
        {
            // Tính tổng tiền sau giảm giá.
            decimal totalAmount = 0;

            foreach (var item in cart)
            {
                decimal discount = Convert.ToDecimal(item.SalePercentage ?? 0f);

                decimal unitPrice = decimal.Round(
                    item.Price * (100m - discount) / 100m,
                    0,
                    MidpointRounding.AwayFromZero);

                if (unitPrice < 1)
                {
                    TempData["CheckoutError"] =
                        "Product price is invalid after discount.";
                    return RedirectToAction(nameof(Index));
                }

                totalAmount += unitPrice * item.Quantity;
            }

            // Tạo đơn hàng.
            var order = new Order
            {
                Username = username,
                OrderDate = DateTime.UtcNow,
                TotalAmount = totalAmount,
                Status = "Pending",
                PaymentMethod = paymentMethod,
                PaymentStatus = paymentMethod == "VNPay"
                    ? "Pending"
                    : "Unpaid",

                ShippingAddress = address.AddressLine,
                ReceiverName = address.RecipientName,
                Phone = address.Phone,
                CustomerNote = customerNote
            };

            _context.Orders.Add(order);
            await _context.SaveChangesAsync();

            // Thời điểm hết hạn giữ hàng: 10 phút.
            DateTime reservedUntil = DateTime.UtcNow.AddSeconds(10);

            // Tạo chi tiết đơn và liên kết từng đôi giày vật lý.
            foreach (var item in cart)
            {
                decimal discount = Convert.ToDecimal(item.SalePercentage ?? 0f);

                decimal unitPrice = decimal.Round(
                    item.Price * (100m - discount) / 100m,
                    0,
                    MidpointRounding.AwayFromZero);

                // Lấy đúng số lượng tồn kho còn khả dụng.
                var stocks = await _context.ShoeStocks
                    .Where(s =>
                        s.ProductId == item.ProductId &&
                        s.Status == ShoeStock.InventoryStatus.Available)
                    .OrderBy(s => s.StockId)
                    .Take(item.Quantity)
                    .ToListAsync();

                if (stocks.Count < item.Quantity)
                {
                    TempData["CheckoutError"] =
                        $"Not enough stock for {item.ShoesName}.";

                    await transaction.RollbackAsync();
                    return RedirectToAction(nameof(Index));
                }

                var orderDetail = new OrderDetail
                {
                    OrderId = order.OrderId,
                    ProductId = item.ProductId,
                    Quantity = item.Quantity,
                    Price = unitPrice
                };

                _context.OrderDetails.Add(orderDetail);
                await _context.SaveChangesAsync();

                foreach (var stock in stocks)
                {
                    if (paymentMethod == "VNPay")
                    {
                        stock.Status =
                            ShoeStock.InventoryStatus.Reserved;

                        stock.ReservedUntil = reservedUntil;
                    }
                    else
                    {
                        stock.Status =
                            ShoeStock.InventoryStatus.Sold;

                        stock.PurchaseDate = DateTime.UtcNow;
                        stock.ReservedUntil = null;
                    }

                    _context.OrderStocks.Add(new OrderStock
                    {
                        OrderDetailId = orderDetail.OrderDetailId,
                        StockId = stock.StockId
                    });
                }
            }

            await _context.SaveChangesAsync();

            string? paymentUrl = null;

            // Tạo URL thanh toán VNPay.
            if (paymentMethod == "VNPay")
            {
                var paymentModel = new VnPayRequestModel
                {
                    OrderId = $"{order.OrderId}_{Guid.NewGuid():N}",
                    Amount = order.TotalAmount,
                    OrderInfo = $"Payment for SoleStride order {order.OrderId}"
                };

                paymentUrl = _vnPayService.CreatePaymentUrl(
                    HttpContext,
                    paymentModel);
            }

            await transaction.CommitAsync();

            // Chỉ xóa giỏ hàng sau khi tạo đơn thành công.
            SaveCart(new List<CartItem>());

            if (paymentMethod == "VNPay")
            {
                return Redirect(paymentUrl!);
            }

            TempData["OrderSuccess"] =
                "Your order has been placed successfully.";

            return RedirectToAction(
                "Details",
                "Order",
                new { id = order.OrderId });
        }
        catch (Exception)
        {
            await transaction.RollbackAsync();

            TempData["CheckoutError"] =
                "Unable to process your order. Please try again.";

            return RedirectToAction(nameof(Index));
        }
    }


    [HttpGet("/Checkout/VnPayIPN")]
    [HttpGet("/payment/vnpay-ipn")]
    public async Task<IActionResult> VnPayIPN()
    {
        IActionResult ResponseVNPay(string code, string message)
        {
            return Json(new
            {
                RspCode = code,
                Message = message
            });
        }

        try
        {
            if (string.IsNullOrWhiteSpace(_vnPayConfig.HashSecret) ||
                string.IsNullOrWhiteSpace(_vnPayConfig.TmnCode))
            {
                return ResponseVNPay("99", "Invalid configuration");
            }

            var vnpay = new VnPayLibrary();

            var responseData = vnpay.GetResponseData(Request.Query);

            string secureHash =
                Request.Query["vnp_SecureHash"].ToString();

            if (!vnpay.ValidateSignature(
                secureHash,
                _vnPayConfig.HashSecret,
                responseData))
            {
                return ResponseVNPay("97", "Invalid signature");
            }

            if (Request.Query["vnp_TmnCode"].ToString() !=
                _vnPayConfig.TmnCode)
            {
                return ResponseVNPay("97", "Invalid merchant");
            }

            string transactionRef =
                Request.Query["vnp_TxnRef"].ToString();

            if (!TryParseOrderId(transactionRef, out int orderId))
            {
                return ResponseVNPay("01", "Order not found");
            }

            var order = await _context.Orders
                .FirstOrDefaultAsync(o => o.OrderId == orderId);

            if (order == null)
                return ResponseVNPay("01", "Order not found");

            if (order.PaymentMethod != "VNPay")
                return ResponseVNPay("99", "Invalid payment method");          

            string amountString =
                Request.Query["vnp_Amount"].ToString();

            long expectedAmount = decimal.ToInt64(
                decimal.Round(
                    order.TotalAmount * 100m,
                    0,
                    MidpointRounding.AwayFromZero));

            if (!long.TryParse(amountString, out long actualAmount) ||
                actualAmount != expectedAmount)
            {
                return ResponseVNPay("04", "Invalid amount");
            }

            string responseCode =
                Request.Query["vnp_ResponseCode"].ToString();

            string transactionStatus =
                Request.Query["vnp_TransactionStatus"].ToString();

            string transactionNo =
                Request.Query["vnp_TransactionNo"].ToString();

            await using var transaction =
                await _context.Database.BeginTransactionAsync(
                    System.Data.IsolationLevel.Serializable);

            // Đọc lại đơn hàng bên trong transaction.
            var currentOrder = await _context.Orders
                .FirstOrDefaultAsync(o => o.OrderId == orderId);

            if (currentOrder == null)
                return ResponseVNPay("01", "Order not found");

            // IPN có thể được gửi lại nhiều lần.
            if (currentOrder.PaymentStatus == "Paid" ||
                currentOrder.PaymentStatus == "RefundRequired")
            {
                await transaction.CommitAsync();
                return ResponseVNPay("00", "Confirm Success");
            }

            var orderStocks = await _context.OrderStocks
                .Include(os => os.ShoeStock)
                .Include(os => os.OrderDetail)
                .Where(os => os.OrderDetail!.OrderId == orderId)
                .ToListAsync();

            if (responseCode == "00" && transactionStatus == "00")
            {
                int expectedStockCount = await _context.OrderDetails
                    .Where(d => d.OrderId == orderId)
                    .SumAsync(d => d.Quantity);

                bool reservationValid =
                    currentOrder.PaymentStatus == "Pending" &&
                    currentOrder.Status != "Cancelled" &&
                    expectedStockCount > 0 &&
                    orderStocks.Count == expectedStockCount &&
                    orderStocks.All(os =>
                        os.ShoeStock != null &&
                        os.ShoeStock.Status ==
                            ShoeStock.InventoryStatus.Reserved &&
                        os.ShoeStock.ReservedUntil != null &&
                        os.ShoeStock.ReservedUntil > DateTime.UtcNow);

                if (!reservationValid)
                {
                    // VNPay đã thu tiền nhưng đơn không còn giữ đủ hàng.
                    currentOrder.PaymentStatus = "RefundRequired";
                    currentOrder.PaymentTransactionNo = transactionNo;
                    currentOrder.PaymentDate = DateTime.UtcNow;

                    foreach (var orderStock in orderStocks)
                    {
                        var stock = orderStock.ShoeStock;

                        if (stock != null &&
                            stock.Status == ShoeStock.InventoryStatus.Reserved)
                        {
                            stock.Status =
                                ShoeStock.InventoryStatus.Available;

                            stock.ReservedUntil = null;
                        }

                        _context.OrderStocks.Remove(orderStock);
                    }

                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();

                    return ResponseVNPay("00", "Confirm Success");
                }

                // Đơn còn đủ hàng và thời hạn giữ hàng hợp lệ.
                currentOrder.PaymentStatus = "Paid";
                currentOrder.PaymentTransactionNo = transactionNo;
                currentOrder.PaymentDate = DateTime.UtcNow;

                foreach (var orderStock in orderStocks)
                {
                    var stock = orderStock.ShoeStock!;

                    stock.Status = ShoeStock.InventoryStatus.Sold;
                    stock.PurchaseDate = DateTime.UtcNow;
                    stock.ReservedUntil = null;
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return ResponseVNPay("00", "Confirm Success");
            }

            // Chỉ xử lý thất bại nếu đơn vẫn đang chờ thanh toán.

            // Thanh toán thất bại không đồng nghĩa với hết hạn giữ hàng.
            // Giữ đơn ở trạng thái Pending để khách có thể thanh toán lại.
            // Cleanup Service sẽ giải phóng hàng khi ReservedUntil hết hạn.

            await transaction.CommitAsync();

            return ResponseVNPay("00", "Confirm Success");
        }
        catch (Exception)
        {
            return ResponseVNPay("99", "Unknown error");
        }
    }



    [HttpGet("/Checkout/VnPayReturn")]
    public async Task<IActionResult> VnPayReturn()
    {
        // 1. Kiểm tra chữ ký
        var vnpay = new VnPayLibrary();

        var responseData = vnpay.GetResponseData(Request.Query);

        string secureHash =
            Request.Query["vnp_SecureHash"].ToString();

        bool isValidSignature = vnpay.ValidateSignature(
            secureHash,
            _vnPayConfig.HashSecret,
            responseData);

        if (!isValidSignature)
        {
            return BadRequest("Invalid VNPay signature.");
        }

        // 2. Kiểm tra mã website
        if (Request.Query["vnp_TmnCode"].ToString() != _vnPayConfig.TmnCode)
        {
            return BadRequest("Invalid merchant.");
        }
        
            
        // 3. Kiểm tra mã đơn hàng
        string transactionRef =
            Request.Query["vnp_TxnRef"].ToString();

        if (!TryParseOrderId(transactionRef, out int orderId))
        {
            return BadRequest("Invalid order reference.");
        }

        // 4. Lấy đơn hàng của người đang đăng nhập
        var username = HttpContext.Session.GetString("Username");

        if (username == null)
        {
            return RedirectToAction("Login", "Account");
        }

        var order = await _context.Orders
            .FirstOrDefaultAsync(o =>
                o.OrderId == orderId &&
                o.Username == username);

        if (order == null)
        {
            return NotFound();
        }

        // 5. Đối chiếu số tiền
        long expectedAmount = decimal.ToInt64(
            decimal.Round(
                order.TotalAmount * 100m,
                0,
                MidpointRounding.AwayFromZero));

        if (!long.TryParse(
                Request.Query["vnp_Amount"].ToString(),
                out long actualAmount) ||
            actualAmount != expectedAmount)
        {
            return BadRequest("Invalid payment amount.");
        }

        // 6. Kiểm tra kết quả VNPay trả về
        string responseCode =
            Request.Query["vnp_ResponseCode"].ToString();

        string transactionStatus =
            Request.Query["vnp_TransactionStatus"].ToString();

        bool paymentSucceeded =
            responseCode == "00" &&
            transactionStatus == "00";

        // 7. Không cập nhật PaymentStatus tại Return.
        // IPN mới là nguồn xác nhận thanh toán chính thức.
        if (order.PaymentStatus == "Paid")
        {
            TempData["PaymentMessage"] =
                "Payment successful! Your order has been paid.";
        }
        else if (paymentSucceeded)
        {
            TempData["PaymentMessage"] =
                "VNPay reported successful payment. Your order is being verified.";
        }
        else
        {
            TempData["PaymentMessage"] =
                "Payment was unsuccessful. Please check your order payment status.";
        }

        return RedirectToAction(
            "Details",
            "Order",
            new { id = order.OrderId });
    }

    // =========================
    // CONTINUE PAYMENT
    // =========================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ContinuePayment(int orderId)
    {
        var username = HttpContext.Session.GetString("Username");

        if (username == null)
            return RedirectToAction("Login", "Account");

        var order = await _context.Orders
            .FirstOrDefaultAsync(o =>
                o.OrderId == orderId &&
                o.Username == username);

        if (order == null)
            return NotFound();

        if (order.PaymentMethod != "VNPay" ||
            order.Status != "Pending" ||
            order.PaymentStatus != "Pending")
        {
            TempData["OrderError"] =
                "This order is not eligible for payment.";

            return RedirectToAction(
                "Details", "Order", new { id = orderId });
        }

        var orderStocks = await _context.OrderStocks
            .Include(os => os.ShoeStock)
            .Include(os => os.OrderDetail)
            .Where(os => os.OrderDetail!.OrderId == orderId)
            .ToListAsync();

        int expectedStockCount = await _context.OrderDetails
            .Where(d => d.OrderId == orderId)
            .SumAsync(d => d.Quantity);

        DateTime now = DateTime.UtcNow;

        bool reservationValid =
            expectedStockCount > 0 &&
            orderStocks.Count == expectedStockCount &&
            orderStocks.All(os =>
                os.ShoeStock != null &&
                os.ShoeStock.Status ==
                    ShoeStock.InventoryStatus.Reserved &&
                os.ShoeStock.ReservedUntil.HasValue &&
                os.ShoeStock.ReservedUntil.Value > now);

        if (!reservationValid)
        {
            TempData["OrderError"] =
                "The reservation has expired. You cannot continue payment.";

            return RedirectToAction(
                "Details", "Order", new { id = orderId });
        }

        var paymentModel = new VnPayRequestModel
        {
            OrderId = $"{order.OrderId}_{Guid.NewGuid():N}",
            Amount = order.TotalAmount,
            OrderInfo = $"Payment for SoleStride order {order.OrderId}"
        };

        string paymentUrl = _vnPayService.CreatePaymentUrl(
            HttpContext,
            paymentModel);

        return Redirect(paymentUrl);
    }
}