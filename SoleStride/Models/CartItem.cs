
namespace SoleStride.Models
{
    public class CartItem
    {
        public Guid ProductId { get; set; }

        public string ShoesName { get; set; } = string.Empty;

        public string? ImageUrl { get; set; }

        // Giá gốc sản phẩm (VND)
        public decimal Price { get; set; }

        public float? SalePercentage { get; set; }

        public int Quantity { get; set; }

        // Giá sau khi giảm giá (làm tròn đến đồng)
        public decimal FinalPrice =>
            SalePercentage.HasValue && SalePercentage.Value > 0
                ? decimal.Round(
                    Price * (1 - (decimal)SalePercentage.Value / 100m),
                    0,
                    MidpointRounding.AwayFromZero)
                : Price;

        // Thành tiền = Giá sau giảm x Số lượng
        public decimal Subtotal => FinalPrice * Quantity;
    }
}
