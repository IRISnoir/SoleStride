using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Reflection;

namespace SoleStride.Models
{
    public class Shoes
    {
        [Key]
        public Guid ProductId { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.Now;

        [Required]
        [StringLength(100)]
        public string ShoesName { get; set; }
        
        [StringLength(250)]
        public string? Slug { get; set; }

        [StringLength(20)]
        public string? SkuId { get; set; }

        [ForeignKey(nameof(CategoryId))]
        public Category? Category { get; set; }

        [StringLength(10)]
        [Required]
        public string CategoryId { get; set; }

        public enum Gender
        {
            Men,
            Women,
            Unisex
        }
        [Required]
        [DisplayName("Shoes Gender")]
        public Gender ShoesGender { get; set; }

        [Required]
        public int ShoesSize { get; set; }

        [Required]
        public string ShoesColor { get; set; }

        [Required]
        public string Material { get; set; }

        public string? Description { get; set; } = string.Empty;

        [Required]
        [Range(typeof(decimal), "1", "999999999999999",
        ErrorMessage = "Price must be at least 1 VND.")]
        public decimal Price { get; set; }

        [Range(0, 100, ErrorMessage = "Sale percentage must be between 0 and 100.")]
        public float? SalePercentage { get; set; }

        public string? ImageUrl { get; set; }
    }
}
