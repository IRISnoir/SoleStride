
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SoleStride.Helpers
{
    public static class SlugHelper
    {
        public static string ToSlug(string title)
        {
            if (string.IsNullOrWhiteSpace(title))
                return string.Empty;

            // 1. Chuyển toàn bộ chuỗi thành chữ thường
            title = title.ToLowerInvariant();

            // 2. Xử lý riêng chữ đ và Đ
            title = title.Replace("đ", "d");

            // 3. Chuẩn hóa Unicode:
            // Tách ký tự có dấu thành ký tự gốc và dấu phụ
            title = title.Normalize(NormalizationForm.FormD);

            var result = new StringBuilder();

            foreach (char c in title)
            {
                // 4. Loại bỏ tất cả dấu thanh và dấu phụ
                UnicodeCategory category =
                    CharUnicodeInfo.GetUnicodeCategory(c);

                if (category == UnicodeCategory.NonSpacingMark ||
                    category == UnicodeCategory.SpacingCombiningMark ||
                    category == UnicodeCategory.EnclosingMark)
                {
                    continue;
                }

                result.Append(c);
            }

            // 5. Chuẩn hóa lại Unicode
            title = result.ToString()
                          .Normalize(NormalizationForm.FormC);

            // 6. Xử lý một số ký tự đặc biệt thường gặp
            title = title.Replace("&", " and ")
                         .Replace("+", " plus ")
                         .Replace("@", " at ")
                         .Replace("/", "-");

            // 7. Loại bỏ ký tự không hợp lệ:
            // Chỉ giữ chữ cái a-z, số 0-9,
            // khoảng trắng và dấu gạch ngang
            title = Regex.Replace(
                title,
                @"[^a-z0-9\s-]",
                ""
            );

            // 8. Thay nhiều khoảng trắng bằng một dấu gạch ngang
            title = Regex.Replace(title, @"\s+", "-");

            // 9. Loại bỏ dấu gạch ngang liên tiếp
            title = Regex.Replace(title, @"-+", "-");

            // 10. Loại bỏ dấu gạch ngang ở đầu và cuối
            title = title.Trim('-');

            return title;
        }
    }
}
