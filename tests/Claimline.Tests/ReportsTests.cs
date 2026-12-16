using Claimline.Core;

namespace Claimline.Tests;

public class ReportsTests
{
    private static readonly DateOnly Today = new(2026, 12, 16);

    private static Hire MakeHire(DateOnly start, DateOnly? end) => new()
    {
        StartDate = start,
        EndDate = end,
        DailyRate = 80m,
    };

    [Fact]
    public void Claim_age_is_whole_days_since_accident_and_never_negative()
    {
        Assert.Equal(0, ReportRules.ClaimAgeDays(Today, Today));
        Assert.Equal(1, ReportRules.ClaimAgeDays(Today.AddDays(-1), Today));
        Assert.Equal(0, ReportRules.ClaimAgeDays(Today.AddDays(3), Today));
    }

    [Theory]
    [InlineData(0, AgeBand.Days0To7)]
    [InlineData(7, AgeBand.Days0To7)]
    [InlineData(8, AgeBand.Days8To14)]
    [InlineData(14, AgeBand.Days8To14)]
    [InlineData(15, AgeBand.Days15To30)]
    [InlineData(30, AgeBand.Days15To30)]
    [InlineData(31, AgeBand.Days31Plus)]
    public void Age_band_boundaries(int ageDays, AgeBand expected)
    {
        Assert.Equal(expected, ReportRules.AgeBandForDays(ageDays));
        Assert.Equal(expected, ReportRules.AgeBandFor(Today.AddDays(-ageDays), Today));
    }

    [Fact]
    public void Days_over_expected_repair_counts_from_the_day_after_the_expected_date()
    {
        Assert.Equal(0, ReportRules.DaysOverExpectedRepair(null, Today));
        Assert.Equal(0, ReportRules.DaysOverExpectedRepair(Today, Today));
        Assert.Equal(0, ReportRules.DaysOverExpectedRepair(Today.AddDays(2), Today));
        Assert.Equal(1, ReportRules.DaysOverExpectedRepair(Today.AddDays(-1), Today));
        Assert.Equal(10, ReportRules.DaysOverExpectedRepair(Today.AddDays(-10), Today));
    }

    [Fact]
    public void Hire_exception_severity_uses_r10_and_repair_overdue()
    {
        var day14 = MakeHire(Today.AddDays(-13), null); // 14 days -> no warning
        var day15 = MakeHire(Today.AddDays(-14), null);
        var day29 = MakeHire(Today.AddDays(-28), null);
        var closed = MakeHire(Today.AddDays(-40), Today.AddDays(-10));

        Assert.Equal(HireExceptionSeverity.None, ReportRules.ExceptionSeverity(day14, Today, Today));
        Assert.Equal(HireExceptionSeverity.Warning, ReportRules.ExceptionSeverity(day15, null, Today));
        Assert.Equal(HireExceptionSeverity.Alert, ReportRules.ExceptionSeverity(day29, null, Today));
        Assert.Equal(HireExceptionSeverity.None, ReportRules.ExceptionSeverity(closed, Today.AddDays(-5), Today));
        Assert.Equal(HireExceptionSeverity.Warning, ReportRules.ExceptionSeverity(day14, Today.AddDays(-1), Today));
        Assert.Equal(HireExceptionSeverity.Alert, ReportRules.ExceptionSeverity(day29, Today.AddDays(-1), Today));
    }

    [Theory]
    [InlineData(-1, PlateExpiryStatus.Expired)]
    [InlineData(0, PlateExpiryStatus.Within30Days)]
    [InlineData(30, PlateExpiryStatus.Within30Days)]
    [InlineData(31, PlateExpiryStatus.Within60Days)]
    [InlineData(60, PlateExpiryStatus.Within60Days)]
    [InlineData(61, PlateExpiryStatus.Within90Days)]
    [InlineData(90, PlateExpiryStatus.Within90Days)]
    [InlineData(91, PlateExpiryStatus.Ok)]
    public void Plate_expiry_status_boundaries(int daysFromToday, PlateExpiryStatus expected)
    {
        Assert.Equal(expected, ReportRules.PlateStatus(Today.AddDays(daysFromToday), Today));
    }

    [Fact]
    public void Hire_overlap_days_count_both_ends_and_clip_to_the_window()
    {
        var windowStart = Today.AddDays(-29);
        var windowEnd = Today;

        // Hire fully inside the window: 10 days inclusive.
        Assert.Equal(10, ReportRules.HireOverlapDays(Today.AddDays(-15), Today.AddDays(-6), windowStart, windowEnd));
        // Hire straddling both window edges is clipped to the 30-day window.
        Assert.Equal(30, ReportRules.HireOverlapDays(Today.AddDays(-60), Today.AddDays(5), windowStart, windowEnd));
        // Open hire counts through the window end.
        Assert.Equal(30, ReportRules.HireOverlapDays(Today.AddDays(-40), null, windowStart, windowEnd));
        // Single day inside the window.
        Assert.Equal(1, ReportRules.HireOverlapDays(Today.AddDays(-1), Today.AddDays(-1), windowStart, windowEnd));
        // Finished before the window or starting after it.
        Assert.Equal(0, ReportRules.HireOverlapDays(Today.AddDays(-40), Today.AddDays(-30), windowStart, windowEnd));
        Assert.Equal(0, ReportRules.HireOverlapDays(Today.AddDays(1), null, windowStart, windowEnd));
        // Invalid window.
        Assert.Equal(0, ReportRules.HireOverlapDays(Today, null, Today, Today.AddDays(-1)));
    }

    [Fact]
    public void Utilisation_percent_handles_empty_fleet_and_rounds_to_one_decimal()
    {
        Assert.Equal(0m, ReportRules.UtilisationPercent(0, 0, 30));
        Assert.Equal(0m, ReportRules.UtilisationPercent(5, 10, 0));
        Assert.Equal(10m, ReportRules.UtilisationPercent(30, 10, 30));
        Assert.Equal(16.7m, ReportRules.UtilisationPercent(50, 10, 30));
    }

    [Fact]
    public void Liability_acceptance_rate_uses_decided_claims_only()
    {
        Assert.Equal(0m, ReportRules.LiabilityAcceptanceRate(0, 0));
        Assert.Equal(100m, ReportRules.LiabilityAcceptanceRate(3, 0));
        Assert.Equal(75m, ReportRules.LiabilityAcceptanceRate(3, 1));
        Assert.Equal(33.3m, ReportRules.LiabilityAcceptanceRate(1, 2));
    }

    [Fact]
    public void Average_hire_days_counts_open_hires_to_today_and_rounds()
    {
        Assert.Equal(0m, ReportRules.AverageHireDays([], Today));

        var closed = MakeHire(Today.AddDays(-5), Today.AddDays(-2)); // 4 days
        var open = MakeHire(Today.AddDays(-2), null); // 3 days
        Assert.Equal(3.5m, ReportRules.AverageHireDays([closed, open], Today));
    }
}
