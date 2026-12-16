using System.Globalization;
using System.Text.RegularExpressions;

namespace Claimline.Core;

public sealed class ClaimDraft
{
    public string CallNote { get; set; } = string.Empty;
    public string DriverName { get; set; } = string.Empty;
    public string DriverPhone { get; set; } = string.Empty;
    public LicensingAuthority? LicensingAuthority { get; set; }
    public string BadgeNumber { get; set; } = string.Empty;
    public DateOnly? AccidentDate { get; set; }
    public string AccidentLocation { get; set; } = string.Empty;
    public string ThirdPartyInsurer { get; set; } = string.Empty;
}

public sealed record ValidationError(string Field, string Message);

public interface IClaimExtractor
{
    string DisplayName { get; }

    ClaimDraft Extract(string callNote, DateOnly today);
}

public static class ClaimDraftValidator
{
    public static IReadOnlyList<ValidationError> Validate(ClaimDraft draft, DateOnly today)
    {
        var errors = new List<ValidationError>();

        if (string.IsNullOrWhiteSpace(draft.DriverName))
        {
            errors.Add(new ValidationError(nameof(ClaimDraft.DriverName), "Enter the driver's name."));
        }

        if (string.IsNullOrWhiteSpace(draft.DriverPhone))
        {
            errors.Add(new ValidationError(nameof(ClaimDraft.DriverPhone), "Enter the driver's phone number."));
        }

        if (draft.LicensingAuthority is null)
        {
            errors.Add(new ValidationError(nameof(ClaimDraft.LicensingAuthority), "Choose the driver's licensing authority."));
        }

        if (string.IsNullOrWhiteSpace(draft.BadgeNumber))
        {
            errors.Add(new ValidationError(nameof(ClaimDraft.BadgeNumber), "Enter the driver's badge number."));
        }

        if (draft.AccidentDate is null)
        {
            errors.Add(new ValidationError(nameof(ClaimDraft.AccidentDate), "Enter the accident date."));
        }
        else if (draft.AccidentDate > today)
        {
            errors.Add(new ValidationError(nameof(ClaimDraft.AccidentDate), "The accident date cannot be in the future."));
        }

        if (string.IsNullOrWhiteSpace(draft.AccidentLocation))
        {
            errors.Add(new ValidationError(nameof(ClaimDraft.AccidentLocation), "Enter the accident location."));
        }

        if (string.IsNullOrWhiteSpace(draft.ThirdPartyInsurer))
        {
            errors.Add(new ValidationError(nameof(ClaimDraft.ThirdPartyInsurer), "Enter the third-party insurer."));
        }

        return errors;
    }
}

/// <summary>
/// Offline, deterministic stub used for the demo. It reads labelled lines or comma/semicolon
/// separated "Label: value" pairs. It makes no network calls and invents nothing it cannot find.
/// </summary>
public sealed class DemoClaimExtractor : IClaimExtractor
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");

    private static readonly Regex KeyPattern = new(
        @"\b(?<key>driver(?:\s+name)?|phone(?:\s+number)?|licensing\s+authority|authority|badge(?:\s+number)?|accident\s+date|accident\s+location|date|location|third[-\s]?party\s+insurer|insurer)\s*:",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public string DisplayName => "Demo extraction";

    public ClaimDraft Extract(string callNote, DateOnly today)
    {
        var draft = new ClaimDraft { CallNote = callNote ?? string.Empty };
        if (string.IsNullOrWhiteSpace(callNote))
        {
            return draft;
        }

        foreach (var segment in callNote.Split(['\r', '\n', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            var matches = KeyPattern.Matches(segment);
            for (var i = 0; i < matches.Count; i++)
            {
                var match = matches[i];
                var valueStart = match.Index + match.Length;
                var valueEnd = i + 1 < matches.Count ? matches[i + 1].Index : segment.Length;
                var value = segment[valueStart..valueEnd].Trim().Trim(',', '.').Trim();
                Apply(draft, match.Groups["key"].Value, value, today);
            }
        }

        return draft;
    }

    private static void Apply(ClaimDraft draft, string rawKey, string value, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var key = Regex.Replace(rawKey.ToLowerInvariant(), @"\s+", " ").Trim();
        switch (key)
        {
            case "driver":
            case "driver name":
                draft.DriverName = value;
                break;
            case "phone":
            case "phone number":
                draft.DriverPhone = value;
                break;
            case "licensing authority":
            case "authority":
                if (Enum.TryParse<LicensingAuthority>(Regex.Replace(value, @"\s+", string.Empty), true, out var authority))
                {
                    draft.LicensingAuthority = authority;
                }

                break;
            case "badge":
            case "badge number":
                draft.BadgeNumber = value;
                break;
            case "accident date":
            case "date":
                draft.AccidentDate = ParseDate(value, today);
                break;
            case "accident location":
            case "location":
                draft.AccidentLocation = value;
                break;
            case "third-party insurer":
            case "third party insurer":
            case "insurer":
                draft.ThirdPartyInsurer = value;
                break;
        }
    }

    private static DateOnly? ParseDate(string value, DateOnly today)
    {
        if (value.Equals("today", StringComparison.OrdinalIgnoreCase))
        {
            return today;
        }

        if (value.Equals("yesterday", StringComparison.OrdinalIgnoreCase))
        {
            return today.AddDays(-1);
        }

        string[] exactFormats = ["dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "d MMMM yyyy", "dd MMMM yyyy", "d MMM yyyy"];
        if (DateOnly.TryParseExact(value, exactFormats, Uk, DateTimeStyles.None, out var exact))
        {
            return exact;
        }

        return DateOnly.TryParse(value, Uk, DateTimeStyles.None, out var parsed) ? parsed : null;
    }
}
