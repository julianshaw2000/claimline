using System.Globalization;

namespace Claimline.Web;

public static class UiFormat
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");

    public static string Timestamp(DateTimeOffset value) => value.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Uk);

    public static DateTime ToDateTime(DateOnly value) => value.ToDateTime(TimeOnly.MinValue);

    public static DateTime? ToDateTime(DateOnly? value) => value?.ToDateTime(TimeOnly.MinValue);
}

public sealed record Option<T>(string Text, T Value);
