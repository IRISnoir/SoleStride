using System.Security.Cryptography;
using System.Text;
using System.Net;

namespace SoleStride.Helpers
{
    public class VnPayLibrary
    {
        private readonly SortedDictionary<string, string> _requestData =
           new SortedDictionary<string, string>();

        public void AddRequestData(string key, string value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                _requestData[key] = value;
            }
        }

        public string CreateRequestUrl(string baseUrl, string hashSecret)
        {
            var queryString = new StringBuilder();
            var hashData = new StringBuilder();

            foreach (var item in _requestData)
            {
                if (queryString.Length > 0)
                {
                    queryString.Append('&');
                    hashData.Append('&');
                }

                string encodedValue = WebUtility.UrlEncode(item.Value);

                queryString.Append(
                    WebUtility.UrlEncode(item.Key) + "=" + encodedValue
                );

                hashData.Append(
                    WebUtility.UrlEncode(item.Key) + "=" + encodedValue
                );
            }

            string secureHash = HmacSHA512(hashSecret, hashData.ToString());

            return baseUrl + "?" + queryString +
                   "&vnp_SecureHash=" + secureHash;
        }

        public SortedDictionary<string, string> GetResponseData(
            Microsoft.AspNetCore.Http.IQueryCollection collection)
        {
            var responseData =
                new SortedDictionary<string, string>();

            foreach (var key in collection.Keys)
            {
                if (!string.IsNullOrEmpty(key) &&
                    key.StartsWith("vnp_") &&
                    key != "vnp_SecureHash" &&
                    key != "vnp_SecureHashType")
                {
                    responseData[key] = collection[key].ToString();
                }
            }

            return responseData;
        }

        public bool ValidateSignature(
            string inputHash,
            string secretKey,
            SortedDictionary<string, string> responseData)
        {
            if (string.IsNullOrWhiteSpace(inputHash))
                return false;

            var hashData = new StringBuilder();

            foreach (var item in responseData)
            {
                if (hashData.Length > 0)
                    hashData.Append('&');

                hashData.Append(
                    WebUtility.UrlEncode(item.Key) + "=" +
                    WebUtility.UrlEncode(item.Value)
                );
            }

            string calculatedHash = HmacSHA512(
                secretKey,
                hashData.ToString()
            );

            byte[] expectedBytes =
                Encoding.UTF8.GetBytes(calculatedHash.ToUpperInvariant());

            byte[] actualBytes =
                Encoding.UTF8.GetBytes(inputHash.ToUpperInvariant());

            return expectedBytes.Length == actualBytes.Length &&
                   CryptographicOperations.FixedTimeEquals(
                       expectedBytes,
                       actualBytes
                   );
        }

        private static string HmacSHA512(
            string key,
            string inputData)
        {
            byte[] keyBytes = Encoding.UTF8.GetBytes(key);
            byte[] inputBytes = Encoding.UTF8.GetBytes(inputData);

            using var hmac = new HMACSHA512(keyBytes);

            byte[] hashBytes = hmac.ComputeHash(inputBytes);

            return Convert.ToHexString(hashBytes);
        }
    }
}
