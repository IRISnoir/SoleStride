using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using SoleStride.Models;
using SoleStride.Services;
using System.Threading.RateLimiting;


QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

var contentRoot = Directory.Exists(Path.Combine(Directory.GetCurrentDirectory(), "Views"))
    ? Directory.GetCurrentDirectory()
    : (Directory.Exists(Path.Combine(Directory.GetCurrentDirectory(), "SoleStride", "Views"))
        ? Path.Combine(Directory.GetCurrentDirectory(), "SoleStride")
        : AppContext.BaseDirectory);

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = contentRoot
});

// Add services to the container.
builder.Services.AddControllersWithViews();

builder.Services.AddDbContext<SoleStride.Models.SoleStrideDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromMinutes(30);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
});

builder.Services.Configure<VnPayConfig>(
    builder.Configuration.GetSection("VnPay")
);

builder.Services.AddScoped<IVnPayService, VnPayService>();

builder.Services.AddScoped<VnPayReservationCleanupService>();

builder.Services.AddHostedService<VnPayReservationBackgroundService>();


builder.Services.Configure<PayPalOptions>(
    builder.Configuration.GetSection("PayPalOptions")
);

builder.Services.AddHttpClient<PayPalClient>();


builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.GlobalLimiter =
        PartitionedRateLimiter.Create<HttpContext, string>(
            httpContext =>
            {
                var ipAddress = httpContext.Connection.RemoteIpAddress?
                    .ToString() ?? "unknown";

                return RateLimitPartition.GetSlidingWindowLimiter(
                    ipAddress,
                    _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 300,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 6,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
            });
});

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider
        .GetRequiredService<SoleStrideDbContext>();

    var connection = db.Database.GetDbConnection();

    Console.WriteLine("========== DATABASE INFO ==========");
    Console.WriteLine($"Server: {connection.DataSource}");
    Console.WriteLine($"Database: {connection.Database}");
    Console.WriteLine($"Environment: {app.Environment.EnvironmentName}");
    Console.WriteLine("===================================");
}

// Configure the HTTP request pipeline.

// 1. Xử lý thông tin được chuyển tiếp từ Reverse Proxy
// Lấy thông tin IP, Protocol và Host từ Forwarded Headers
app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor
        | ForwardedHeaders.XForwardedProto
        | ForwardedHeaders.XForwardedHost
});

// 2. Xử lý lỗi và bảo mật trong môi trường Production
if (!app.Environment.IsDevelopment())
{
    // Chuyển hướng đến trang lỗi chung khi xảy ra exception
    app.UseExceptionHandler("/Home/Error");

    // Kích hoạt HTTP Strict Transport Security (HSTS)
    // Yêu cầu trình duyệt ưu tiên sử dụng HTTPS
    app.UseHsts();
}

// 3. Chuyển hướng các request HTTP sang HTTPS
app.UseHttpsRedirection();

// 4. Phục vụ các file tĩnh như CSS, JavaScript, hình ảnh
// Đặt sau Rate Limiting để các request tài nguyên tĩnh cũng chịu giới hạn
// (xem phần lưu ý bên dưới)

// 7. Phục vụ các file tĩnh sau khi đã kiểm tra Rate Limiting
app.UseStaticFiles();


// 5. Định tuyến request đến Controller và Action tương ứng
app.UseRouting();

// 6. Global Rate Limiting - Giới hạn request theo địa chỉ IP
// Sử dụng Sliding Window: tối đa 300 requests trong 1 phút cho mỗi IP
// Request vượt giới hạn sẽ nhận HTTP 429 (Too Many Requests)
app.UseRateLimiter();


// 8. Kích hoạt Session để lưu trữ dữ liệu phiên người dùng
app.UseSession();

// 9. Xác thực quyền truy cập của người dùng
app.UseAuthorization();

// 10. Ánh xạ các file tĩnh được quản lý bởi ASP.NET Core
app.MapStaticAssets();

// 11. Đăng ký Controller Route mặc định của ứng dụng MVC
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

// 12. Khởi chạy ứng dụng
app.Run();
