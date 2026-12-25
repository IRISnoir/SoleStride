
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoleStride.Models;
using SoleStride.ViewModels;
using Microsoft.AspNetCore.Mvc.Filters;

namespace SoleStride.Controllers
{
    public class VoucherController : Controller
    {
        private readonly SoleStrideDbContext _context;

        public VoucherController(SoleStrideDbContext context)
        {
            _context = context;
        }

        // Check permission using Session
        public override async Task OnActionExecutionAsync(
            ActionExecutingContext context,
            ActionExecutionDelegate next)
        {
            var role = HttpContext.Session.GetString("Role");

            if (role != "Admin" && role != "Staff")
            {
                context.Result = new RedirectToActionResult(
                    "Index",
                    "Home",
                    null
                );

                return;
            }

            await next();
        }

        // GET: Voucher

        public async Task<IActionResult> Index(string? search, string? status)
        {
            var now = DateTime.Now;

            var query = _context.Vouchers.AsQueryable();

            var allVouchers = await _context.Vouchers.ToListAsync();

            ViewBag.TotalVouchers = allVouchers.Count;

            ViewBag.ActiveVouchers = allVouchers.Count(v =>
                v.IsActive &&
                v.StartDate <= now &&
                v.EndDate >= now &&
                v.UsedCount < v.UsageLimit);

            ViewBag.ExpiredVouchers = allVouchers.Count(v =>
                v.EndDate < now);

            ViewBag.ExhaustedVouchers = allVouchers.Count(v =>
                v.UsedCount >= v.UsageLimit);

            if (!string.IsNullOrWhiteSpace(search))
            {
                var keyword = search.Trim();
                query = query.Where(v =>
                    v.Code.Contains(keyword) ||
                    v.Name.Contains(keyword));
            }

            switch (status)
            {
                case "Active":
                    query = query.Where(v =>
                        v.IsActive &&
                        v.StartDate <= now &&
                        v.EndDate >= now &&
                        v.UsedCount < v.UsageLimit);
                    break;

                case "Inactive":
                    query = query.Where(v => !v.IsActive);
                    break;

                case "Expired":
                    query = query.Where(v => v.EndDate < now);
                    break;

                case "Upcoming":
                    query = query.Where(v =>
                        v.IsActive && v.StartDate > now);
                    break;

                case "Exhausted":
                    query = query.Where(v =>
                        v.UsedCount >= v.UsageLimit);
                    break;
            }

            var vouchers = await query
                .OrderByDescending(v => v.CreatedAt)
                .ToListAsync();

            ViewBag.Search = search;
            ViewBag.Status = status;

            return View(vouchers);
        }


        // GET: Voucher/Create
        [HttpGet]
        public IActionResult Create()
        {
            return View(new VoucherViewModel
            {
                StartDate = DateTime.Now,
                EndDate = DateTime.Now.AddDays(7),
                UsageLimit = 100,
                IsActive = true
            });
        }

        // POST: Voucher/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(VoucherViewModel model)
        {
            ValidateVoucher(model);

            // Kiểm tra Code trước khi gọi Trim()
            if (string.IsNullOrWhiteSpace(model.Code))
            {
                ModelState.AddModelError(
                    nameof(model.Code),
                    "Vui lòng nhập mã Voucher.");
            }

            // Kiểm tra dữ liệu trước khi xử lý tiếp
            if (!ModelState.IsValid)
                return View(model);

            var normalizedCode = model.Code.Trim().ToUpperInvariant();

            if (await _context.Vouchers.AnyAsync(
                v => v.Code == normalizedCode))
            {
                ModelState.AddModelError(
                    nameof(model.Code),
                    "Mã Voucher đã tồn tại.");

                return View(model);
            }

            var voucher = new Voucher
            {
                Code = normalizedCode,
                Name = model.Name.Trim(),
                Description = model.Description?.Trim(),
                DiscountType = model.DiscountType,
                DiscountValue = model.DiscountValue,
                MinOrderAmount = model.MinOrderAmount,
                MaxDiscountAmount = model.MaxDiscountAmount,
                StartDate = model.StartDate,
                EndDate = model.EndDate,
                UsageLimit = model.UsageLimit,
                UsedCount = 0,
                IsActive = model.IsActive
            };

            _context.Vouchers.Add(voucher);
            await _context.SaveChangesAsync();

            TempData["Success"] = "Tạo Voucher thành công!";

            return RedirectToAction(nameof(Index));
        }

        // GET: Voucher/Edit/5
        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var voucher = await _context.Vouchers.FindAsync(id);

            if (voucher == null)
                return NotFound();

            var model = new VoucherViewModel
            {
                VoucherId = voucher.VoucherId,
                Code = voucher.Code,
                Name = voucher.Name,
                Description = voucher.Description,
                DiscountType = voucher.DiscountType,
                DiscountValue = voucher.DiscountValue,
                MinOrderAmount = voucher.MinOrderAmount,
                MaxDiscountAmount = voucher.MaxDiscountAmount,
                StartDate = voucher.StartDate,
                EndDate = voucher.EndDate,
                UsageLimit = voucher.UsageLimit,
                IsActive = voucher.IsActive
            };

            ViewBag.UsedCount = voucher.UsedCount;
            return View(model);
        }

        // POST: Voucher/Edit
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(
            int id, VoucherViewModel model)
        {
            if (id != model.VoucherId)
                return BadRequest();

            ValidateVoucher(model);

            // Kiểm tra mã Voucher trước khi gọi Trim()
            if (string.IsNullOrWhiteSpace(model.Code))
            {
                ModelState.AddModelError(
                    nameof(model.Code),
                    "Vui lòng nhập mã Voucher.");
            }

            // Kiểm tra dữ liệu hợp lệ
            if (!ModelState.IsValid)
                return View(model);

            var voucher = await _context.Vouchers.FindAsync(id);

            if (voucher == null)
                return NotFound();

            var normalizedCode = model.Code.Trim().ToUpperInvariant();

            // Kiểm tra mã Voucher có bị trùng với Voucher khác không
            if (await _context.Vouchers.AnyAsync(
                v => v.Code == normalizedCode &&
                     v.VoucherId != id))
            {
                ModelState.AddModelError(
                    nameof(model.Code),
                    "Mã Voucher đã tồn tại.");

                return View(model);
            }

            // Không cho giảm tổng lượt sử dụng thấp hơn số lượt đã dùng
            if (model.UsageLimit < voucher.UsedCount)
            {
                ModelState.AddModelError(
                    nameof(model.UsageLimit),
                    "Số lượng không được nhỏ hơn số lượt đã sử dụng.");

                return View(model);
            }

            // Cập nhật thông tin Voucher
            voucher.Code = normalizedCode;
            voucher.Name = model.Name.Trim();
            voucher.Description = model.Description?.Trim();
            voucher.DiscountType = model.DiscountType;
            voucher.DiscountValue = model.DiscountValue;
            voucher.MinOrderAmount = model.MinOrderAmount;
            voucher.MaxDiscountAmount = model.MaxDiscountAmount;
            voucher.StartDate = model.StartDate;
            voucher.EndDate = model.EndDate;
            voucher.UsageLimit = model.UsageLimit;
            voucher.IsActive = model.IsActive;

            await _context.SaveChangesAsync();

            TempData["Success"] = "Cập nhật Voucher thành công!";

            return RedirectToAction(nameof(Index));
        }

        // POST: Voucher/Delete/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var voucher = await _context.Vouchers
                .Include(v => v.VoucherUsages)
                .FirstOrDefaultAsync(v => v.VoucherId == id);

            if (voucher == null)
                return NotFound();

            if (voucher.VoucherUsages.Any())
            {
                TempData["Error"] =
                    "Voucher đã có lịch sử sử dụng, không thể xóa.";
                return RedirectToAction(nameof(Index));
            }

            _context.Vouchers.Remove(voucher);
            await _context.SaveChangesAsync();

            TempData["Success"] = "Xóa Voucher thành công!";

            return RedirectToAction(nameof(Index));
        }

        // POST: Voucher/ToggleStatus/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleStatus(int id)
        {
            var voucher = await _context.Vouchers.FindAsync(id);

            if (voucher == null)
                return NotFound();

            voucher.IsActive = !voucher.IsActive;

            await _context.SaveChangesAsync();

            TempData["Success"] = voucher.IsActive
                ? "Đã bật Voucher."
                : "Đã tắt Voucher.";

            return RedirectToAction(nameof(Index));
        }

        private void ValidateVoucher(VoucherViewModel model)
        {
            if (model.EndDate <= model.StartDate)
            {
                ModelState.AddModelError(
                    nameof(model.EndDate),
                    "Ngày kết thúc phải sau ngày bắt đầu.");
            }

            if (model.DiscountType == VoucherDiscountType.Percentage &&
                model.DiscountValue > 100)
            {
                ModelState.AddModelError(
                    nameof(model.DiscountValue),
                    "Mức giảm phần trăm không được vượt quá 100%.");
            }

            if (model.DiscountType == VoucherDiscountType.FixedAmount &&
                model.MaxDiscountAmount.HasValue)
            {
                ModelState.AddModelError(
                    nameof(model.MaxDiscountAmount),
                    "Không cần thiết lập giảm tối đa cho giảm tiền cố định.");
            }

            if (model.DiscountType == VoucherDiscountType.Percentage &&
                model.MaxDiscountAmount.HasValue &&
                model.MaxDiscountAmount.Value <= 0)
            {
                ModelState.AddModelError(
                    nameof(model.MaxDiscountAmount),
                    "Mức giảm tối đa phải lớn hơn 0.");
            }
        }
    }
}
