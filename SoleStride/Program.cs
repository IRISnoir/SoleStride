using Microsoft.EntityFrameworkCore;
using SoleStride.Models;
using SoleStride.Services;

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

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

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
