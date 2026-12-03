using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoleStride.Models;
using System.Diagnostics;

namespace SoleStride.Controllers
{
    public class HomeController : Controller
    {
        private readonly SoleStrideDbContext _context;

        public HomeController(SoleStrideDbContext context)
        {
            _context = context;
        }


        private async Task<List<HomeProductViewModel>> BuildHomeProductsAsync(
            List<Shoes> shoes)
        {
            if (shoes.Count == 0)
                return new List<HomeProductViewModel>();

            // Lấy ID của tất cả sản phẩm
            var productIds = shoes.Select(s => s.ProductId).ToList();

            // Thống kê tồn kho của tất cả sản phẩm trong một truy vấn
            var stockCounts = await _context.ShoeStocks
                .Where(s => productIds.Contains(s.ProductId))
                .GroupBy(s => s.ProductId)
                .Select(g => new
                {
                    ProductId = g.Key,

                    QuantityAvailable = g.Count(s =>
                        s.Status == ShoeStock.InventoryStatus.Available),

                    QuantitySold = g.Count(s =>
                        s.Status == ShoeStock.InventoryStatus.Sold)
                })
                .ToDictionaryAsync(x => x.ProductId);

            // Ghép dữ liệu tồn kho với sản phẩm
            var homeProducts = shoes.Select(shoe =>
            {
                stockCounts.TryGetValue(shoe.ProductId, out var stock);

                return new HomeProductViewModel
                {
                    Shoes = shoe,
                    QuantityAvailable = stock?.QuantityAvailable ?? 0,
                    QuantitySold = stock?.QuantitySold ?? 0
                };
            }).ToList();

            return homeProducts;
        }


        public async Task<IActionResult> Index(
            string? categoryId,
            string? gender,
            int? minSize,
            int? maxSize,
            string? color,
            decimal? minPrice,
            decimal? maxPrice,
            bool? onSale,
            string? sortBy)
        {
            var query = _context.Shoes
                .Include(s => s.Category)
                .AsQueryable();

            if (!string.IsNullOrEmpty(categoryId))
                query = query.Where(s => s.CategoryId == categoryId);

            if (!string.IsNullOrEmpty(gender))
                query = query.Where(s => s.ShoesGender.ToString() == gender);

            if (minSize.HasValue)
                query = query.Where(s => s.ShoesSize >= minSize.Value);

            if (maxSize.HasValue)
                query = query.Where(s => s.ShoesSize <= maxSize.Value);

            if (!string.IsNullOrEmpty(color))
                query = query.Where(s => s.ShoesColor.Contains(color));

            if (minPrice.HasValue)
                query = query.Where(s => s.Price >= minPrice.Value);

            if (maxPrice.HasValue)
                query = query.Where(s => s.Price <= maxPrice.Value);

            if (onSale == true)
                query = query.Where(s => s.SalePercentage.HasValue && s.SalePercentage > 0);

            query = sortBy switch
            {
                "price_asc" => query.OrderBy(s => s.Price),
                "price_desc" => query.OrderByDescending(s => s.Price),
                "name_desc" => query.OrderByDescending(s => s.ShoesName),
                "newest" => query.OrderByDescending(s => s.ProductId),
                _ => query.OrderBy(s => s.ShoesName)
            };

            var shoes = await query.ToListAsync();
            var categories = await _context.Category.OrderBy(c => c.CategoryName).ToListAsync();

            ViewBag.Categories = categories;
            ViewBag.SelectedCategoryId = categoryId;
            ViewBag.SelectedGender = gender;
            ViewBag.MinSize = minSize;
            ViewBag.MaxSize = maxSize;
            ViewBag.SelectedColor = color;
            ViewBag.MinPrice = minPrice;
            ViewBag.MaxPrice = maxPrice;
            ViewBag.OnSale = onSale;
            ViewBag.SortBy = sortBy;

            // Create view models with stock data for each shoe           
            var homeProducts = await BuildHomeProductsAsync(shoes);

            var currentRole = HttpContext.Session.GetString("Role");
            if (currentRole == "Admin" || currentRole == "Staff")
            {
                var productsWithNewReviews = await _context.ProductReviews
                    .Where(r => string.IsNullOrEmpty(r.ShopReply) || r.CreatedAt >= DateTime.Now.AddDays(-2))
                    .Select(r => r.ProductId)
                    .Distinct()
                    .ToListAsync();

                ViewBag.ProductsWithNewReviews = new HashSet<Guid>(productsWithNewReviews);
            }

            return View(homeProducts);
        }

        public IActionResult Privacy()
        {
            return View();
        }

        [HttpGet]
        public async Task<IActionResult> Search(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return RedirectToAction("Index");
            }

            var shoes = await _context.Shoes
                .Include(s => s.Category)
                .Where(s => s.ShoesName.Contains(query)
                    || (s.Description != null && s.Description.Contains(query))
                    || (s.Category != null && s.Category.CategoryName.Contains(query))
                    || s.ShoesColor.Contains(query)
                    || s.Material.Contains(query))
                .OrderBy(s => s.ShoesName)
                .ToListAsync();
           
            var homeProducts = await BuildHomeProductsAsync(shoes);

            ViewBag.Query = query;
            return View(homeProducts);
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}
