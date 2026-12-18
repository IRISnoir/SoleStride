namespace SoleStride.Models
{
    public class VnPayRequestModel
    {
        public string OrderId { get; set; } = string.Empty;

        public decimal Amount { get; set; }

        public string OrderInfo { get; set; } = string.Empty;
    }
}
