
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoleStride.Models;

public class CartController : Controller
{
    private readonly SoleStrideDbContext _context;

    public CartController(SoleStrideDbContext context)
    {
        _context = context;
    }

    // Lấy giỏ hàng Session dành cho khách chưa đăng nhập.
    private List<CartItem> GetSessionCart()
    {
        var data = HttpContext.Session.GetString("Cart");

        return data == null
            ? new List<CartItem>()
            : JsonSerializer.Deserialize<List<CartItem>>(data)
                ?? new List<CartItem>();
    }

    private void SaveSessionCart(List<CartItem> cart)
    {
        HttpContext.Session.SetString(
            "Cart",
            JsonSerializer.Serialize(cart));
    }

    // Lấy hoặc tạo giỏ hàng DB của tài khoản.
    private async Task<ShoppingCart> GetOrCreateDbCartAsync(string username)
    {
        var cart = await _context.ShoppingCarts
            .Include(c => c.Items)
            .FirstOrDefaultAsync(c => c.Username == username);

        if (cart == null)
        {
            cart = new ShoppingCart
            {
                Username = username,
                CreatedAt = DateTime.Now,
                UpdatedAt = DateTime.Now
            };

            _context.ShoppingCarts.Add(cart);
            await _context.SaveChangesAsync();
        }

        return cart;
    }

    // Chuyển dữ liệu giỏ DB thành CartItem để dùng lại View hiện tại.
    private async Task<List<CartItem>> GetDbCartAsync(string username)
    {
        var cart = await _context.ShoppingCarts
            .Include(c => c.Items)
                .ThenInclude(i => i.Shoes)
            .FirstOrDefaultAsync(c => c.Username == username);

        if (cart == null)
            return new List<CartItem>();

        var result = new List<CartItem>();

        foreach (var item in cart.Items)
        {
            if (item.Shoes == null)
                continue;

            result.Add(new CartItem
            {
                ProductId = item.ProductId,
                ShoesName = item.Shoes.ShoesName,
                ImageUrl = item.Shoes.ImageUrl,
                Price = item.Shoes.Price,
                SalePercentage = item.Shoes.SalePercentage,
                Quantity = item.Quantity
            });
        }

        return result;
    }

    // Đồng bộ giỏ hàng khách từ Session vào DB sau khi đăng nhập.
    private async Task MergeGuestCartAsync(string username)
    {
        var guestCart = GetSessionCart();

        if (!guestCart.Any())
            return;

        var dbCart = await GetOrCreateDbCartAsync(username);

        foreach (var guestItem in guestCart)
        {
            if (guestItem.Quantity <= 0)
                continue;

            var shoes = await _context.Shoes
                .FirstOrDefaultAsync(s =>
                    s.ProductId == guestItem.ProductId);

            if (shoes == null)
                continue;

            var existingItem = dbCart.Items
                .FirstOrDefault(i =>
                    i.ProductId == guestItem.ProductId);

            if (existingItem != null)
            {
                existingItem.Quantity += guestItem.Quantity;
            }
            else
            {
                dbCart.Items.Add(new ShoppingCartItem
                {
                    ProductId = shoes.ProductId,
                    Quantity = guestItem.Quantity
                });
            }
        }

        dbCart.UpdatedAt = DateTime.Now;

        await _context.SaveChangesAsync();

        // Chỉ xóa Session sau khi DB đã lưu thành công.
        HttpContext.Session.Remove("Cart");
    }

    // Hiển thị giỏ hàng.
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var username = HttpContext.Session.GetString("Username");

        List<CartItem> cart;

        if (!string.IsNullOrEmpty(username))
        {
            // Nếu đã đăng nhập: đồng bộ giỏ khách cũ rồi đọc DB.
            await MergeGuestCartAsync(username);
            cart = await GetDbCartAsync(username);
        }
        else
        {
            cart = GetSessionCart();

            // Đồng bộ giá mới nhất từ bảng Shoes.
            var productIds = cart.Select(c => c.ProductId).ToList();

            var shoesList = await _context.Shoes
                .Where(s => productIds.Contains(s.ProductId))
                .ToListAsync();

            foreach (var item in cart.ToList())
            {
                var shoes = shoesList.FirstOrDefault(
                    s => s.ProductId == item.ProductId);

                if (shoes == null)
                {
                    cart.Remove(item);
                    continue;
                }

                item.ShoesName = shoes.ShoesName;
                item.ImageUrl = shoes.ImageUrl;
                item.Price = shoes.Price;
                item.SalePercentage = shoes.SalePercentage;
            }

            SaveSessionCart(cart);
        }

        return View(cart);
    }

    // Thêm sản phẩm vào giỏ hàng.
    [HttpPost]
    public async Task<IActionResult> AddToCart(
        Guid productId,
        int quantity = 1)
    {
        if (quantity <= 0)
            return BadRequest("Quantity must be greater than 0.");

        var shoes = await _context.Shoes.FindAsync(productId);

        if (shoes == null)
            return NotFound();

        var username = HttpContext.Session.GetString("Username");

        if (!string.IsNullOrEmpty(username))
        {
            var cart = await GetOrCreateDbCartAsync(username);

            var existing = cart.Items.FirstOrDefault(
                i => i.ProductId == productId);

            if (existing != null)
            {
                existing.Quantity += quantity;
            }
            else
            {
                cart.Items.Add(new ShoppingCartItem
                {
                    ProductId = shoes.ProductId,
                    Quantity = quantity
                });
            }

            cart.UpdatedAt = DateTime.Now;
            await _context.SaveChangesAsync();
        }
        else
        {
            var cart = GetSessionCart();

            var existing = cart.FirstOrDefault(
                c => c.ProductId == productId);

            if (existing != null)
            {
                existing.Quantity += quantity;
            }
            else
            {
                cart.Add(new CartItem
                {
                    ProductId = shoes.ProductId,
                    ShoesName = shoes.ShoesName,
                    ImageUrl = shoes.ImageUrl,
                    Price = shoes.Price,
                    SalePercentage = shoes.SalePercentage,
                    Quantity = quantity
                });
            }

            SaveSessionCart(cart);
        }

        TempData["CartMessage"] =
            $"Added {shoes.ShoesName} to cart.";

        return RedirectToAction("Index", "Home");
    }

    // Buy Now luôn sử dụng Session riêng.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BuyNow(
        Guid productId,
        int quantity = 1)
    {
        if (quantity <= 0)
            return BadRequest("Quantity must be greater than 0.");

        var shoes = await _context.Shoes
            .FirstOrDefaultAsync(s => s.ProductId == productId);

        if (shoes == null)
            return NotFound();

        int availableStock = await _context.ShoeStocks
            .CountAsync(s =>
                s.ProductId == productId &&
                s.Status == ShoeStock.InventoryStatus.Available);

        if (availableStock < quantity)
        {
            TempData["CartError"] =
                "Not enough stock available.";

            return RedirectToAction("Index", "Home");
        }

        var buyNowCart = new List<CartItem>
        {
            new CartItem
            {
                ProductId = shoes.ProductId,
                ShoesName = shoes.ShoesName,
                ImageUrl = shoes.ImageUrl,
                Price = shoes.Price,
                SalePercentage = shoes.SalePercentage,
                Quantity = quantity
            }
        };

        HttpContext.Session.SetString(
            "BuyNowCart",
            JsonSerializer.Serialize(buyNowCart));

        HttpContext.Session.SetString("CheckoutSource", "BuyNow");

        return RedirectToAction(
            "Index",
            "Checkout",
            new { source = "BuyNow" });
    }

    // Cập nhật số lượng.
    [HttpPost]
    public async Task<IActionResult> UpdateQuantity(
        Guid productId,
        int quantity)
    {
        var username = HttpContext.Session.GetString("Username");

        if (!string.IsNullOrEmpty(username))
        {
            var cart = await _context.ShoppingCarts
                .Include(c => c.Items)
                .FirstOrDefaultAsync(c => c.Username == username);

            var item = cart?.Items.FirstOrDefault(
                i => i.ProductId == productId);

            if (item != null)
            {
                if (quantity <= 0)
                    _context.ShoppingCartItems.Remove(item);
                else
                    item.Quantity = quantity;

                cart!.UpdatedAt = DateTime.Now;
                await _context.SaveChangesAsync();
            }
        }
        else
        {
            var cart = GetSessionCart();

            var item = cart.FirstOrDefault(
                c => c.ProductId == productId);

            if (item != null)
            {
                if (quantity <= 0)
                    cart.Remove(item);
                else
                    item.Quantity = quantity;
            }

            SaveSessionCart(cart);
        }

        return RedirectToAction(nameof(Index));
    }

    // Xóa sản phẩm khỏi giỏ hàng.
    [HttpPost]
    public async Task<IActionResult> Remove(Guid productId)
    {
        var username = HttpContext.Session.GetString("Username");

        if (!string.IsNullOrEmpty(username))
        {
            var cart = await _context.ShoppingCarts
                .Include(c => c.Items)
                .FirstOrDefaultAsync(c => c.Username == username);

            var item = cart?.Items.FirstOrDefault(
                i => i.ProductId == productId);

            if (item != null)
            {
                _context.ShoppingCartItems.Remove(item);
                cart!.UpdatedAt = DateTime.Now;
                await _context.SaveChangesAsync();
            }
        }
        else
        {
            var cart = GetSessionCart();

            cart.RemoveAll(c => c.ProductId == productId);

            SaveSessionCart(cart);
        }

        return RedirectToAction(nameof(Index));
    }

    // Tổng số lượng sản phẩm trong giỏ.
    [HttpGet]
    public async Task<IActionResult> CartCount()
    {
        var username = HttpContext.Session.GetString("Username");

        int count;

        if (!string.IsNullOrEmpty(username))
        {
            count = await _context.ShoppingCartItems
                .Where(i => i.Cart.Username == username)
                .SumAsync(i => (int?)i.Quantity) ?? 0;
        }
        else
        {
            count = GetSessionCart().Sum(c => c.Quantity);
        }

        return Json(count);
    }
}
