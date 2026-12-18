using System.ComponentModel.DataAnnotations;

namespace SoleStride.Models
{
    public class ShoppingCart
    {
        [Key]
        public int CartId { get; set; }

        [Required]
        [MaxLength(100)]
        public string Username { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        public DateTime UpdatedAt { get; set; } = DateTime.Now;

        public User User { get; set; } = null!;

        public ICollection<ShoppingCartItem> Items { get; set; }
            = new List<ShoppingCartItem>();
    }
}