using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SoleStride.Models
{
    public class ShoppingCartItem
    {
        [Key]
        public int CartItemId { get; set; }

        public int CartId { get; set; }

        public Guid ProductId { get; set; }

        [Range(1, int.MaxValue)]
        public int Quantity { get; set; }

        [ForeignKey(nameof(CartId))]
        public ShoppingCart Cart { get; set; } = null!;

        [ForeignKey(nameof(ProductId))]
        public Shoes Shoes { get; set; } = null!;
    }
}