using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using SoleStride.Helpers;
using SoleStride.Models;
using System.Globalization;

namespace SoleStride.Services
{
    public class VnPayService : IVnPayService
    {
        private readonly VnPayConfig _config;

        public VnPayService(IOptions<VnPayConfig> config)
        {
            _config = config.Value;
        }

        public string CreatePaymentUrl(
            HttpContext context,
            VnPayRequestModel model)
        {
            if (model.Amount <= 0)
                throw new ArgumentException("Số tiền thanh toán không hợp lệ.");

            if (string.IsNullOrWhiteSpace(_config.TmnCode) ||
                string.IsNullOrWhiteSpace(_config.HashSecret) ||
                string.IsNullOrWhiteSpace(_config.BaseUrl) ||
                string.IsNullOrWhiteSpace(_config.PaymentBackReturnUrl))
            {
                throw new InvalidOperationException(
                    "Thiếu cấu hình VNPay."
                );
            }

            var vnpay = new VnPayLibrary();

            string ipAddress =
                context.Connection.RemoteIpAddress?.ToString()
                ?? "127.0.0.1";

            if (ipAddress == "::1")
                ipAddress = "127.0.0.1";

            if (ipAddress.StartsWith("::ffff:"))
                ipAddress = ipAddress.Substring(7);

            string transactionRef = model.OrderId;

            vnpay.AddRequestData("vnp_Version", _config.Version);
            vnpay.AddRequestData("vnp_Command", _config.Command);
            vnpay.AddRequestData("vnp_TmnCode", _config.TmnCode);

            // VNPay yêu cầu số tiền nhân 100.
            // Ví dụ: 2.000.000 VND -> 200.000.000
            long vnpAmount = decimal.ToInt64(
                decimal.Round(
                    model.Amount * 100m,
                    0,
                    MidpointRounding.AwayFromZero
                )
            );

            vnpay.AddRequestData(
                "vnp_Amount",
                vnpAmount.ToString(CultureInfo.InvariantCulture)
            );

            vnpay.AddRequestData("vnp_CurrCode", _config.CurrCode);

            // Việt Nam UTC+7, không phụ thuộc múi giờ máy chủ hosting.
            vnpay.AddRequestData(
                "vnp_CreateDate",
                DateTime.UtcNow.AddHours(7).ToString("yyyyMMddHHmmss")
            );

            vnpay.AddRequestData("vnp_IpAddr", ipAddress);
            vnpay.AddRequestData("vnp_Locale", _config.Locale);

            vnpay.AddRequestData("vnp_OrderInfo", model.OrderInfo);
            vnpay.AddRequestData("vnp_OrderType", "other");

            vnpay.AddRequestData(
                "vnp_ReturnUrl",
                _config.PaymentBackReturnUrl
            );

            vnpay.AddRequestData("vnp_TxnRef", transactionRef);

            return vnpay.CreateRequestUrl(
                _config.BaseUrl,
                _config.HashSecret
            );
        }
    }
}
