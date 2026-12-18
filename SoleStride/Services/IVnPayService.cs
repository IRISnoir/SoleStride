using Microsoft.AspNetCore.Http;
using SoleStride.Models;

namespace SoleStride.Services
{
    public interface IVnPayService
    {
        string CreatePaymentUrl(
            HttpContext context,
            VnPayRequestModel model
        );
    }
}
