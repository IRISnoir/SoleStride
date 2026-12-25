
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SoleStride.Models
{
    public class Order
    {
        [Key]
        public int OrderId { get; set; }

        [Required]
        [MaxLength(100)]
        public string Username { get; set; }

        [Required]
        public DateTime OrderDate { get; set; } = DateTime.UtcNow;

        [Required]
        [Range(typeof(decimal), "0", "999999999999999",
            ErrorMessage = "Total amount cannot be negative.")]
        public decimal TotalAmount { get; set; }

        [Required]
        [Range(typeof(decimal), "0", "999999999999999",
        ErrorMessage = "Shipping fee cannot be negative.")]
        public decimal ShippingFee { get; set; } = 0;

        // Order fulfillment status
        [Required]
        [MaxLength(20)]
        public string Status { get; set; } = "Pending";

        // Payment information
        [Required]
        [MaxLength(20)]
        public string PaymentMethod { get; set; } = "COD";

        [Required]
        [MaxLength(20)]
        public string PaymentStatus { get; set; } = "Unpaid";

        [MaxLength(100)]
        public string? PaymentTransactionNo { get; set; }

        [MaxLength(100)]
        public string? PayPalOrderId { get; set; }

        public DateTime? PaymentDate { get; set; }

        // Shipping information
        [MaxLength(500)]
        public string? ShippingAddress { get; set; }

        [MaxLength(100)]
        public string? ReceiverName { get; set; }

        [MaxLength(20)]
        public string? Phone { get; set; }

        [MaxLength(1000)]
        public string? CustomerNote { get; set; }

        public ICollection<OrderDetail> OrderDetails { get; set; }
            = new List<OrderDetail>();
    }
}
