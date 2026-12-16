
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

    // Lấy giỏ hàng từ Session
    private List<CartItem> GetCart()
    {
        var data = HttpContext.Session.GetString("Cart");

        return data == null
            ? new List<CartItem>()
            : JsonSerializer.Deserialize<List<CartItem>>(data)
                ?? new List<CartItem>();
    }

    // Lưu giỏ hàng vào Session
    private void SaveCart(List<CartItem> cart)
    {
        HttpContext.Session.SetString(
            "Cart",
            JsonSerializer.Serialize(cart)
        );
    }

    // Đồng bộ thông tin và giá sản phẩm từ database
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

        // Cập nhật thông tin sản phẩm trong Session
        foreach (var item in cart.ToList())
        {
            if (!shoesDictionary.TryGetValue(
                item.ProductId, out var shoes))
            {
                // Xóa sản phẩm không còn trong database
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

    // Hiển thị giỏ hàng
    public async Task<IActionResult> Index()
    {
        var cart = await GetCartWithCurrentPricesAsync();

        return View(cart);
    }

    // Thêm sản phẩm vào giỏ hàng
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

        var cart = GetCart();

        var existing = cart.FirstOrDefault(
            c => c.ProductId == productId
        );

        if (existing != null)
        {
            existing.Quantity += quantity;

            // Đồng bộ lại thông tin và giá mới nhất
            existing.ShoesName = shoes.ShoesName;
            existing.ImageUrl = shoes.ImageUrl;
            existing.Price = shoes.Price;
            existing.SalePercentage = shoes.SalePercentage;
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

        SaveCart(cart);

        TempData["CartMessage"] =
            $"Added {shoes.ShoesName} to cart.";

        return RedirectToAction("Index", "Home");
    }


    // Mua ngay: bỏ qua trang giỏ hàng và chuyển thẳng đến Checkout
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BuyNow(
        Guid productId,
        int quantity = 1)
    {
        if (quantity <= 0)
            return BadRequest("Quantity must be greater than 0.");

        // Kiểm tra sản phẩm.
        var shoes = await _context.Shoes
            .FirstOrDefaultAsync(s => s.ProductId == productId);

        if (shoes == null)
            return NotFound();

        // Kiểm tra tồn kho khả dụng.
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

        // Tạo giỏ hàng riêng cho Buy Now.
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

        // Lưu sản phẩm vào Session.
        SaveCart(buyNowCart);

        // Chuyển thẳng đến trang Checkout.
        return RedirectToAction("Index", "Checkout");
    }



    // Cập nhật số lượng
    [HttpPost]
    public IActionResult UpdateQuantity(
        Guid productId,
        int quantity)
    {
        var cart = GetCart();

        var item = cart.FirstOrDefault(
            c => c.ProductId == productId
        );

        if (item != null)
        {
            if (quantity <= 0)
                cart.Remove(item);
            else
                item.Quantity = quantity;
        }

        SaveCart(cart);

        return RedirectToAction(nameof(Index));
    }

    // Xóa sản phẩm khỏi giỏ hàng
    [HttpPost]
    public IActionResult Remove(Guid productId)
    {
        var cart = GetCart();

        cart.RemoveAll(c => c.ProductId == productId);

        SaveCart(cart);

        return RedirectToAction(nameof(Index));
    }

    // Lấy tổng số lượng sản phẩm trong giỏ
    public IActionResult CartCount()
    {
        var cart = GetCart();

        return Json(cart.Sum(c => c.Quantity));
    }
}
