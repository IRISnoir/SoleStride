using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SoleStride.Models
{
    public class OrderDetail
    {
        [Key]
        public int OrderDetailId { get; set; }

        [Required]
        public int OrderId { get; set; }

        [ForeignKey(nameof(OrderId))]
        public Order Order { get; set; }

        [Required]
        public Guid ProductId { get; set; }

        [ForeignKey(nameof(ProductId))]
        public Shoes Product { get; set; }

        [Required]
        public int Quantity { get; set; }

        [Required]
        [Range(typeof(decimal), "1", "999999999999999",
        ErrorMessage = "Price must be at least 1 VND.")]
        public decimal Price { get; set; }
    }
}
