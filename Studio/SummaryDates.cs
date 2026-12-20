using System.Globalization;
using System.Text.RegularExpressions;

namespace Studio;

internal static partial class SummaryFidelity
{
    private const string NamedDate = @"\d{1,2}(?:er)?\s+(?:" + Months + @")(?:\s+\d{4})?";

    [GeneratedRegex(@"(?<![\p{L}\d])(?:(?<intro>entre|du|between|from)\s+)?(?:le\s+)?(?<first>" + NamedDate +
        @"|(?<dayOnly>\d{1,2})(?:er)?)\s*(?<link>et|au|and|to|[–—-])\s*(?:le\s+)?(?<last>" + NamedDate + @")(?![\p{L}\d])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DateRanges();

    [GeneratedRegex(@"^(?<day>\d{1,2})(?:er)?\s+(?<month>[\p{L}]+)(?:\s+(?<year>\d{4}))?$")]
    private static partial Regex NamedDateParts();

    private static readonly string[] FrenchMonths =
        ["janvier", "fevrier", "mars", "avril", "mai", "juin", "juillet", "aout", "septembre", "octobre", "novembre", "decembre"];
    private static readonly string[] EnglishMonths =
        ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];

    private readonly record struct DateInterval(int FirstAt, int LastAt, string First, string Last)
    {
        internal string Key => "interval:" + First + "/" + Last;
    }

    private static DateInterval[] DescribeDates(string text)
    {
        var periods = new List<DateInterval>();
        foreach (Match match in DateRanges().Matches(text))
        {
            var pair = (Fold(match.Groups["intro"].Value), Fold(match.Groups["link"].Value));
            if (pair is not (("entre", "et") or ("du", "au") or ("between", "and") or ("from", "to") or
                ("", "au" or "–" or "—" or "-"))) continue;

            var first = match.Groups["first"];
            var last = match.Groups["last"];
            var left = DateParts(first.Value);
            var right = DateParts(last.Value);
            if (match.Groups["dayOnly"].Success)
            {
                if (pair is not (("entre", "et") or ("du", "au")) || right is not { } explicitEnd ||
                    !int.TryParse(match.Groups["dayOnly"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var day) ||
                    day < 1 || day > explicitEnd.Day) continue;
                left = (day, explicitEnd.Month, explicitEnd.Year);
            }
            // Sharing a year is only safe if the two endpoints form an ordered, valid interval in that year.
            if (left is { } start && right is { } end && (start.Year is null) != (end.Year is null) &&
                start.Month * 32 + start.Day <= end.Month * 32 + end.Day &&
                (start.Year ?? end.Year) is { } year && IsCalendarDate(year, start.Month, start.Day) &&
                IsCalendarDate(year, end.Month, end.Day))
            {
                left = (start.Day, start.Month, year);
                right = (end.Day, end.Month, year);
            }
            periods.Add(new(first.Index, last.Index, DateKey(first.Value, left), DateKey(last.Value, right)));
        }
        return periods.ToArray();
    }

    private static string NormalizedDate(Group date, DateInterval[] periods)
    {
        foreach (var period in periods)
        {
            if (period.FirstAt == date.Index) return period.First;
            if (period.LastAt == date.Index) return period.Last;
        }
        return DateKey(date.Value, DateParts(date.Value));
    }

    private static (int Day, int Month, int? Year)? DateParts(string value)
    {
        var match = NamedDateParts().Match(Fold(value));
        if (!match.Success) return null;
        var monthName = match.Groups["month"].Value;
        var month = Array.IndexOf(FrenchMonths, monthName) + 1;
        if (month == 0) month = Array.IndexOf(EnglishMonths, monthName) + 1;
        if (!int.TryParse(match.Groups["day"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var day)) return null;
        int? year = null;
        if (match.Groups["year"].Success)
        {
            if (!int.TryParse(match.Groups["year"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedYear))
                return null;
            year = parsedYear;
        }
        return IsCalendarDate(year ?? 2000, month, day) ? (day, month, year) : null;
    }

    private static bool IsCalendarDate(int year, int month, int day) =>
        year is >= 1 and <= 9999 && month is >= 1 and <= 12 && day > 0 && day <= DateTime.DaysInMonth(year, month);

    private static string DateKey(string original, (int Day, int Month, int? Year)? parts) => parts switch
    {
        { Year: int year } date => FormattableString.Invariant($"{year:D4}-{date.Month:D2}-{date.Day:D2}"),
        { } date => FormattableString.Invariant($"{date.Month:D2}-{date.Day:D2}"),
        _ => Fold(original)
    };
}
