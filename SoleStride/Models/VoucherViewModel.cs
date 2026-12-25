
using System.ComponentModel.DataAnnotations;
using SoleStride.Models;

namespace SoleStride.ViewModels
{
    public class VoucherViewModel
    {
        public int VoucherId { get; set; }

        [Required(ErrorMessage = "Vui lòng nhập mã Voucher.")]
        [StringLength(50)]
        [RegularExpression(@"^[a-zA-Z0-9_-]+$",
            ErrorMessage = "Mã chỉ được chứa chữ, số, dấu gạch ngang và gạch dưới.")]
        [Display(Name = "Mã Voucher")]
        public string Code { get; set; } = string.Empty;

        [Required(ErrorMessage = "Vui lòng nhập tên chương trình.")]
        [StringLength(150)]
        [Display(Name = "Tên chương trình")]
        public string Name { get; set; } = string.Empty;

        [StringLength(500)]
        [Display(Name = "Mô tả")]
        public string? Description { get; set; }

        [Required]
        [Display(Name = "Loại giảm giá")]
        public VoucherDiscountType DiscountType { get; set; }

        [Required]
        [Range(typeof(decimal), "0.01", "999999999999999",
            ErrorMessage = "Giá trị giảm phải lớn hơn 0.")]
        [Display(Name = "Giá trị giảm")]
        public decimal DiscountValue { get; set; }

        [Range(typeof(decimal), "0", "999999999999999")]
        [Display(Name = "Đơn hàng tối thiểu")]
        public decimal MinOrderAmount { get; set; }

        [Range(typeof(decimal), "0", "999999999999999")]
        [Display(Name = "Giảm tối đa")]
        public decimal? MaxDiscountAmount { get; set; }

        [Required]
        [Display(Name = "Ngày bắt đầu")]
        public DateTime StartDate { get; set; }

        [Required]
        [Display(Name = "Ngày kết thúc")]
        public DateTime EndDate { get; set; }

        [Required]
        [Range(1, int.MaxValue,
            ErrorMessage = "Số lượng phải lớn hơn 0.")]
        [Display(Name = "Tổng lượt sử dụng")]
        public int UsageLimit { get; set; }

        public bool IsActive { get; set; } = true;
    }
}
