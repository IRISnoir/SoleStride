using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using SoleStride.Models;
using SoleStride.Services;

string FindContentRoot()
{
    var candidates = new[]
    {
        Directory.GetCurrentDirectory(),
        Path.Combine(Directory.GetCurrentDirectory(), "SoleStride"),
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..")),
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "SoleStride")),
        AppContext.BaseDirectory
    };

    foreach (var path in candidates)
    {
        if (Directory.Exists(Path.Combine(path, "Views")))
        {
            return path;
        }
    }
    return Directory.GetCurrentDirectory();
}

var contentRoot = FindContentRoot();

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
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost
});

app.UseStaticFiles();
app.UseHttpsRedirection();
app.UseRouting();

app.UseSession();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();
