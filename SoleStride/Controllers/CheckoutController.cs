using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SoleStride.Helpers;
using SoleStride.Models;
using SoleStride.Services;
using System.Text.Json;
using System.Transactions;
using System.Globalization;

public class CheckoutController : Controller
{
    private readonly SoleStrideDbContext _context;
    private readonly IVnPayService _vnPayService;
    private readonly VnPayConfig _vnPayConfig;
    private readonly PayPalClient _payPalClient;

    // Tỷ giá cố định: 1 USD = 26.000 VND
    private const decimal VND_TO_USD_RATE = 26000m;

    // Shipping fee configuration
    private const decimal FREE_SHIPPING_THRESHOLD = 1000000m;
    private const decimal SHIPPING_FEE = 50000m;

    public CheckoutController(
     SoleStrideDbContext context,
     IVnPayService vnPayService,
     IOptions<VnPayConfig> vnPayConfig,
     PayPalClient payPalClient)
    {
        _context = context;
        _vnPayService = vnPayService;
        _vnPayConfig = vnPayConfig.Value;
        _payPalClient = payPalClient;
    }

    // Xác định nguồn giỏ hàng đang Checkout.
    private bool IsBuyNowCheckout()
    {
        return HttpContext.Session.GetString("CheckoutSource")
            == "BuyNow";
    }

    private static decimal CalculateShippingFee(decimal productSubtotal)
    {
        return productSubtotal >= FREE_SHIPPING_THRESHOLD
            ? 0m
            : SHIPPING_FEE;
    }

    // Lấy giỏ hàng theo nguồn Checkout.
    private async Task<List<CartItem>> GetCartWithCurrentPricesAsync()
    {
        // Buy Now luôn đọc từ Session riêng.
        if (IsBuyNowCheckout())
        {
            var data = HttpContext.Session.GetString("BuyNowCart");

            var buyNowCart = data == null
                ? new List<CartItem>()
                : JsonSerializer.Deserialize<List<CartItem>>(data)
                    ?? new List<CartItem>();

            return await RefreshCartPricesAsync(buyNowCart);
        }

        // Giỏ chính: người đăng nhập đọc từ DB.
        var username = HttpContext.Session.GetString("Username");

        if (!string.IsNullOrEmpty(username))
        {
            var dbCart = await _context.ShoppingCarts
                .Include(c => c.Items)
                    .ThenInclude(i => i.Shoes)
                .FirstOrDefaultAsync(c => c.Username == username);

            if (dbCart == null)
                return new List<CartItem>();

            var cart = dbCart.Items
                .Where(i => i.Shoes != null)
                .Select(i => new CartItem
                {
                    ProductId = i.ProductId,
                    ShoesName = i.Shoes!.ShoesName,
                    ImageUrl = i.Shoes.ImageUrl,
                    Price = i.Shoes.Price,
                    SalePercentage = i.Shoes.SalePercentage,
                    Quantity = i.Quantity
                })
                .ToList();

            return await RefreshCartPricesAsync(cart);
        }

        // Khách chưa đăng nhập: đọc Session.
        var sessionData = HttpContext.Session.GetString("Cart");

        var guestCart = sessionData == null
            ? new List<CartItem>()
            : JsonSerializer.Deserialize<List<CartItem>>(sessionData)
                ?? new List<CartItem>();

        return await RefreshCartPricesAsync(guestCart);
    }

    // Đồng bộ thông tin sản phẩm và giá mới nhất.
    private async Task<List<CartItem>> RefreshCartPricesAsync(
        List<CartItem> cart)
    {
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
            s => s.ProductId);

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

        return cart;
    }

    // Xóa đúng giỏ hàng sau khi tạo đơn thành công.
    private async Task ClearCheckoutCartAsync()
    {
        if (IsBuyNowCheckout())
        {
            HttpContext.Session.Remove("BuyNowCart");
        }
        else
        {
            var username = HttpContext.Session.GetString("Username");

            if (!string.IsNullOrEmpty(username))
            {
                var dbCart = await _context.ShoppingCarts
                    .Include(c => c.Items)
                    .FirstOrDefaultAsync(c => c.Username == username);

                if (dbCart != null)
                {
                    _context.ShoppingCartItems.RemoveRange(dbCart.Items);
                    dbCart.UpdatedAt = DateTime.Now;

                    await _context.SaveChangesAsync();
                }
            }
            else
            {
                HttpContext.Session.Remove("Cart");
            }
        }

        HttpContext.Session.Remove("CheckoutSource");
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
    public async Task<IActionResult> Index(string? source)
    {
        if (source == "BuyNow" || source == "Cart")
        {
            HttpContext.Session.SetString("CheckoutSource", source);
        }
        else if (HttpContext.Session.GetString("CheckoutSource") == null)
        {
            HttpContext.Session.SetString("CheckoutSource", "Cart");
        }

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

        var addresses = await _context.Addresses
            .Where(a => a.Username == username)
            .OrderByDescending(a => a.IsDefault)
            .ThenByDescending(a => a.AddressId)
            .ToListAsync();

        ViewBag.Addresses = addresses;

        // Tính tổng tiền sản phẩm sau giảm giá.
        decimal productSubtotal = 0;

        foreach (var item in cart)
        {
            decimal discount = Convert.ToDecimal(
                item.SalePercentage ?? 0f);

            decimal unitPrice = decimal.Round(
                item.Price * (100m - discount) / 100m,
                0,
                MidpointRounding.AwayFromZero);

            productSubtotal += unitPrice * item.Quantity;
        }

        decimal shippingFee = CalculateShippingFee(productSubtotal);

        ViewBag.ProductSubtotal = productSubtotal;
        ViewBag.ShippingFee = shippingFee;
        ViewBag.TotalAmount = productSubtotal + shippingFee;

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

        if (paymentMethod != "COD" &&
            paymentMethod != "VNPay" &&
            paymentMethod != "PayPal")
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
            // Tính tổng tiền sản phẩm sau giảm giá.
            decimal productSubtotal = 0;

            foreach (var item in cart)
            {
                decimal discount = Convert.ToDecimal(
                    item.SalePercentage ?? 0f);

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

                productSubtotal += unitPrice * item.Quantity;
            }

            // Tự động tính phí vận chuyển.
            decimal shippingFee = CalculateShippingFee(productSubtotal);

            // Tổng thanh toán bao gồm phí vận chuyển.
            decimal totalAmount = productSubtotal + shippingFee;

            // Tạo đơn hàng.
            var order = new Order
            {
                Username = username,
                OrderDate = DateTime.UtcNow,
                TotalAmount = totalAmount,
                ShippingFee = shippingFee,
                Status = "Pending",
                PaymentMethod = paymentMethod,
                PaymentStatus = paymentMethod == "COD"
                    ? "Unpaid"
                    : "Pending",

                ShippingAddress = address.AddressLine,
                ReceiverName = address.RecipientName,
                Phone = address.Phone,
                CustomerNote = customerNote
            };

            _context.Orders.Add(order);
            await _context.SaveChangesAsync();

            // Thời điểm hết hạn giữ hàng: 10 phút.
            DateTime reservedUntil = DateTime.UtcNow.AddSeconds(20);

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
                    if (paymentMethod == "VNPay" ||
                        paymentMethod == "PayPal")
                    {
                        // Chưa thanh toán: tạm giữ hàng.
                        stock.Status =
                            ShoeStock.InventoryStatus.Reserved;

                        stock.ReservedUntil = reservedUntil;
                    }
                    else
                    {
                        // COD: chuyển hàng sang Sold theo luồng hiện tại.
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
            string? paypalApprovalUrl = null;

            // =========================
            // TẠO URL THANH TOÁN VNPAY
            // =========================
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

            // =========================
            // TẠO ĐƠN THANH TOÁN PAYPAL
            // =========================
            if (paymentMethod == "PayPal")
            {
                // Quy đổi VND sang USD.
                decimal amountUsd = decimal.Round(
                    order.TotalAmount / VND_TO_USD_RATE,
                    2,
                    MidpointRounding.AwayFromZero);

                if (amountUsd <= 0)
                {
                    throw new InvalidOperationException(
                        "PayPal payment amount must be greater than zero.");
                }

                // URL PayPal chuyển khách về sau khi duyệt hoặc hủy.
                string returnUrl = Url.Action(
                    nameof(PayPalReturn),
                    "Checkout",
                    null,
                    Request.Scheme)!;

                string cancelUrl = Url.Action(
                    nameof(PayPalCancel),
                    "Checkout",
                    new { orderId = order.OrderId },
                    Request.Scheme)!;

                // Gọi PayPal API để tạo đơn thanh toán.
                using var paypalResponse =
                    await _payPalClient.CreateOrderAsync(
                        amountUsd,
                        "USD",
                        order.OrderId.ToString(),
                        returnUrl,
                        cancelUrl);

                var root = paypalResponse.RootElement;

                // Lấy PayPal Order ID.
                string paypalOrderId =
                    root.GetProperty("id").GetString()
                    ?? throw new InvalidOperationException(
                        "PayPal did not return an Order ID.");

                // Tìm đường dẫn approve để chuyển khách sang PayPal.
                if (!root.TryGetProperty("links", out var links))
                {
                    throw new InvalidOperationException(
                        "PayPal did not return approval links.");
                }

                foreach (var link in links.EnumerateArray())
                {
                    if (link.TryGetProperty("rel", out var rel) &&
                        rel.GetString() == "approve" &&
                        link.TryGetProperty("href", out var href))
                    {
                        paypalApprovalUrl = href.GetString();
                        break;
                    }
                }

                if (string.IsNullOrWhiteSpace(paypalApprovalUrl))
                {
                    throw new InvalidOperationException(
                        "PayPal approval URL was not found.");
                }

                // Lưu mã đơn PayPal vào đơn hàng SoleStride.
                order.PayPalOrderId = paypalOrderId;

                await _context.SaveChangesAsync();
            }

            await transaction.CommitAsync();

            // Chỉ xóa giỏ hàng đang Checkout.
            await ClearCheckoutCartAsync();

            if (paymentMethod == "VNPay")
            {
                return Redirect(paymentUrl!);
            }

            if (paymentMethod == "PayPal")
            {
                return Redirect(paypalApprovalUrl!);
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
                // VNPay xác nhận đã thanh toán thành công,
                // nhưng đơn đã hết hạn giữ hàng trước đó.
                if (currentOrder.PaymentStatus == "Expired" ||
                    currentOrder.Status == "Cancelled")
                {
                    currentOrder.PaymentStatus = "RefundRequired";
                    currentOrder.PaymentTransactionNo = transactionNo;
                    currentOrder.PaymentDate = DateTime.UtcNow;

                    // Giải phóng nếu vẫn còn sản phẩm ở trạng thái Reserved.
                    foreach (var orderStock in orderStocks)
                    {
                        var stock = orderStock.ShoeStock;

                        if (stock != null &&
                            stock.Status == ShoeStock.InventoryStatus.Reserved)
                        {
                            stock.Status = ShoeStock.InventoryStatus.Available;
                            stock.ReservedUntil = null;
                        }

                        _context.OrderStocks.Remove(orderStock);
                    }

                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();

                    return ResponseVNPay("00", "Confirm Success");
                }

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


    // =========================
    // PAYPAL RETURN
    // =========================

    [HttpGet]
    public async Task<IActionResult> PayPalReturn(string? token)
    {
        var username = HttpContext.Session.GetString("Username");

        if (username == null)
            return RedirectToAction("Login", "Account");

        if (string.IsNullOrWhiteSpace(token))
        {
            TempData["PaymentMessage"] =
                "Invalid PayPal payment information.";

            return RedirectToAction("Index", "Home");
        }

        // Tìm đúng đơn hàng của người đang đăng nhập
        // và đối chiếu PayPal Order ID.
        var order = await _context.Orders
            .FirstOrDefaultAsync(o =>
                o.PayPalOrderId == token &&
                o.Username == username &&
                o.PaymentMethod == "PayPal");

        if (order == null)
            return NotFound();

        // Tránh xử lý lại đơn đã thanh toán.
        if (order.PaymentStatus == "Paid")
        {
            TempData["PaymentMessage"] =
                "Payment successful! Your order has been paid.";

            return RedirectToAction(
                "Details", "Order", new { id = order.OrderId });
        }

        if (order.PaymentStatus == "RefundRequired")
        {
            TempData["PaymentMessage"] =
                "Payment was received, but your order requires a refund.";

            return RedirectToAction(
                "Details", "Order", new { id = order.OrderId });
        }

        try
        {
            // 1. Gọi PayPal API để thực hiện Capture.
            using var paypalResponse =
                await _payPalClient.CaptureOrderAsync(token);

            var root = paypalResponse.RootElement;

            // 2. Kiểm tra trạng thái đơn hàng PayPal.
            if (!root.TryGetProperty("status", out var orderStatus) ||
                orderStatus.GetString() != "COMPLETED")
            {
                TempData["PaymentMessage"] =
                    "PayPal payment has not been completed.";

                return RedirectToAction(
                    "Details", "Order", new { id = order.OrderId });
            }

            // 3. Kiểm tra purchase_units.
            if (!root.TryGetProperty("purchase_units", out var purchaseUnits) ||
                purchaseUnits.ValueKind != JsonValueKind.Array ||
                purchaseUnits.GetArrayLength() == 0)
            {
                throw new InvalidOperationException(
                    "Invalid PayPal purchase units.");
            }

            var purchaseUnit = purchaseUnits[0];

            // Đối chiếu mã đơn hàng SoleStride.
            if (!purchaseUnit.TryGetProperty("reference_id", out var referenceId) ||
                referenceId.GetString() != order.OrderId.ToString())
            {
                throw new InvalidOperationException(
                    "PayPal order reference does not match.");
            }

            // 4. Lấy thông tin Capture.
            if (!purchaseUnit.TryGetProperty("payments", out var payments) ||
                !payments.TryGetProperty("captures", out var captures) ||
                captures.ValueKind != JsonValueKind.Array ||
                captures.GetArrayLength() == 0)
            {
                throw new InvalidOperationException(
                    "PayPal capture information was not found.");
            }

            var capture = captures[0];

            if (!capture.TryGetProperty("status", out var captureStatus) ||
                captureStatus.GetString() != "COMPLETED")
            {
                throw new InvalidOperationException(
                    "PayPal capture was not completed.");
            }

            // 5. Lấy mã giao dịch PayPal.
            string captureId =
                capture.GetProperty("id").GetString()
                ?? throw new InvalidOperationException(
                    "PayPal capture ID was not found.");

            // 6. Kiểm tra số tiền và loại tiền.
            var amount = capture.GetProperty("amount");

            string currencyCode =
                amount.GetProperty("currency_code").GetString() ?? "";

            string amountValue =
                amount.GetProperty("value").GetString() ?? "";

            decimal expectedAmountUsd = decimal.Round(
                order.TotalAmount / VND_TO_USD_RATE,
                2,
                MidpointRounding.AwayFromZero);

            if (currencyCode != "USD" ||
                !decimal.TryParse(
                    amountValue,
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture,
                    out decimal actualAmountUsd) ||
                actualAmountUsd != expectedAmountUsd)
            {
                throw new InvalidOperationException(
                    "PayPal payment amount does not match.");
            }

            // 7. Bắt đầu transaction để cập nhật đơn hàng và kho.
            await using var transaction =
                await _context.Database.BeginTransactionAsync(
                    System.Data.IsolationLevel.Serializable);

            var currentOrder = await _context.Orders
                .FirstOrDefaultAsync(o => o.OrderId == order.OrderId);

            if (currentOrder == null)
            {
                await transaction.RollbackAsync();
                return NotFound();
            }

            // Kiểm tra lại để tránh xử lý trùng.
            if (currentOrder.PaymentStatus == "Paid")
            {
                await transaction.CommitAsync();

                TempData["PaymentMessage"] =
                    "Payment successful! Your order has been paid.";

                return RedirectToAction(
                    "Details", "Order", new { id = currentOrder.OrderId });
            }

            // Lấy các đôi giày đã được giữ cho đơn hàng.
            var orderStocks = await _context.OrderStocks
                .Include(os => os.ShoeStock)
                .Include(os => os.OrderDetail)
                .Where(os => os.OrderDetail!.OrderId == currentOrder.OrderId)
                .ToListAsync();

            int expectedStockCount = await _context.OrderDetails
                .Where(d => d.OrderId == currentOrder.OrderId)
                .SumAsync(d => d.Quantity);

            // 8. Kiểm tra hàng còn được giữ hợp lệ không.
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
                // PayPal đã thu tiền nhưng hàng không còn được giữ hợp lệ.
                // Không đánh dấu đơn hàng là Paid.
                currentOrder.PaymentStatus = "RefundRequired";
                currentOrder.PaymentTransactionNo = captureId;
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

                TempData["PaymentMessage"] =
                    "Payment was received, but the reservation expired. " +
                    "Your order requires a refund.";

                return RedirectToAction(
                    "Details", "Order", new { id = currentOrder.OrderId });
            }

            // 9. Thanh toán thành công và hàng vẫn được giữ hợp lệ.
            currentOrder.PaymentStatus = "Paid";
            currentOrder.PaymentTransactionNo = captureId;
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

            TempData["PaymentMessage"] =
                "Payment successful! Your order has been paid.";

            return RedirectToAction(
                "Details", "Order", new { id = currentOrder.OrderId });
        }
        catch (Exception)
        {
            TempData["PaymentMessage"] =
                "Unable to verify PayPal payment. Please check your order status.";

            return RedirectToAction(
                "Details", "Order", new { id = order.OrderId });
        }
    }


    // =========================
    // PAYPAL CANCEL
    // =========================

    [HttpGet]
    public async Task<IActionResult> PayPalCancel(int orderId)
    {
        var username = HttpContext.Session.GetString("Username");

        if (username == null)
            return RedirectToAction("Login", "Account");

        // Chỉ cho phép người sở hữu đơn hàng truy cập.
        var order = await _context.Orders
            .FirstOrDefaultAsync(o =>
                o.OrderId == orderId &&
                o.Username == username &&
                o.PaymentMethod == "PayPal");

        if (order == null)
            return NotFound();

        if (order.PaymentStatus == "Paid")
        {
            TempData["PaymentMessage"] =
                "This order has already been paid successfully.";
        }
        else if (order.PaymentStatus == "RefundRequired")
        {
            TempData["PaymentMessage"] =
                "Your payment requires a refund. Please contact support.";
        }
        else
        {
            TempData["PaymentMessage"] =
                "You cancelled the PayPal payment. " +
                "Your order is still pending payment.";
        }

        // Không tự động hủy đơn hoặc giải phóng hàng tại đây.
        // Cleanup Service sẽ xử lý khi ReservedUntil hết hạn.

        return RedirectToAction(
            "Details",
            "Order",
            new { id = order.OrderId });
    }



    [HttpGet("/Checkout/VnPayReturn")]
    public async Task<IActionResult> VnPayReturn()
    {
        // 1. Kiểm tra chữ ký VNPay.
        var vnpay = new VnPayLibrary();

        var responseData = vnpay.GetResponseData(Request.Query);

        string secureHash =
            Request.Query["vnp_SecureHash"].ToString();

        bool isValidSignature = vnpay.ValidateSignature(
            secureHash,
            _vnPayConfig.HashSecret,
            responseData);

        if (!isValidSignature)
            return BadRequest("Invalid VNPay signature.");

        // 2. Kiểm tra mã website.
        if (Request.Query["vnp_TmnCode"].ToString() !=
            _vnPayConfig.TmnCode)
        {
            return BadRequest("Invalid merchant.");
        }

        // 3. Lấy mã đơn hàng.
        string transactionRef =
            Request.Query["vnp_TxnRef"].ToString();

        if (!TryParseOrderId(transactionRef, out int orderId))
            return BadRequest("Invalid order reference.");

        // 4. Kiểm tra người dùng.
        var username = HttpContext.Session.GetString("Username");

        if (username == null)
            return RedirectToAction("Login", "Account");

        var order = await _context.Orders
            .FirstOrDefaultAsync(o =>
                o.OrderId == orderId &&
                o.Username == username &&
                o.PaymentMethod == "VNPay");

        if (order == null)
            return NotFound();

        // 5. Đối chiếu số tiền.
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

        // 6. Kiểm tra kết quả thanh toán.
        string responseCode =
            Request.Query["vnp_ResponseCode"].ToString();

        string transactionStatus =
            Request.Query["vnp_TransactionStatus"].ToString();

        string transactionNo =
            Request.Query["vnp_TransactionNo"].ToString();

        bool paymentSucceeded =
            responseCode == "00" &&
            transactionStatus == "00";

        if (!paymentSucceeded)
        {
            TempData["PaymentMessage"] =
                "Payment was unsuccessful. Please check your order status.";

            return RedirectToAction(
                "Details", "Order", new { id = orderId });
        }

        // 7. Giao dịch thành công: cập nhật trạng thái ngay tại Return.
        await using var transaction =
            await _context.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.Serializable);

        try
        {
            var currentOrder = await _context.Orders
                .FirstOrDefaultAsync(o => o.OrderId == orderId);

            if (currentOrder == null)
            {
                await transaction.RollbackAsync();
                return NotFound();
            }

            // Tránh xử lý giao dịch nhiều lần.
            if (currentOrder.PaymentStatus == "Paid")
            {
                await transaction.CommitAsync();

                TempData["PaymentMessage"] =
                    "Payment successful! Your order has been paid.";

                return RedirectToAction(
                    "Details", "Order", new { id = orderId });
            }

            if (currentOrder.PaymentStatus == "RefundRequired")
            {
                await transaction.CommitAsync();

                TempData["PaymentMessage"] =
                    "Payment was received, but your order requires a refund.";

                return RedirectToAction(
                    "Details", "Order", new { id = orderId });
            }

            // Lấy danh sách hàng được giữ.
            var orderStocks = await _context.OrderStocks
                .Include(os => os.ShoeStock)
                .Include(os => os.OrderDetail)
                .Where(os => os.OrderDetail!.OrderId == orderId)
                .ToListAsync();

            int expectedStockCount = await _context.OrderDetails
                .Where(d => d.OrderId == orderId)
                .SumAsync(d => d.Quantity);

            // Kiểm tra thời hạn và số lượng hàng được giữ.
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

            // 8. Thanh toán thành công nhưng hàng đã hết hạn
            // hoặc không còn được giữ hợp lệ.
            if (!reservationValid)
            {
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

                TempData["PaymentMessage"] =
                    "Payment was successful, but your reservation expired. " +
                    "Your order requires a refund.";

                return RedirectToAction(
                    "Details", "Order", new { id = orderId });
            }

            // 9. Thanh toán thành công và hàng vẫn còn hạn.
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

            TempData["PaymentMessage"] =
                "Payment successful! Your order has been paid.";

            return RedirectToAction(
                "Details", "Order", new { id = orderId });
        }
        catch (Exception)
        {
            await transaction.RollbackAsync();

            TempData["PaymentMessage"] =
                "Unable to update payment status. Please check your order status.";

            return RedirectToAction(
                "Details", "Order", new { id = orderId });
        }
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

        // Chỉ cho phép tiếp tục thanh toán đơn đang Pending.
        if ((order.PaymentMethod != "VNPay" &&
             order.PaymentMethod != "PayPal") ||
            order.Status != "Pending" ||
            order.PaymentStatus != "Pending")
        {
            TempData["OrderError"] =
                "This order is not eligible for payment.";

            return RedirectToAction(
                "Details", "Order", new { id = orderId });
        }

        // Lấy danh sách sản phẩm đang được giữ.
        var orderStocks = await _context.OrderStocks
            .Include(os => os.ShoeStock)
            .Include(os => os.OrderDetail)
            .Where(os => os.OrderDetail!.OrderId == orderId)
            .ToListAsync();

        int expectedStockCount = await _context.OrderDetails
            .Where(d => d.OrderId == orderId)
            .SumAsync(d => d.Quantity);

        DateTime now = DateTime.UtcNow;

        // Kiểm tra tất cả sản phẩm vẫn còn được giữ hợp lệ.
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

        // ==========================================
        // 1. THANH TOÁN BẰNG VNPAY
        // ==========================================
        if (order.PaymentMethod == "VNPay")
        {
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

        // ==========================================
        // 2. THANH TOÁN BẰNG PAYPAL
        // ==========================================
        if (order.PaymentMethod == "PayPal")
        {
            try
            {
                // Quy đổi VND sang USD theo tỷ giá đã chọn.
                decimal amountUSD = decimal.Round(
                    order.TotalAmount / VND_TO_USD_RATE,
                    2,
                    MidpointRounding.AwayFromZero);

                // URL PayPal trả khách về SoleStride.
                string returnUrl = Url.Action(
                    nameof(PayPalReturn),
                    "Checkout",
                    null,
                    Request.Scheme)!;

                // URL khi khách hủy thanh toán.
                string cancelUrl = Url.Action(
                    nameof(PayPalCancel),
                    "Checkout",
                    new { orderId = order.OrderId },
                    Request.Scheme)!;

                // Tạo PayPal Order mới.
                using var paypalResponse =
                    await _payPalClient.CreateOrderAsync(
                        amountUSD,
                        "USD",
                        order.OrderId.ToString(),
                        returnUrl,
                        cancelUrl);

                var root = paypalResponse.RootElement;

                // Lấy PayPal Order ID.
                string? paypalOrderId = root
                    .GetProperty("id")
                    .GetString();

                // Tìm đường dẫn để khách chuyển sang PayPal.
                string? approvalUrl = null;

                if (root.TryGetProperty("links", out var links))
                {
                    foreach (var link in links.EnumerateArray())
                    {
                        if (link.TryGetProperty("rel", out var rel) &&
                            rel.GetString() == "approve")
                        {
                            approvalUrl = link
                                .GetProperty("href")
                                .GetString();

                            break;
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(paypalOrderId) ||
                    string.IsNullOrWhiteSpace(approvalUrl))
                {
                    TempData["OrderError"] =
                        "Unable to create PayPal payment. Please try again.";

                    return RedirectToAction(
                        "Details", "Order", new { id = orderId });
                }

                // Lưu PayPal Order ID mới vào đơn hàng.
                order.PayPalOrderId = paypalOrderId;

                await _context.SaveChangesAsync();

                // Chuyển khách đến trang thanh toán PayPal.
                return Redirect(approvalUrl);
            }
            catch (Exception)
            {
                TempData["OrderError"] =
                    "An error occurred while connecting to PayPal. Please try again.";

                return RedirectToAction(
                    "Details", "Order", new { id = orderId });
            }
        }

        return RedirectToAction(
            "Details", "Order", new { id = orderId });
    }

}