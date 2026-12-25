using Microsoft.EntityFrameworkCore;

namespace SoleStride.Models
{
    public class SoleStrideDbContext : DbContext
    {
        public DbSet<SoleStride.Models.Category> Category { get; set; } = default!;
        public SoleStrideDbContext(DbContextOptions<SoleStrideDbContext> options) : base(options)
        {
        }
        public DbSet<User> Users { get; set; }
        public DbSet<Shoes> Shoes { get; set; }
        public DbSet<ShoeStock> ShoeStocks { get; set; }
        public DbSet<Order> Orders { get; set; }
        public DbSet<OrderDetail> OrderDetails { get; set; }
        public DbSet<OrderStock> OrderStocks { get; set; }
        public DbSet<ShoppingCart> ShoppingCarts { get; set; }
        public DbSet<ShoppingCartItem> ShoppingCartItems { get; set; }

        // Address Book
        public DbSet<Address> Addresses { get; set; }

        // Product Reviews
        public DbSet<ProductReview> ProductReviews { get; set; }
        public DbSet<Store> Stores { get; set; }

        // Voucher Management
        public DbSet<Voucher> Vouchers { get; set; }
        public DbSet<VoucherUsage> VoucherUsages { get; set; }

        // Configure Database Constraints and Indexes
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // Unique Index cho Slug của sản phẩm
            // Cho phép nhiều sản phẩm có Slug = NULL
            modelBuilder.Entity<Shoes>()
                .HasIndex(s => s.Slug)
                .IsUnique()
                .HasFilter("[Slug] IS NOT NULL");

            // Shopping Cart: mỗi tài khoản chỉ có một giỏ hàng
            modelBuilder.Entity<ShoppingCart>()
                .HasIndex(c => c.Username)
                .IsUnique();

            modelBuilder.Entity<ShoppingCart>()
                .HasOne(c => c.User)
                .WithOne()
                .HasForeignKey<ShoppingCart>(c => c.Username)
                .OnDelete(DeleteBehavior.Cascade);

            // Shopping Cart Item
            modelBuilder.Entity<ShoppingCartItem>()
                .HasOne(i => i.Cart)
                .WithMany(c => c.Items)
                .HasForeignKey(i => i.CartId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<ShoppingCartItem>()
                .HasOne(i => i.Shoes)
                .WithMany()
                .HasForeignKey(i => i.ProductId)
                .OnDelete(DeleteBehavior.Restrict);

            // Một sản phẩm chỉ có một dòng trong cùng một giỏ
            modelBuilder.Entity<ShoppingCartItem>()
                .HasIndex(i => new { i.CartId, i.ProductId })
                .IsUnique();

            // =====================================
            // Voucher Management
            // =====================================

            // Voucher Code must be unique
            modelBuilder.Entity<Voucher>()
                .HasIndex(v => v.Code)
                .IsUnique();

            // Each username can use a specific voucher only once
            modelBuilder.Entity<VoucherUsage>()
                .HasIndex(v => new { v.VoucherId, v.Username })
                .IsUnique();

            // Voucher Usage -> Voucher
            modelBuilder.Entity<VoucherUsage>()
                .HasOne(vu => vu.Voucher)
                .WithMany(v => v.VoucherUsages)
                .HasForeignKey(vu => vu.VoucherId)
                .OnDelete(DeleteBehavior.Restrict);

            // Voucher Usage -> User
            modelBuilder.Entity<VoucherUsage>()
                .HasOne(vu => vu.User)
                .WithMany()
                .HasForeignKey(vu => vu.Username)
                .OnDelete(DeleteBehavior.Restrict);

            // Voucher Usage -> Order
            modelBuilder.Entity<VoucherUsage>()
                .HasOne(vu => vu.Order)
                .WithMany()
                .HasForeignKey(vu => vu.OrderId)
                .OnDelete(DeleteBehavior.Restrict);

        }
    }
}
