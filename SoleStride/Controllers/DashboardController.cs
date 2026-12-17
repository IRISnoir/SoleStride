using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SoleStride.Models;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using System.Text;

namespace SoleStride.Controllers
{
    public class DashboardController : Controller
    {
        private readonly SoleStrideDbContext _context;

        public DashboardController(SoleStrideDbContext context)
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

        public async Task<IActionResult> Index(string? month)
        {
            if (!IsAdmin() && !IsStaff())
            {
                return RedirectToAction("Login", "Account",
                    new { returnUrl = Request.Path + Request.QueryString });
            }

            var model = await BuildDashboardModelAsync(month);

            return View(model);
        }

        private async Task<DashboardViewModel> BuildDashboardModelAsync(string? month)
        {
            var orders = await _context.Orders
                .Include(o => o.OrderDetails)
                .ThenInclude(d => d.Product)
                .ThenInclude(p => p.Category)
                .ToListAsync();

            if (!string.IsNullOrWhiteSpace(month) &&
                DateTime.TryParse(month + "-01", out var monthStart))
            {
                var monthEnd = monthStart.AddMonths(1);

                orders = orders
                    .Where(o => o.OrderDate >= monthStart &&
                                o.OrderDate < monthEnd)
                    .ToList();
            }

            var shoes = await _context.Shoes
                .Include(s => s.Category)
                .ToListAsync();

            var stock = await _context.ShoeStocks.ToListAsync();

            var successfulOrders = orders
                .Where(o => o.Status != "Cancelled")
                .ToList();

            var cancelledOrderIds = orders
                .Where(o => o.Status == "Cancelled")
                .Select(o => o.OrderId)
                .ToHashSet();

            var saleDetails = orders
                .SelectMany(o => o.OrderDetails)
                .Where(d => !cancelledOrderIds.Contains(d.OrderId))
                .ToList();

            var model = new DashboardViewModel
            {
                TotalProducts = shoes.Count,
                TotalOrders = orders.Count,
                TotalRevenue = successfulOrders.Sum(o => o.TotalAmount),
                TotalUsers = await _context.Users.CountAsync(),

                PendingOrders = orders.Count(o => o.Status == "Pending"),
                ProcessingOrders = orders.Count(o => o.Status == "Processing"),
                ShippedOrders = orders.Count(o => o.Status == "Shipped"),
                DeliveredOrders = orders.Count(o => o.Status == "Delivered"),
                CancelledOrders = orders.Count(o => o.Status == "Cancelled"),

                StockAvailable = stock.Count(s =>
                    s.Status == ShoeStock.InventoryStatus.Available),

                StockSold = stock.Count(s =>
                    s.Status == ShoeStock.InventoryStatus.Sold),

                StockDamaged = stock.Count(s =>
                    s.Status == ShoeStock.InventoryStatus.Damaged),

                RecentOrders = orders
                    .OrderByDescending(o => o.OrderDate)
                    .Take(10)
                    .ToList(),

                BestSellers = shoes
                    .Select(s => new BestSellerItem
                    {
                        ProductId = s.ProductId,
                        ShoesName = s.ShoesName,
                        Slug = s.Slug,
                        CategoryName = s.Category?.CategoryName ?? "-",
                        Price = s.Price,
                        TotalSold = saleDetails
                            .Where(d => d.ProductId == s.ProductId)
                            .Sum(d => d.Quantity)
                    })
                    .Where(b => b.TotalSold > 0)
                    .OrderByDescending(b => b.TotalSold)
                    .Take(10)
                    .ToList(),

                SalesByCategory = shoes
                    .GroupBy(s => s.Category?.CategoryName ?? "Unknown")
                    .Select(g => new CategorySaleItem
                    {
                        CategoryName = g.Key,
                        Revenue = g.Sum(s =>
                            saleDetails
                                .Where(d => d.ProductId == s.ProductId)
                                .Sum(d => d.Quantity * d.Price))
                    })
                    .Where(c => c.Revenue > 0)
                    .OrderByDescending(c => c.Revenue)
                    .ToList(),

                LowStockProducts = shoes
                    .Where(s => stock.Count(x =>
                        x.ProductId == s.ProductId &&
                        x.Status == ShoeStock.InventoryStatus.Available) <= 3)
                    .OrderBy(s => stock.Count(x =>
                        x.ProductId == s.ProductId &&
                        x.Status == ShoeStock.InventoryStatus.Available))
                    .ToList(),

                AvailableCounts = shoes.ToDictionary(
                    s => s.ProductId,
                    s => stock.Count(x =>
                        x.ProductId == s.ProductId &&
                        x.Status == ShoeStock.InventoryStatus.Available)),

                SelectedMonth = month
            };

            // Revenue chart
            var timeseriesOrders = orders
                .Where(o => o.Status != "Cancelled")
                .OrderBy(o => o.OrderDate)
                .ToList();

            var labels = new List<string>();
            var values = new List<decimal>();

            if (!string.IsNullOrWhiteSpace(month) &&
                DateTime.TryParse(month + "-01", out var mStart))
            {
                var start = mStart.Date;
                var end = mStart.AddMonths(1).Date;

                for (var d = start; d < end; d = d.AddDays(1))
                {
                    labels.Add(d.ToString("MMM d"));

                    values.Add(timeseriesOrders
                        .Where(o => o.OrderDate.Date == d)
                        .Sum(o => o.TotalAmount));
                }
            }
            else
            {
                var start = DateTime.UtcNow.Date.AddDays(-29);

                for (var d = start; d <= DateTime.UtcNow.Date; d = d.AddDays(1))
                {
                    labels.Add(d.ToString("MMM d"));

                    values.Add(timeseriesOrders
                        .Where(o => o.OrderDate.Date == d)
                        .Sum(o => o.TotalAmount));
                }
            }

            model.RevenueLabels = labels;
            model.RevenueValues = values;

            return model;
        }

        [HttpGet]
        public async Task<IActionResult> ExportExcel(string? month)
        {
            if (!IsAdmin() && !IsStaff())
                return Forbid();

            var model = await BuildDashboardModelAsync(month);

            using var workbook = new XLWorkbook();

            var ws = workbook.Worksheets.Add("Dashboard Report");

            int row = 1;

            ws.Cell(row, 1).Value = "SOLESTRIDE - DASHBOARD REPORT";
            ws.Range(row, 1, row, 3).Merge();
            ws.Cell(row, 1).Style.Font.Bold = true;
            ws.Cell(row, 1).Style.Font.FontSize = 16;
            row += 2;

            ws.Cell(row, 1).Value = "Report Period";
            ws.Cell(row, 2).Value = model.SelectedMonth ?? "Last 30 Days";
            row += 2;

            void AddSection(string title)
            {
                ws.Cell(row, 1).Value = title;
                ws.Range(row, 1, row, 3).Merge();
                ws.Cell(row, 1).Style.Font.Bold = true;
                ws.Cell(row, 1).Style.Fill.BackgroundColor =
                    XLColor.LightBlue;
                row++;
            }

            void AddHeader(params string[] headers)
            {
                for (int i = 0; i < headers.Length; i++)
                {
                    ws.Cell(row, i + 1).Value = headers[i];
                    ws.Cell(row, i + 1).Style.Font.Bold = true;
                }

                row++;
            }

            // Overview
            AddSection("OVERVIEW");
            AddHeader("Metric", "Value");

            ws.Cell(row, 1).Value = "Total Products";
            ws.Cell(row++, 2).Value = model.TotalProducts;

            ws.Cell(row, 1).Value = "Total Orders";
            ws.Cell(row++, 2).Value = model.TotalOrders;

            ws.Cell(row, 1).Value = "Total Revenue";
            ws.Cell(row++, 2).Value = model.TotalRevenue;

            ws.Cell(row, 1).Value = "Total Users";
            ws.Cell(row++, 2).Value = model.TotalUsers;

            row++;

            // Order Status
            AddSection("ORDER STATUS");
            AddHeader("Status", "Quantity");

            ws.Cell(row, 1).Value = "Pending";
            ws.Cell(row++, 2).Value = model.PendingOrders;

            ws.Cell(row, 1).Value = "Processing";
            ws.Cell(row++, 2).Value = model.ProcessingOrders;

            ws.Cell(row, 1).Value = "Shipped";
            ws.Cell(row++, 2).Value = model.ShippedOrders;

            ws.Cell(row, 1).Value = "Delivered";
            ws.Cell(row++, 2).Value = model.DeliveredOrders;

            ws.Cell(row, 1).Value = "Cancelled";
            ws.Cell(row++, 2).Value = model.CancelledOrders;

            row++;

            // Inventory
            AddSection("INVENTORY");
            AddHeader("Stock Status", "Quantity");

            ws.Cell(row, 1).Value = "Available";
            ws.Cell(row++, 2).Value = model.StockAvailable;

            ws.Cell(row, 1).Value = "Sold";
            ws.Cell(row++, 2).Value = model.StockSold;

            ws.Cell(row, 1).Value = "Damaged";
            ws.Cell(row++, 2).Value = model.StockDamaged;

            row++;

            // Best Sellers
            AddSection("TOP 10 BEST SELLING SHOES");
            AddHeader("Product", "Category", "Quantity Sold");

            foreach (var item in model.BestSellers)
            {
                ws.Cell(row, 1).Value = item.ShoesName;
                ws.Cell(row, 2).Value = item.CategoryName;
                ws.Cell(row, 3).Value = item.TotalSold;
                row++;
            }

            row++;

            // Sales by Category
            AddSection("REVENUE BY CATEGORY");
            AddHeader("Category", "Revenue");

            foreach (var item in model.SalesByCategory)
            {
                ws.Cell(row, 1).Value = item.CategoryName;
                ws.Cell(row, 2).Value = item.Revenue;
                row++;
            }

            row++;

            // Recent Orders
            AddSection("RECENT ORDERS");
            AddHeader("Order ID", "Order Date", "Status", "Total Amount");

            foreach (var order in model.RecentOrders)
            {
                ws.Cell(row, 1).Value = order.OrderId.ToString();
                ws.Cell(row, 2).Value = order.OrderDate;
                ws.Cell(row, 3).Value = order.Status;
                ws.Cell(row, 4).Value = order.TotalAmount;
                row++;
            }

            ws.Columns().AdjustToContents();

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);

            var fileName = $"SoleStride_Report_{month ?? "All"}.xlsx";

            return File(
                stream.ToArray(),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                fileName);
        }

        [HttpGet]
        public async Task<IActionResult> ExportCsv(string? month)
        {
            if (!IsAdmin() && !IsStaff())
                return Forbid();

            var model = await BuildDashboardModelAsync(month);

            var sb = new StringBuilder();

            void AddRow(params object?[] values)
            {
                sb.AppendLine(string.Join(",",
                    values.Select(v =>
                    {
                        var value = v?.ToString() ?? "";
                        return "\"" + value.Replace("\"", "\"\"") + "\"";
                    })));
            }

            AddRow("SOLESTRIDE DASHBOARD REPORT");
            AddRow("Report Period", model.SelectedMonth ?? "Last 30 Days");
            AddRow();

            AddRow("OVERVIEW");
            AddRow("Metric", "Value");
            AddRow("Total Products", model.TotalProducts);
            AddRow("Total Orders", model.TotalOrders);
            AddRow("Total Revenue", model.TotalRevenue);
            AddRow("Total Users", model.TotalUsers);
            AddRow();

            AddRow("ORDER STATUS");
            AddRow("Status", "Quantity");
            AddRow("Pending", model.PendingOrders);
            AddRow("Processing", model.ProcessingOrders);
            AddRow("Shipped", model.ShippedOrders);
            AddRow("Delivered", model.DeliveredOrders);
            AddRow("Cancelled", model.CancelledOrders);
            AddRow();

            AddRow("INVENTORY");
            AddRow("Status", "Quantity");
            AddRow("Available", model.StockAvailable);
            AddRow("Sold", model.StockSold);
            AddRow("Damaged", model.StockDamaged);
            AddRow();

            AddRow("BEST SELLING SHOES");
            AddRow("Product", "Category", "Quantity Sold");

            foreach (var item in model.BestSellers)
            {
                AddRow(item.ShoesName, item.CategoryName, item.TotalSold);
            }

            AddRow();

            AddRow("REVENUE BY CATEGORY");
            AddRow("Category", "Revenue");

            foreach (var item in model.SalesByCategory)
            {
                AddRow(item.CategoryName, item.Revenue);
            }

            AddRow();

            AddRow("RECENT ORDERS");
            AddRow("Order ID", "Order Date", "Status", "Total Amount");

            foreach (var order in model.RecentOrders)
            {
                AddRow(
                    order.OrderId,
                    order.OrderDate.ToString("yyyy-MM-dd HH:mm:ss"),
                    order.Status,
                    order.TotalAmount);
            }

            // UTF-8 BOM giúp Excel đọc tiếng Việt tốt hơn
            var csvBytes = Encoding.UTF8.GetPreamble()
                .Concat(Encoding.UTF8.GetBytes(sb.ToString()))
                .ToArray();

            return File(
                csvBytes,
                "text/csv; charset=utf-8",
                $"SoleStride_Report_{month ?? "All"}.csv");
        }


        [HttpGet]
        public async Task<IActionResult> ExportPdf(string? month)
        {
            if (!IsAdmin() && !IsStaff())
                return Forbid();

            var model = await BuildDashboardModelAsync(month);

            QuestPDF.Settings.License = LicenseType.Community;

            var reportPeriod = string.IsNullOrWhiteSpace(model.SelectedMonth)
                ? "Last 30 Days"
                : model.SelectedMonth;

            var totalCategoryRevenue = model.SalesByCategory.Sum(x => x.Revenue);

            // Style cho các ô trong bảng
            static IContainer CellStyle(IContainer container)
            {
                return container
                    .BorderBottom(1)
                    .BorderColor("#E5E7EB")
                    .PaddingVertical(7)
                    .PaddingHorizontal(6);
            }

            static IContainer HeaderStyle(IContainer container)
            {
                return container
                    .Background("#1E3A5F")
                    .PaddingVertical(9)
                    .PaddingHorizontal(6);
            }

            // KPI Card
            void AddKpiCard(
                RowDescriptor row,
                string label,
                string value,
                string color)
            {
                row.RelativeItem().Border(1)
                    .BorderColor("#E5E7EB")
                    .Background("#F8FAFC")
                    .Padding(12)
                    .Column(col =>
                    {
                        col.Item().Text(label)
                            .FontSize(8)
                            .Bold()
                            .FontColor("#64748B");

                        col.Item().PaddingTop(5).Text(value)
                            .FontSize(18)
                            .Bold()
                            .FontColor(color);
                    });
            }

            var pdf = Document.Create(document =>
            {
                document.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.MarginHorizontal(32);
                    page.MarginVertical(28);

                    page.DefaultTextStyle(style =>
                        style.FontFamily("Lato").FontSize(9)
                            .FontColor("#334155"));

                    // HEADER
                    page.Header().Column(header =>
                    {
                        header.Item().Row(row =>
                        {
                            row.RelativeItem().Text("SOLESTRIDE")
                                .FontSize(17)
                                .Bold()
                                .FontColor("#1E3A5F");

                            row.ConstantItem(130)
                                .AlignRight()
                                .Text("BUSINESS REPORT")
                                .FontSize(9)
                                .Bold()
                                .FontColor("#64748B");
                        });

                        header.Item().PaddingTop(5)
                            .LineHorizontal(1)
                            .LineColor("#CBD5E1");
                    });

                    // CONTENT
                    page.Content().PaddingTop(18).Column(content =>
                    {
                        content.Spacing(13);

                        // Report title
                        content.Item().Column(col =>
                        {
                            col.Item().Text("Dashboard Statistical Report")
                                .FontSize(21)
                                .Bold()
                                .FontColor("#0F172A");

                            col.Item().PaddingTop(4).Row(row =>
                            {
                                row.RelativeItem().Text(
                                    $"Reporting Period: {reportPeriod}")
                                    .FontSize(9)
                                    .FontColor("#64748B");

                                row.RelativeItem().AlignRight().Text(
                                    $"Generated: {DateTime.Now:dd/MM/yyyy HH:mm}")
                                    .FontSize(9)
                                    .FontColor("#64748B");
                            });
                        });

                        // 01 OVERVIEW
                        content.Item().Text("01. BUSINESS OVERVIEW")
                            .FontSize(11).Bold().FontColor("#1E3A5F");

                        content.Item().Row(row =>
                        {
                            AddKpiCard(row, "TOTAL PRODUCTS",
                                model.TotalProducts.ToString("N0"), "#2563EB");

                            AddKpiCard(row, "TOTAL ORDERS",
                                model.TotalOrders.ToString("N0"), "#D97706");

                            AddKpiCard(row, "TOTAL USERS",
                                model.TotalUsers.ToString("N0"), "#7C3AED");

                            AddKpiCard(row, "TOTAL REVENUE",
                                model.TotalRevenue.ToString("N0") + " VND",
                                "#15803D");
                        });

                        // 02 ORDER STATUS
                        content.Item().Text("02. ORDER STATUS")
                            .FontSize(11).Bold().FontColor("#1E3A5F");

                        content.Item().Table(table =>
                        {
                            table.ColumnsDefinition(columns =>
                            {
                                columns.RelativeColumn(3);
                                columns.RelativeColumn(1);
                                columns.RelativeColumn(3);
                            });

                            table.Header(header =>
                            {
                                header.Cell().Element(HeaderStyle)
                                    .Text("Order Status").FontColor("#FFFFFF").Bold();

                                header.Cell().Element(HeaderStyle)
                                    .AlignCenter().Text("Quantity")
                                    .FontColor("#FFFFFF").Bold();

                                header.Cell().Element(HeaderStyle)
                                    .Text("Order Status").FontColor("#FFFFFF").Bold();
                            });

                            var statuses = new[]
                            {
                        ("Pending", model.PendingOrders),
                        ("Processing", model.ProcessingOrders),
                        ("Shipped", model.ShippedOrders),
                        ("Delivered", model.DeliveredOrders),
                        ("Cancelled", model.CancelledOrders)
                    };

                            foreach (var item in statuses)
                            {
                                table.Cell().Element(CellStyle).Text(item.Item1);
                                table.Cell().Element(CellStyle)
                                    .AlignCenter().Text(item.Item2.ToString("N0"));
                                table.Cell().Element(CellStyle).Text(
                                    item.Item2 == model.CancelledOrders
                                        ? "Order records"
                                        : "Order records");
                            }
                        });

                        // 03 INVENTORY
                        content.Item().Text("03. INVENTORY SUMMARY")
                            .FontSize(11).Bold().FontColor("#1E3A5F");

                        content.Item().Row(row =>
                        {
                            AddKpiCard(row, "AVAILABLE",
                                model.StockAvailable.ToString("N0"), "#15803D");

                            AddKpiCard(row, "SOLD",
                                model.StockSold.ToString("N0"), "#2563EB");

                            AddKpiCard(row, "DAMAGED",
                                model.StockDamaged.ToString("N0"), "#DC2626");
                        });

                        // 04 BEST SELLERS
                        content.Item().Text("04. TOP 10 BEST SELLING SHOES")
                            .FontSize(11).Bold().FontColor("#1E3A5F");

                        content.Item().Table(table =>
                        {
                            table.ColumnsDefinition(columns =>
                            {
                                columns.ConstantColumn(30);
                                columns.RelativeColumn(4);
                                columns.RelativeColumn(2);
                                columns.RelativeColumn(1);
                            });

                            table.Header(header =>
                            {
                                header.Cell().Element(HeaderStyle)
                                    .Text("#").FontColor("#FFFFFF").Bold();

                                header.Cell().Element(HeaderStyle)
                                    .Text("Product").FontColor("#FFFFFF").Bold();

                                header.Cell().Element(HeaderStyle)
                                    .Text("Category").FontColor("#FFFFFF").Bold();

                                header.Cell().Element(HeaderStyle)
                                    .AlignRight().Text("Sold")
                                    .FontColor("#FFFFFF").Bold();
                            });

                            int index = 1;

                            foreach (var item in model.BestSellers)
                            {
                                table.Cell().Element(CellStyle)
                                    .Text(index++.ToString());

                                table.Cell().Element(CellStyle)
                                    .Text(item.ShoesName);

                                table.Cell().Element(CellStyle)
                                    .Text(item.CategoryName);

                                table.Cell().Element(CellStyle)
                                    .AlignRight().Text(item.TotalSold.ToString("N0"))
                                    .Bold();
                            }
                        });

                        // 05 REVENUE BY CATEGORY
                        content.Item().Text("05. REVENUE BY CATEGORY")
                            .FontSize(11).Bold().FontColor("#1E3A5F");

                        content.Item().Table(table =>
                        {
                            table.ColumnsDefinition(columns =>
                            {
                                columns.RelativeColumn(3);
                                columns.RelativeColumn(2);
                                columns.RelativeColumn(1);
                            });

                            table.Header(header =>
                            {
                                header.Cell().Element(HeaderStyle)
                                    .Text("Category").FontColor("#FFFFFF").Bold();

                                header.Cell().Element(HeaderStyle)
                                    .AlignRight().Text("Revenue (VND)")
                                    .FontColor("#FFFFFF").Bold();

                                header.Cell().Element(HeaderStyle)
                                    .AlignRight().Text("Share")
                                    .FontColor("#FFFFFF").Bold();
                            });

                            foreach (var item in model.SalesByCategory)
                            {
                                var percentage = totalCategoryRevenue > 0
                                    ? item.Revenue / totalCategoryRevenue * 100
                                    : 0;

                                table.Cell().Element(CellStyle)
                                    .Text(item.CategoryName);

                                table.Cell().Element(CellStyle)
                                    .AlignRight().Text(item.Revenue.ToString("N0"));

                                table.Cell().Element(CellStyle)
                                    .AlignRight().Text($"{percentage:N1}%");
                            }

                            table.Cell().ColumnSpan(2).Element(CellStyle)
                                .Text("TOTAL").Bold();

                            table.Cell().Element(CellStyle)
                                .AlignRight()
                                .Text($"{(totalCategoryRevenue > 0 ? 100 : 0):N1}%")
                                .Bold();
                        });

                        // 06 RECENT ORDERS
                        content.Item().Text("06. RECENT ORDERS")
                            .FontSize(11).Bold().FontColor("#1E3A5F");

                        content.Item().Table(table =>
                        {
                            table.ColumnsDefinition(columns =>
                            {
                                columns.RelativeColumn(1);
                                columns.RelativeColumn(2);
                                columns.RelativeColumn(2);
                                columns.RelativeColumn(2);
                            });

                            table.Header(header =>
                            {
                                header.Cell().Element(HeaderStyle)
                                    .Text("Order ID").FontColor("#FFFFFF").Bold();

                                header.Cell().Element(HeaderStyle)
                                    .Text("Date").FontColor("#FFFFFF").Bold();

                                header.Cell().Element(HeaderStyle)
                                    .Text("Status").FontColor("#FFFFFF").Bold();

                                header.Cell().Element(HeaderStyle)
                                    .AlignRight().Text("Amount")
                                    .FontColor("#FFFFFF").Bold();
                            });

                            foreach (var order in model.RecentOrders)
                            {
                                table.Cell().Element(CellStyle)
                                    .Text(order.OrderId.ToString());

                                table.Cell().Element(CellStyle)
                                    .Text(order.OrderDate.ToString("dd/MM/yyyy"));

                                table.Cell().Element(CellStyle)
                                    .Text(order.Status ?? "-");

                                table.Cell().Element(CellStyle)
                                    .AlignRight()
                                    .Text(order.TotalAmount.ToString("N0"));
                            }
                        });

                        content.Item().PaddingTop(5)
                            .Text("End of Report")
                            .FontSize(9)
                            .Italic()
                            .FontColor("#64748B")
                            .AlignCenter();
                    });

                    // FOOTER
                    page.Footer().Column(footer =>
                    {
                        footer.Item().LineHorizontal(1)
                            .LineColor("#CBD5E1");

                        footer.Item().PaddingTop(6).Row(row =>
                        {
                            row.RelativeItem().Text("SOLESTRIDE | CONFIDENTIAL REPORT")
                                .FontSize(8).FontColor("#64748B");

                            row.RelativeItem().AlignRight().Text(text =>
                            {
                                text.Span("Page ").FontSize(8);
                                text.CurrentPageNumber().FontSize(8);
                                text.Span(" / ").FontSize(8);
                                text.TotalPages().FontSize(8);
                            });
                        });
                    });
                });
            }).GeneratePdf();

            return File(
                pdf,
                "application/pdf",
                $"SoleStride_Report_{month ?? "All"}.pdf");
        }



        [HttpGet]
        public async Task<IActionResult> Users()
        {
            if (!IsAdmin())
                return RedirectToAction("Login", "Account", new { returnUrl = Request.Path + Request.QueryString });

            var users = await _context.Users.OrderBy(u => u.Role).ThenBy(u => u.Username).ToListAsync();
            return View(users);
        }

        [HttpGet]
        public async Task<IActionResult> Reviews()
        {
            if (!IsAdmin() && !IsStaff())
                return RedirectToAction("Login", "Account", new { returnUrl = Request.Path + Request.QueryString });

            var reviews = await _context.ProductReviews
                .Include(r => r.Product)
                .Include(r => r.User)
                .OrderByDescending(r => r.CreatedAt)
                .ToListAsync();

            return View(reviews);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateRole(string username, string role)
        {
            if (!IsAdmin()) return RedirectToAction("Login", "Account", new { returnUrl = Request.Path + Request.QueryString });

            if (!Enum.TryParse<SoleStride.Models.User.UserRole>(role, out var newRole))
            {
                TempData["UserError"] = "Invalid role.";
                return RedirectToAction(nameof(Users));
            }

            var user = await _context.Users.FirstOrDefaultAsync(u => u.Username == username);
            if (user == null)
            {
                TempData["UserError"] = "User not found.";
                return RedirectToAction(nameof(Users));
            }

            var currentUsername = HttpContext.Session.GetString("Username");
            var adminCount = await _context.Users.CountAsync(u => u.Role == SoleStride.Models.User.UserRole.Admin);

            if (user.Username == currentUsername && newRole != SoleStride.Models.User.UserRole.Admin)
            {
                TempData["UserError"] = "You cannot remove your own admin role.";
                return RedirectToAction(nameof(Users));
            }

            if (user.Role == SoleStride.Models.User.UserRole.Admin && newRole != SoleStride.Models.User.UserRole.Admin && adminCount <= 1)
            {
                TempData["UserError"] = "Cannot demote the last admin.";
                return RedirectToAction(nameof(Users));
            }

            user.Role = newRole;
            await _context.SaveChangesAsync();

            TempData["UserSuccess"] = $"Updated role of '{username}' to {newRole}.";
            return RedirectToAction(nameof(Users));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteUser(string username)
        {
            if (!IsAdmin()) return RedirectToAction("Login", "Account", new { returnUrl = Request.Path + Request.QueryString });

            var user = await _context.Users.FirstOrDefaultAsync(u => u.Username == username);
            if (user == null)
            {
                TempData["UserError"] = "User not found.";
                return RedirectToAction(nameof(Users));
            }

            var currentUsername = HttpContext.Session.GetString("Username");
            if (user.Username == currentUsername)
            {
                TempData["UserError"] = "You cannot delete your own account.";
                return RedirectToAction(nameof(Users));
            }

            if (user.Role == SoleStride.Models.User.UserRole.Admin)
            {
                var adminCount = await _context.Users.CountAsync(u => u.Role == SoleStride.Models.User.UserRole.Admin);
                if (adminCount <= 1)
                {
                    TempData["UserError"] = "Cannot delete the last admin.";
                    return RedirectToAction(nameof(Users));
                }
            }

            _context.Users.Remove(user);
            await _context.SaveChangesAsync();

            TempData["UserSuccess"] = $"Deleted user '{username}'.";
            return RedirectToAction(nameof(Users));
        }
    }
}
