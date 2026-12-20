using System;
using System.Globalization;
using System.Windows.Data;

namespace DentalInventory.WPF.Converters;

public sealed class DateDisplayConverter : IValueConverter
{
    private static readonly string[] ExactFormats =
    {
        "yyyy-MM-dd",
        "yyyy-MM-dd HH:mm",
        "yyyy-MM-ddTHH:mm:ss",
        "yyyy-MM-ddTHH:mm:ss.fff",
        "yyyy-MM-ddTHH:mm:ssK",
        "yyyy-MM-ddTHH:mm:ss.fffK",
        "dd.MM.yyyy",
        "d.M.yyyy",
        "dd.MM.yyyy HH:mm",
        "d.M.yyyy H:mm"
    };

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is null) return string.Empty;
        if (value is DateTime dateTime)
            return dateTime.ToString("dd.MM.yyyy.", CultureInfo.GetCultureInfo("sr-Latn-RS"));
        if (value is DateTimeOffset dateTimeOffset)
            return dateTimeOffset.ToString("dd.MM.yyyy.", CultureInfo.GetCultureInfo("sr-Latn-RS"));

        var text = value.ToString()?.Trim();
        if (string.IsNullOrWhiteSpace(text) || text == "—") return text ?? string.Empty;

        if (DateTime.TryParseExact(text, ExactFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeLocal, out var parsed)
            || DateTime.TryParse(text, CultureInfo.GetCultureInfo("sr-Latn-RS"),
                DateTimeStyles.AllowWhiteSpaces, out parsed))
        {
            var format = text.Contains(':') ? "dd.MM.yyyy. HH:mm" : "dd.MM.yyyy.";
            return parsed.ToString(format, CultureInfo.GetCultureInfo("sr-Latn-RS"));
        }

        return text;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}