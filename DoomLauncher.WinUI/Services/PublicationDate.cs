using System.Globalization;
using System.Text.RegularExpressions;

namespace DoomLauncher.WinUI.Services;

internal readonly partial record struct PublicationDate
{
    private enum Precision { Day, Month, Year }

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly string[] MonthFormats = ["MMMM yyyy", "MMM yyyy", "yyyy MMMM", "yyyy MMM", "yyyy-M", "yyyy/M", "M/yyyy"];
    private readonly DateOnly _date;
    private readonly Precision _precision;

    private PublicationDate(DateOnly date, Precision precision) => (_date, _precision) = (date, precision);

    public int Year => _date.Year;
    public DateTime SortDate => _date.ToDateTime(TimeOnly.MinValue);

    public string ToStorage() => _date.ToString(_precision switch
    {
        Precision.Year => "yyyy",
        Precision.Month => "yyyy-MM",
        _ => "yyyy-MM-dd",
    }, Invariant);

    public string ToDisplay() => _date.ToString(_precision switch
    {
        Precision.Year => "yyyy",
        Precision.Month => "yyyy/MM",
        _ => "yyyy/MM/dd",
    }, Invariant);

    public static PublicationDate FromDateTime(DateTime value) => new(DateOnly.FromDateTime(value), Precision.Day);

    public static PublicationDate? ParseIso(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        var (complete, precision) = text.Length switch
        {
            4 => (text + "-01-01", Precision.Year),
            7 => (text + "-01", Precision.Month),
            _ => (text, Precision.Day),
        };
        return DateOnly.TryParseExact(complete, "yyyy-MM-dd", Invariant, DateTimeStyles.None, out var date)
            ? new PublicationDate(date, precision)
            : null;
    }

    public static PublicationDate? ParseReadable(string? value, CultureInfo culture)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        if (ParseIso(text.Replace('/', '-')) is { } iso) return iso;

        if (DateOnly.TryParseExact(text, MonthFormats, culture, DateTimeStyles.AllowWhiteSpaces, out var month))
            return new PublicationDate(new DateOnly(month.Year, month.Month, 1), Precision.Month);

        // Require a written year and day before using the flexible parser. It otherwise
        // fills in missing components, such as the year in "February 7".
        var datePart = TimeStart().Split(text, 2)[0];
        var numbers = Digits().Matches(datePart);
        if (numbers.Count >= 3 || numbers.Count == 2 && datePart.Any(char.IsLetter)
            && numbers.Any(number => number.Length == 4))
        {
            if (DateTime.TryParse(text, culture, DateTimeStyles.AllowWhiteSpaces, out var date))
                return new PublicationDate(DateOnly.FromDateTime(date), Precision.Day);
        }
        return null;
    }

    public static PublicationDate? ParseStored(string? value) =>
        ParseReadable(value, Invariant) ?? ParseReadable(value, CultureInfo.CurrentCulture);

    [GeneratedRegex(@"[T ](?=\d{1,2}:)", RegexOptions.CultureInvariant)]
    private static partial Regex TimeStart();

    [GeneratedRegex(@"[0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex Digits();
}
