namespace Claimline.Core;

public enum AgeBand
{
    Days0To7,
    Days8To14,
    Days15To30,
    Days31Plus,
}

public enum PlateExpiryStatus
{
    Ok,
    Within90Days,
    Within60Days,
    Within30Days,
    Expired,
}

public enum HireExceptionSeverity
{
    None,
    Warning,
    Alert,
}

public static class ReportRules
{
    public const int UtilisationWindowDays = 30;

    public static int ClaimAgeDays(DateOnly accidentDate, DateOnly today) =>
        Math.Max(0, today.DayNumber - accidentDate.DayNumber);

    public static AgeBand AgeBandFor(DateOnly accidentDate, DateOnly today) =>
        AgeBandForDays(ClaimAgeDays(accidentDate, today));

    public static AgeBand AgeBandForDays(int ageDays)
    {
        var days = Math.Max(0, ageDays);
        return days <= 7 ? AgeBand.Days0To7
            : days <= 14 ? AgeBand.Days8To14
            : days <= 30 ? AgeBand.Days15To30
            : AgeBand.Days31Plus;
    }

    public static int DaysOverExpectedRepair(DateOnly? expectedRepairDate, DateOnly today) =>
        expectedRepairDate is DateOnly expected && expected < today
            ? today.DayNumber - expected.DayNumber
            : 0;

    public static HireExceptionSeverity ExceptionSeverity(Hire hire, DateOnly? expectedRepairDate, DateOnly today)
    {
        if (hire.EndDate is not null)
        {
            return Claimline.Core.HireExceptionSeverity.None;
        }

        var period = HireCalculator.PeriodLevel(HireCalculator.HireDays(hire, today));
        var repairOverdue = DaysOverExpectedRepair(expectedRepairDate, today) > 0;

        if (period == HirePeriodLevel.Alert)
        {
            return Claimline.Core.HireExceptionSeverity.Alert;
        }

        return period == HirePeriodLevel.Warning || repairOverdue
            ? Claimline.Core.HireExceptionSeverity.Warning
            : Claimline.Core.HireExceptionSeverity.None;
    }

    public static bool IsHireException(Hire hire, DateOnly? expectedRepairDate, DateOnly today) =>
        ExceptionSeverity(hire, expectedRepairDate, today) != Claimline.Core.HireExceptionSeverity.None;

    public static int HireOverlapDays(Hire hire, DateOnly windowStart, DateOnly windowEnd) =>
        HireOverlapDays(hire.StartDate, hire.EndDate, windowStart, windowEnd);

    public static int HireOverlapDays(DateOnly hireStart, DateOnly? hireEnd, DateOnly windowStart, DateOnly windowEnd)
    {
        if (windowEnd < windowStart)
        {
            return 0;
        }

        var start = hireStart > windowStart ? hireStart : windowStart;
        var hireEndOrWindow = hireEnd ?? windowEnd;
        var end = hireEndOrWindow < windowEnd ? hireEndOrWindow : windowEnd;
        return end < start ? 0 : end.DayNumber - start.DayNumber + 1;
    }

    public static decimal UtilisationPercent(int vehicleDaysOnHire, int fleetSize, int periodDays) =>
        fleetSize <= 0 || periodDays <= 0
            ? 0m
            : Math.Round(100m * vehicleDaysOnHire / (fleetSize * periodDays), 1, MidpointRounding.AwayFromZero);

    public static decimal Percentage(int numerator, int denominator) =>
        denominator <= 0
            ? 0m
            : Math.Round(100m * numerator / denominator, 1, MidpointRounding.AwayFromZero);

    public static decimal LiabilityAcceptanceRate(int accepted, int rejected) =>
        Percentage(accepted, accepted + rejected);

    public static PlateExpiryStatus PlateStatus(DateOnly plateExpiry, DateOnly today)
    {
        if (plateExpiry < today)
        {
            return Claimline.Core.PlateExpiryStatus.Expired;
        }

        var days = plateExpiry.DayNumber - today.DayNumber;
        return days <= 30 ? Claimline.Core.PlateExpiryStatus.Within30Days
            : days <= 60 ? Claimline.Core.PlateExpiryStatus.Within60Days
            : days <= 90 ? Claimline.Core.PlateExpiryStatus.Within90Days
            : Claimline.Core.PlateExpiryStatus.Ok;
    }

    public static decimal AverageHireDays(IEnumerable<Hire> hires, DateOnly today)
    {
        var days = hires.Select(h => HireCalculator.HireDays(h, today)).ToList();
        return days.Count == 0
            ? 0m
            : Math.Round(days.Sum() / (decimal)days.Count, 1, MidpointRounding.AwayFromZero);
    }
}

public static class ReportDisplayText
{
    public static string ToDisplayText(this AgeBand band) => band switch
    {
        AgeBand.Days0To7 => "0-7 days",
        AgeBand.Days8To14 => "8-14 days",
        AgeBand.Days15To30 => "15-30 days",
        AgeBand.Days31Plus => "31+ days",
        _ => band.ToString(),
    };

    public static string ToDisplayText(this PlateExpiryStatus status) => status switch
    {
        PlateExpiryStatus.Ok => "OK",
        PlateExpiryStatus.Within90Days => "Expires within 90 days",
        PlateExpiryStatus.Within60Days => "Expires within 60 days",
        PlateExpiryStatus.Within30Days => "Expires within 30 days",
        PlateExpiryStatus.Expired => "Expired",
        _ => status.ToString(),
    };

    public static string ToDisplayText(this HireExceptionSeverity severity) => severity switch
    {
        HireExceptionSeverity.Warning => "Warning",
        HireExceptionSeverity.Alert => "Alert",
        _ => "Normal",
    };
}
