
namespace SoleStride.Services;

public class PayPalOptions
{
    public string Mode { get; set; } = "Sandbox";

    public string ClientId { get; set; } = string.Empty;

    public string ClientSecret { get; set; } = string.Empty;

    // Chọn địa chỉ API theo môi trường.
    public string BaseUrl =>
        Mode.Equals("Live", StringComparison.OrdinalIgnoreCase)
            ? "https://api-m.paypal.com"
            : "https://api-m.sandbox.paypal.com";
}
