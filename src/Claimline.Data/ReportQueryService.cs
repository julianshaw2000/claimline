using Claimline.Core;
using Microsoft.EntityFrameworkCore;

namespace Claimline.Data;

public sealed class ReportQueryService(IDbContextFactory<ClaimlineDbContext> factory, TimeProvider timeProvider)
{
    private DateOnly Today => DateOnly.FromDateTime(timeProvider.GetLocalNow().DateTime);

    public async Task<HireExceptionsReport> GetHireExceptionsAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var today = Today;
        var claims = await db.Claims
            .AsNoTracking()
            .Include(c => c.Driver)
            .Include(c => c.Hires).ThenInclude(h => h.Vehicle)
            .Include(c => c.Tasks)
            .Where(c => c.Status != ClaimStatus.Invoiced && c.Status != ClaimStatus.Rejected)
            .ToListAsync(ct);

        var rows = new List<HireExceptionRow>();
        foreach (var claim in claims)
        {
            foreach (var hire in claim.Hires.Where(h => h.EndDate is null))
            {
                var days = HireCalculator.HireDays(hire, today);
                rows.Add(new HireExceptionRow(
                    claim.Id,
                    claim.Reference,
                    claim.Driver.Name,
                    claim.Driver.LicensingAuthority,
                    hire.Vehicle.Registration,
                    hire.StartDate,
                    days,
                    hire.DailyRate,
                    HireCalculator.Charge(hire, today),
                    HireCalculator.PeriodLevel(days),
                    ReportRules.ExceptionSeverity(hire, claim.ExpectedRepairDate, today),
                    claim.ExpectedRepairDate,
                    ReportRules.DaysOverExpectedRepair(claim.ExpectedRepairDate, today),
                    claim.RepairStatus,
                    claim.Tasks.Count(t => t.CompletedDate is null && t.DueDate < today)));
            }
        }

        return new HireExceptionsReport
        {
            AsOf = today,
            Rows = rows
                .OrderByDescending(r => r.Severity)
                .ThenByDescending(r => r.Days)
                .ThenBy(r => r.Reference)
                .ToList(),
        };
    }

    public async Task<ExposureReport> GetExposureAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var today = Today;
        var claims = await db.Claims
            .AsNoTracking()
            .Include(c => c.Driver)
            .Include(c => c.Hires)
            .ToListAsync(ct);

        var openClaims = claims.Where(ClaimWorkflow.IsOpen).ToList();
        var closedClaims = claims.Where(c => !ClaimWorkflow.IsOpen(c)).ToList();
        var openHires = openClaims.SelectMany(c => c.Hires.Where(h => h.EndDate is null)).ToList();

        ExposureBreakdownRow Breakdown(string label, IEnumerable<Claim> group)
        {
            var list = group.ToList();
            var hires = list.SelectMany(c => c.Hires).ToList();
            var open = hires.Where(h => h.EndDate is null).ToList();
            return new ExposureBreakdownRow(
                label,
                list.Count,
                open.Count,
                hires.Sum(h => HireCalculator.Charge(h, today)),
                open.Sum(h => h.DailyRate));
        }

        ClaimStatus[] openStatuses =
            [ClaimStatus.New, ClaimStatus.LiabilityReview, ClaimStatus.OnHire, ClaimStatus.HireEnded];

        var byStatus = openStatuses
            .Select(s => Breakdown(s.ToDisplayText(), openClaims.Where(c => c.Status == s)))
            .ToList();

        var byAuthority = Enum.GetValues<LicensingAuthority>()
            .Select(a => Breakdown(a.ToDisplayText(), openClaims.Where(c => c.Driver.LicensingAuthority == a)))
            .ToList();

        var byInsurer = openClaims
            .GroupBy(c => string.IsNullOrWhiteSpace(c.ThirdPartyInsurer) ? "(Unspecified)" : c.ThirdPartyInsurer.Trim(), StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => Breakdown(g.Key, g))
            .ToList();

        return new ExposureReport
        {
            AsOf = today,
            OpenClaims = openClaims.Count,
            OpenHires = openHires.Count,
            AccruedCharges = openClaims.SelectMany(c => c.Hires).Sum(h => HireCalculator.Charge(h, today)),
            DailyRunRate = openHires.Sum(h => h.DailyRate),
            ClosedClaimsCharges = closedClaims.SelectMany(c => c.Hires).Sum(h => HireCalculator.Charge(h, today)),
            ByStatus = byStatus,
            ByAuthority = byAuthority,
            ByInsurer = byInsurer,
        };
    }

    public async Task<PipelineReport> GetPipelineAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var today = Today;
        var claims = await db.Claims.AsNoTracking().ToListAsync(ct);
        var openClaims = claims.Where(ClaimWorkflow.IsOpen).ToList();

        var byStatus = Enum.GetValues<ClaimStatus>()
            .Select(status =>
            {
                var count = claims.Count(c => c.Status == status);
                return new PipelineStatusRow(status, count, ReportRules.Percentage(count, claims.Count));
            })
            .ToList();

        var byLiability = Enum.GetValues<LiabilityStatus>()
            .Select(liability =>
            {
                var count = claims.Count(c => c.Liability == liability);
                return new PipelineLiabilityRow(liability, count, ReportRules.Percentage(count, claims.Count));
            })
            .ToList();

        var byAgeBand = Enum.GetValues<AgeBand>()
            .Select(band =>
            {
                var count = openClaims.Count(c => ReportRules.AgeBandFor(c.AccidentDate, today) == band);
                return new PipelineAgeBandRow(band, count, ReportRules.Percentage(count, openClaims.Count));
            })
            .ToList();

        return new PipelineReport
        {
            AsOf = today,
            TotalClaims = claims.Count,
            OpenClaims = openClaims.Count,
            ClosedClaims = claims.Count - openClaims.Count,
            ByStatus = byStatus,
            ByLiability = byLiability,
            OpenByAgeBand = byAgeBand,
        };
    }

    public async Task<FleetReport> GetFleetReportAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var today = Today;
        var periodDays = ReportRules.UtilisationWindowDays;
        var periodEnd = today;
        var periodStart = today.AddDays(-(periodDays - 1));

        var vehicles = await db.Vehicles
            .AsNoTracking()
            .Include(v => v.Hires).ThenInclude(h => h.Claim).ThenInclude(c => c.Driver)
            .OrderBy(v => v.Registration)
            .ToListAsync(ct);

        var rows = vehicles
            .Select(v =>
            {
                var current = v.Hires.FirstOrDefault(h => ClaimQueryService.Covers(h, today));
                var daysInPeriod = v.Hires.Sum(h => ReportRules.HireOverlapDays(h, periodStart, periodEnd));
                return new FleetReportVehicleRow(
                    v.Id,
                    v.Registration,
                    v.Class,
                    v.LicensingAuthority,
                    v.PlateExpiry,
                    ReportRules.PlateStatus(v.PlateExpiry, today),
                    v.DailyRate,
                    v.MotStatus,
                    v.TaxStatus,
                    current is not null,
                    current?.ClaimId,
                    current?.Claim.Reference,
                    current?.Claim.Driver.Name,
                    daysInPeriod);
            })
            .ToList();

        var fleetSize = rows.Count;
        var onHireToday = rows.Count(r => r.OnHireToday);
        var vehicleDays = rows.Sum(r => r.DaysOnHireInPeriod);

        return new FleetReport
        {
            AsOf = today,
            PeriodDays = periodDays,
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            FleetSize = fleetSize,
            VehiclesOnHireToday = onHireToday,
            UtilisationTodayPercent = ReportRules.UtilisationPercent(onHireToday, fleetSize, 1),
            VehicleDaysInPeriod = vehicleDays,
            PeriodUtilisationPercent = ReportRules.UtilisationPercent(vehicleDays, fleetSize, periodDays),
            Vehicles = rows,
        };
    }

    public async Task<InsurerScorecardReport> GetInsurerScorecardAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var today = Today;
        var claims = await db.Claims
            .AsNoTracking()
            .Include(c => c.Hires)
            .ToListAsync(ct);

        var rows = claims
            .GroupBy(c => string.IsNullOrWhiteSpace(c.ThirdPartyInsurer) ? "(Unspecified)" : c.ThirdPartyInsurer.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var list = g.ToList();
                var open = list.Where(ClaimWorkflow.IsOpen).ToList();
                var closed = list.Where(c => !ClaimWorkflow.IsOpen(c)).ToList();
                var accepted = list.Count(c => c.Liability == LiabilityStatus.Accepted);
                var rejected = list.Count(c => c.Liability == LiabilityStatus.Rejected);
                var pending = list.Count(c => c.Liability == LiabilityStatus.Pending);
                var allHires = list.SelectMany(c => c.Hires).ToList();
                var exceptions = open.Count(c => c.Hires.Any(h =>
                    h.EndDate is null && ReportRules.IsHireException(h, c.ExpectedRepairDate, today)));

                return new InsurerScorecardRow(
                    g.Key,
                    list.Count,
                    open.Count,
                    closed.Count,
                    accepted,
                    rejected,
                    pending,
                    ReportRules.LiabilityAcceptanceRate(accepted, rejected),
                    ReportRules.AverageHireDays(allHires, today),
                    open.SelectMany(c => c.Hires).Sum(h => HireCalculator.Charge(h, today)),
                    closed.SelectMany(c => c.Hires).Sum(h => HireCalculator.Charge(h, today)),
                    exceptions,
                    ReportRules.Percentage(exceptions, open.Count),
                    list.Count(c => c.Status == ClaimStatus.HireEnded));
            })
            .OrderByDescending(r => r.ClaimCount)
            .ThenBy(r => r.Insurer, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new InsurerScorecardReport
        {
            AsOf = today,
            Rows = rows,
        };
    }
}
