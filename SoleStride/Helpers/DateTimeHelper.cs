namespace SoleStride.Helpers
{
    public static class DateTimeHelper
    {
        public static DateTime? ToVietnamTime(DateTime? utcDate)
        {
            if (utcDate == null)
                return null;

            DateTime utc = DateTime.SpecifyKind(
                utcDate.Value,
                DateTimeKind.Utc
            );

            return utc.AddHours(7);
        }
    }
}