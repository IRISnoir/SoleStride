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

            var productIds = shoes.Select(s => s.ProductId).ToList();

            // 1. Đếm tồn kho thực tế từ ShoeStocks.
            var stockCounts = await _context.ShoeStocks
                .Where(s => productIds.Contains(s.ProductId))
                .GroupBy(s => s.ProductId)
                .Select(g => new
                {
                    ProductId = g.Key,
                    QuantityAvailable = g.Count(s =>
                        s.Status == ShoeStock.InventoryStatus.Available)
                })
                .ToDictionaryAsync(x => x.ProductId);

            // 2. Tính số lượng bán từ OrderDetails,
            // chỉ lấy đơn hàng không bị hủy.
            var soldCounts = await _context.Orders
                .Where(o => o.Status != "Cancelled")
                .SelectMany(o => o.OrderDetails)
                .Where(d => productIds.Contains(d.ProductId))
                .GroupBy(d => d.ProductId)
                .Select(g => new
                {
                    ProductId = g.Key,
                    QuantitySold = g.Sum(d => d.Quantity)
                })
                .ToDictionaryAsync(x => x.ProductId);

            // 3. Ghép dữ liệu vào HomeProductViewModel.
            var homeProducts = shoes.Select(shoe =>
            {
                stockCounts.TryGetValue(shoe.ProductId, out var stock);
                soldCounts.TryGetValue(shoe.ProductId, out var sold);

                return new HomeProductViewModel
                {
                    Shoes = shoe,
                    QuantityAvailable = stock?.QuantityAvailable ?? 0,
                    QuantitySold = sold?.QuantitySold ?? 0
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
                "newest" => query.OrderByDescending(s => s.CreatedAt),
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

            // ==========================================
            // NEW ARRIVALS: 5 sản phẩm mới nhất
            // ==========================================
            var newArrivalShoes = await _context.Shoes
                .Include(s => s.Category)
                .OrderByDescending(s => s.CreatedAt)
                .Take(5)
                .ToListAsync();

            ViewBag.NewArrivals =
                await BuildHomeProductsAsync(newArrivalShoes);


            // ==========================================
            // TOP RATED: 3 sản phẩm được đánh giá cao nhất
            // Chỉ tính những review đang hiển thị
            // ==========================================
            var topRatedStats = await _context.ProductReviews
                .Where(r => r.IsVisible)
                .GroupBy(r => r.ProductId)
                .Select(g => new
                {
                    ProductId = g.Key,
                    AverageRating = g.Average(r => (double)r.Rating),
                    ReviewCount = g.Count()
                })
                .OrderByDescending(x => x.AverageRating)
                .ThenByDescending(x => x.ReviewCount)
                .Take(3)
                .ToListAsync();

            var topRatedIds = topRatedStats
                .Select(x => x.ProductId)
                .ToList();

            var topRatedShoes = await _context.Shoes
                .Include(s => s.Category)
                .Where(s => topRatedIds.Contains(s.ProductId))
                .ToListAsync();

            var topRatedProducts = await BuildHomeProductsAsync(topRatedShoes);

            foreach (var product in topRatedProducts)
            {
                var rating = topRatedStats.First(
                    x => x.ProductId == product.Shoes.ProductId);

                product.AverageRating = rating.AverageRating;
                product.ReviewCount = rating.ReviewCount;
            }

            // Sắp xếp lại theo thứ tự điểm đánh giá
            topRatedProducts = topRatedStats
                .Select(x => topRatedProducts.First(
                    p => p.Shoes.ProductId == x.ProductId))
                .ToList();

            ViewBag.TopRated = topRatedProducts;



            // ==========================================
            // BEST SELLERS: 3 sản phẩm bán chạy nhất
            // Tính toàn thời gian từ OrderDetails
            // Loại trừ đơn hàng đã hủy
            // ==========================================
            var bestSellerStats = await (
                from detail in _context.OrderDetails
                join order in _context.Orders
                    on detail.OrderId equals order.OrderId
                where order.Status != "Cancelled"
                group detail by detail.ProductId into g
                select new
                {
                    ProductId = g.Key,
                    QuantitySold = g.Sum(d => d.Quantity)
                })
                .OrderByDescending(x => x.QuantitySold)
                .ThenBy(x => x.ProductId)
                .Take(3)
                .ToListAsync();

            var bestSellerIds = bestSellerStats
                .Select(x => x.ProductId)
                .ToList();

            var bestSellerShoes = await _context.Shoes
                .Include(s => s.Category)
                .Where(s => bestSellerIds.Contains(s.ProductId))
                .ToListAsync();

            var bestSellerProducts = await BuildHomeProductsAsync(bestSellerShoes);

            // Sắp xếp lại theo số lượng bán từ OrderDetails
            // Đồng thời ghi đè QuantitySold để hiển thị đúng số liệu
            bestSellerProducts = bestSellerStats
                .Select(x =>
                {
                    var product = bestSellerProducts.First(
                        p => p.Shoes.ProductId == x.ProductId);

                    product.QuantitySold = x.QuantitySold;

                    return product;
                })
                .ToList();

            ViewBag.BestSellers = bestSellerProducts;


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
