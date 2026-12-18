
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace SoleStride.Services;

public class PayPalClient
{
    private readonly HttpClient _httpClient;
    private readonly PayPalOptions _options;

    public PayPalClient(
        HttpClient httpClient,
        IOptions<PayPalOptions> options)
    {
        _httpClient = httpClient;
        _options = options.Value;

        _httpClient.BaseAddress = new Uri(_options.BaseUrl);
    }

    // 1. Lấy Access Token từ PayPal.
    private async Task<string> GetAccessTokenAsync(
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.ClientId) ||
            string.IsNullOrWhiteSpace(_options.ClientSecret))
        {
            throw new InvalidOperationException(
                "Chưa cấu hình PayPal ClientId hoặc ClientSecret.");
        }

        var credentials = Convert.ToBase64String(
            Encoding.UTF8.GetBytes(
                $"{_options.ClientId}:{_options.ClientSecret}"));

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "/v1/oauth2/token");

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Basic", credentials);

        request.Content = new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials"
            });

        using var response = await _httpClient.SendAsync(
            request, cancellationToken);

        var responseContent = await response.Content.ReadAsStringAsync(
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"PayPal lấy Access Token thất bại: {responseContent}");
        }

        using var document = JsonDocument.Parse(responseContent);

        if (!document.RootElement.TryGetProperty(
                "access_token", out var tokenElement))
        {
            throw new InvalidOperationException(
                "PayPal không trả về Access Token.");
        }

        return tokenElement.GetString()
            ?? throw new InvalidOperationException(
                "Access Token PayPal không hợp lệ.");
    }

    // 2. Tạo đơn thanh toán trên PayPal.
    public async Task<JsonDocument> CreateOrderAsync(
        decimal amount,
        string currency,
        string referenceId,
        string returnUrl,
        string cancelUrl,
        CancellationToken cancellationToken = default)
    {
        if (amount <= 0)
        {
            throw new ArgumentException(
                "Số tiền thanh toán phải lớn hơn 0.");
        }

        if (string.IsNullOrWhiteSpace(currency))
        {
            throw new ArgumentException(
                "Currency không được để trống.");
        }

        var accessToken = await GetAccessTokenAsync(cancellationToken);

        var orderData = new
        {
            intent = "CAPTURE",

            purchase_units = new[]
            {
                new
                {
                    reference_id = referenceId,

                    amount = new
                    {
                        currency_code = currency.ToUpperInvariant(),
                        value = amount.ToString(
                            "0.00",
                            CultureInfo.InvariantCulture)
                    }
                }
            },

            application_context = new
            {
                return_url = returnUrl,
                cancel_url = cancelUrl,
                user_action = "PAY_NOW"
            }
        };

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "/v2/checkout/orders");

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);

        request.Headers.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/json"));

        request.Content = new StringContent(
            JsonSerializer.Serialize(orderData),
            Encoding.UTF8,
            "application/json");

        using var response = await _httpClient.SendAsync(
            request, cancellationToken);

        var responseContent = await response.Content.ReadAsStringAsync(
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"PayPal tạo đơn hàng thất bại: {responseContent}");
        }

        return JsonDocument.Parse(responseContent);
    }

    // 3. Capture: yêu cầu PayPal thu tiền sau khi người mua chấp thuận.
    public async Task<JsonDocument> CaptureOrderAsync(
        string paypalOrderId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(paypalOrderId))
        {
            throw new ArgumentException(
                "PayPal Order ID không được để trống.");
        }

        var accessToken = await GetAccessTokenAsync(cancellationToken);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/v2/checkout/orders/{Uri.EscapeDataString(paypalOrderId)}/capture");

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);

        request.Headers.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/json"));

        request.Content = new StringContent(
            "{}",
            Encoding.UTF8,
            "application/json");

        using var response = await _httpClient.SendAsync(
            request, cancellationToken);

        var responseContent = await response.Content.ReadAsStringAsync(
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"PayPal Capture thất bại: {responseContent}");
        }

        return JsonDocument.Parse(responseContent);
    }
}
