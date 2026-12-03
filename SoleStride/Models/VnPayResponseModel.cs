namespace SoleStride.Models
{
    public class VnPayResponseModel
    {
        public string OrderId { get; set; } = string.Empty;

        public string TransactionId { get; set; } = string.Empty;

        public string TransactionStatus { get; set; } = string.Empty;

        public string ResponseCode { get; set; } = string.Empty;

        public string BankCode { get; set; } = string.Empty;

        public string Amount { get; set; } = string.Empty;

        public bool Success { get; set; }

        public string Message { get; set; } = string.Empty;
    }
}
