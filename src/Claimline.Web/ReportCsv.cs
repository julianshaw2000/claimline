using System.Globalization;
using Claimline.Core;
using Claimline.Data;

namespace Claimline.Web;

public static class ReportCsv
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static string Date(DateOnly value) => value.ToString("dd/MM/yyyy", Uk);
    private static string Date(DateOnly? value) => value is DateOnly date ? Date(date) : string.Empty;
    private static string Money(decimal value) => value.ToString("0.00", Invariant);
    private static string OneDecimal(decimal value) => value.ToString("0.0", Invariant);

    private static string Escape(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Any(c => c is ',' or '"' or '\r' or '\n') || (text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]))))
        {
            return $"\"{text.Replace("\"", "\"\"")}\"";
        }

        return text;
    }

    private static string Line(params string?[] cells) => string.Join(",", cells.Select(Escape));
    private static string Join(params string?[] lines) => string.Join("\r\n", lines) + "\r\n";

    public static string ForHireExceptions(HireExceptionsReport report)
    {
        var lines = new List<string>
        {
            Line("As of", Date(report.AsOf)),
            Line("Open hires", report.OpenHireCount.ToString(Invariant)),
            Line("Warnings", report.WarningCount.ToString(Invariant)),
            Line("Alerts", report.AlertCount.ToString(Invariant)),
            Line("Repair overdue", report.RepairOverdueCount.ToString(Invariant)),
            string.Empty,
            Line("Claim", "Driver", "Authority", "Vehicle", "Hire start", "Days", "Daily rate", "Accrued charge", "R10 level", "Exception", "Expected repair date", "Days over expected repair", "Repair status", "Overdue tasks"),
        };

        foreach (var row in report.Rows)
        {
            lines.Add(Line(
                row.Reference,
                row.DriverName,
                row.Authority.ToDisplayText(),
                row.VehicleRegistration,
                Date(row.HireStart),
                row.Days.ToString(Invariant),
                Money(row.DailyRate),
                Money(row.AccruedCharge),
                row.PeriodLevel.ToDisplayText(),
                row.Severity.ToDisplayText(),
                Date(row.ExpectedRepairDate),
                row.DaysOverExpectedRepair.ToString(Invariant),
                row.RepairStatus.ToDisplayText(),
                row.OverdueTaskCount.ToString(Invariant)));
        }

        return Join([.. lines]);
    }

    public static string ForExposure(ExposureReport report)
    {
        var lines = new List<string>
        {
            Line("Report", "Accrued charges and exposure"),
            Line("As of", Date(report.AsOf)),
            string.Empty,
            Line("Metric", "Value"),
            Line("Open claims", report.OpenClaims.ToString(Invariant)),
            Line("Open hires", report.OpenHires.ToString(Invariant)),
            Line("Accrued charges", Money(report.AccruedCharges)),
            Line("Open-hire daily run-rate", Money(report.DailyRunRate)),
            Line("Closed claims charges", Money(report.ClosedClaimsCharges)),
            string.Empty,
            Line("Breakdown", "Label", "Open claims", "Open hires", "Accrued charges", "Daily run-rate"),
        };

        static IEnumerable<string> BreakdownLines(string group, IEnumerable<ExposureBreakdownRow> rows) =>
            rows.Select(row => Line(
                group,
                row.Label,
                row.OpenClaims.ToString(Invariant),
                row.OpenHires.ToString(Invariant),
                Money(row.AccruedCharges),
                Money(row.DailyRunRate)));

        lines.AddRange(BreakdownLines("Claim status", report.ByStatus));
        lines.AddRange(BreakdownLines("Licensing authority", report.ByAuthority));
        lines.AddRange(BreakdownLines("Insurer", report.ByInsurer));
        return Join([.. lines]);
    }

    public static string ForPipeline(PipelineReport report)
    {
        var lines = new List<string>
        {
            Line("Report", "Claims pipeline and ageing"),
            Line("As of", Date(report.AsOf)),
            string.Empty,
            Line("Metric", "Value"),
            Line("Total claims", report.TotalClaims.ToString(Invariant)),
            Line("Open claims", report.OpenClaims.ToString(Invariant)),
            Line("Closed claims", report.ClosedClaims.ToString(Invariant)),
            string.Empty,
            Line("Claims by status", "Status", "Count", "Percentage"),
        };

        lines.AddRange(report.ByStatus.Select(row => Line(
            "Claims by status",
            row.Status.ToDisplayText(),
            row.Count.ToString(Invariant),
            OneDecimal(row.Percentage))));

        lines.Add(Line("Claims by liability", "Liability", "Count", "Percentage"));
        lines.AddRange(report.ByLiability.Select(row => Line(
            "Claims by liability",
            row.Liability.ToDisplayText(),
            row.Count.ToString(Invariant),
            OneDecimal(row.Percentage))));

        lines.Add(Line("Open claims by age band", "Age band", "Count", "Percentage"));
        lines.AddRange(report.OpenByAgeBand.Select(row => Line(
            "Open claims by age band",
            row.Band.ToDisplayText(),
            row.Count.ToString(Invariant),
            OneDecimal(row.Percentage))));

        return Join([.. lines]);
    }

    public static string ForFleet(FleetReport report)
    {
        var lines = new List<string>
        {
            Line("Report", "Fleet utilisation and compliance"),
            Line("As of", Date(report.AsOf)),
            Line("Period start", Date(report.PeriodStart)),
            Line("Period end", Date(report.PeriodEnd)),
            Line("Period days", report.PeriodDays.ToString(Invariant)),
            string.Empty,
            Line("Metric", "Value"),
            Line("Fleet size", report.FleetSize.ToString(Invariant)),
            Line("Vehicles on hire today", report.VehiclesOnHireToday.ToString(Invariant)),
            Line("Utilisation today (%)", OneDecimal(report.UtilisationTodayPercent)),
            Line("Vehicle-days in period", report.VehicleDaysInPeriod.ToString(Invariant)),
            Line("Period utilisation (%)", OneDecimal(report.PeriodUtilisationPercent)),
            string.Empty,
            Line("Vehicle", "Class", "Authority", "Plate expiry", "Plate status", "Daily rate", "Availability", "Current claim", "Driver", "Days on hire in period", "MOT", "Tax"),
        };

        foreach (var row in report.Vehicles)
        {
            lines.Add(Line(
                row.Registration,
                row.Class.ToDisplayText(),
                row.Authority.ToDisplayText(),
                Date(row.PlateExpiry),
                row.PlateStatus.ToDisplayText(),
                Money(row.DailyRate),
                row.OnHireToday ? "On hire" : "Available",
                row.CurrentClaimReference,
                row.CurrentDriverName,
                row.DaysOnHireInPeriod.ToString(Invariant),
                row.MotStatus.ToDisplayText(),
                row.TaxStatus.ToDisplayText()));
        }

        return Join([.. lines]);
    }

    public static string ForInsurers(InsurerScorecardReport report)
    {
        var lines = new List<string>
        {
            Line("Report", "Insurer scorecard"),
            Line("As of", Date(report.AsOf)),
            string.Empty,
            Line("Insurer", "Claims", "Open", "Closed", "Accepted", "Rejected", "Pending", "Acceptance rate (%)", "Average hire days", "Accrued charges", "Closed claims charges", "Exceptions", "Exception rate (%)", "Awaiting payment pack"),
        };

        foreach (var row in report.Rows)
        {
            lines.Add(Line(
                row.Insurer,
                row.ClaimCount.ToString(Invariant),
                row.OpenClaims.ToString(Invariant),
                row.ClosedClaims.ToString(Invariant),
                row.Accepted.ToString(Invariant),
                row.Rejected.ToString(Invariant),
                row.Pending.ToString(Invariant),
                OneDecimal(row.AcceptanceRate),
                OneDecimal(row.AverageHireDays),
                Money(row.AccruedCharges),
                Money(row.ClosedClaimsCharges),
                row.Exceptions.ToString(Invariant),
                OneDecimal(row.ExceptionRate),
                row.AwaitingPaymentPack.ToString(Invariant)));
        }

        return Join([.. lines]);
    }
}
