
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoleStride.Helpers;
using SoleStride.Models;

namespace SoleStride.ViewComponents
{
    public class CategoryMenuViewComponent : ViewComponent
    {
        private readonly SoleStrideDbContext _context;

        public CategoryMenuViewComponent(SoleStrideDbContext context)
        {
            _context = context;
        }

        public async Task<IViewComponentResult> InvokeAsync()
        {
            var categories = await _context.Category
                .OrderBy(c => c.CategoryName)
                .ToListAsync();

            var hasChanges = false;
            foreach (var category in categories)
            {
                if (!string.IsNullOrWhiteSpace(category.Slug))
                    continue;

                var baseSlug = SlugHelper.ToSlug(category.CategoryName);
                if (string.IsNullOrWhiteSpace(baseSlug))
                    baseSlug = "danh-muc";

                var slug = baseSlug;
                var suffix = 2;
                while (await _context.Category.AnyAsync(c =>
                    c.Slug == slug && c.CategoryId != category.CategoryId))
                {
                    slug = $"{baseSlug}-{suffix++}";
                }

                category.Slug = slug;
                hasChanges = true;
            }

            if (hasChanges)
                await _context.SaveChangesAsync();

            return View(categories);
        }
    }
}
