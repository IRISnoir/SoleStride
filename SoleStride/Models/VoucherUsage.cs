
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SoleStride.Models
{
    public class VoucherUsage
    {
        [Key]
        public int VoucherUsageId { get; set; }

        [Required]
        public int VoucherId { get; set; }

        [Required]
        [MaxLength(100)]
        public string Username { get; set; } = string.Empty;

        [Required]
        public int OrderId { get; set; }

        [Required]
        [Column(TypeName = "decimal(18,2)")]
        public decimal DiscountAmount { get; set; }

        public DateTime UsedAt { get; set; } = DateTime.UtcNow;

        // Navigation Properties
        public Voucher Voucher { get; set; } = null!;

        public User User { get; set; } = null!;

        public Order Order { get; set; } = null!;
    }
}
