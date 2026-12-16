using Claimline.Core;
using Microsoft.EntityFrameworkCore;

namespace Claimline.Data;

public sealed class ClaimQueryService(IDbContextFactory<ClaimlineDbContext> factory, TimeProvider timeProvider)
{
    public DateOnly Today => DateOnly.FromDateTime(timeProvider.GetLocalNow().DateTime);

    public async Task<ClaimGridResult> GetClaimsAsync(ClaimGridRequest request, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.Claims.AsNoTracking().Include(c => c.Driver).AsQueryable();

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim().ToLower();
            query = query.Where(c =>
                c.Reference.ToLower().Contains(term) ||
                c.Driver.Name.ToLower().Contains(term) ||
                c.ThirdPartyInsurer.ToLower().Contains(term) ||
                c.AccidentLocation.ToLower().Contains(term));
        }

        if (request.Status is ClaimStatus status)
        {
            query = query.Where(c => c.Status == status);
        }

        if (request.Liability is LiabilityStatus liability)
        {
            query = query.Where(c => c.Liability == liability);
        }

        var count = await query.CountAsync(ct);

        query = (request.OrderBy?.ToLowerInvariant(), request.OrderDescending) switch
        {
            ("status", false) => query.OrderBy(c => c.Status).ThenBy(c => c.Reference),
            ("status", true) => query.OrderByDescending(c => c.Status).ThenBy(c => c.Reference),
            ("liability", false) => query.OrderBy(c => c.Liability).ThenBy(c => c.Reference),
            ("liability", true) => query.OrderByDescending(c => c.Liability).ThenBy(c => c.Reference),
            ("accidentdate", false) => query.OrderBy(c => c.AccidentDate).ThenBy(c => c.Reference),
            ("accidentdate", true) => query.OrderByDescending(c => c.AccidentDate).ThenBy(c => c.Reference),
            ("drivername", false) => query.OrderBy(c => c.Driver.Name).ThenBy(c => c.Reference),
            ("drivername", true) => query.OrderByDescending(c => c.Driver.Name).ThenBy(c => c.Reference),
            ("thirdpartyinsurer", false) => query.OrderBy(c => c.ThirdPartyInsurer).ThenBy(c => c.Reference),
            ("thirdpartyinsurer", true) => query.OrderByDescending(c => c.ThirdPartyInsurer).ThenBy(c => c.Reference),
            (_, true) => query.OrderByDescending(c => c.Reference),
            _ => query.OrderBy(c => c.Reference),
        };

        var take = request.Top <= 0 ? 10 : request.Top;
        var items = await query
            .Skip(Math.Max(0, request.Skip))
            .Take(take)
            .Select(c => new ClaimListItem(
                c.Id,
                c.Reference,
                c.Driver.Name,
                c.Status,
                c.Liability,
                c.AccidentDate,
                c.AccidentLocation,
                c.ThirdPartyInsurer))
            .ToListAsync(ct);

        return new ClaimGridResult { Count = count, Items = items };
    }

    public async Task<Claim?> GetClaimAsync(int id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Claims
            .AsNoTracking()
            .Include(c => c.Driver)
            .Include(c => c.Hires).ThenInclude(h => h.Vehicle)
            .Include(c => c.Events)
            .Include(c => c.Tasks)
            .FirstOrDefaultAsync(c => c.Id == id, ct);
    }

    public async Task<IReadOnlyList<Vehicle>> GetVehiclesAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Vehicles.AsNoTracking().OrderBy(v => v.Registration).ToListAsync(ct);
    }

    public async Task<DashboardData> GetDashboardAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var claims = await db.Claims
            .AsNoTracking()
            .Include(c => c.Driver)
            .Include(c => c.Hires).ThenInclude(h => h.Vehicle)
            .Include(c => c.Tasks)
            .ToListAsync(ct);

        var today = Today;
        var openClaims = claims.Where(ClaimWorkflow.IsOpen).ToList();
        var activeHires = claims
            .SelectMany(c => c.Hires.Where(h => Covers(h, today)).Select(h => new { Claim = c, Hire = h }))
            .ToList();

        var overdueTasks = claims
            .SelectMany(c => c.Tasks
                .Where(t => t.CompletedDate is null && t.DueDate < today)
                .Select(t => new OverdueTaskItem(c.Id, c.Reference, t.Title, t.DueDate)))
            .OrderBy(t => t.DueDate)
            .ThenBy(t => t.ClaimReference)
            .ToList();

        var alerts = openClaims
            .SelectMany(c => c.Hires
                .Where(h => h.EndDate is null)
                .Select(h =>
                {
                    var days = HireCalculator.HireDays(h, today);
                    return new HireAlertItem(
                        c.Id,
                        c.Reference,
                        h.Vehicle.Registration,
                        c.Driver.Name,
                        h.StartDate,
                        days,
                        HireCalculator.PeriodLevel(days),
                        HireCalculator.Charge(h, today));
                }))
            .Where(a => a.Level != HirePeriodLevel.None)
            .OrderByDescending(a => a.Level)
            .ThenByDescending(a => a.Days)
            .ToList();

        return new DashboardData
        {
            OpenClaims = openClaims.Count,
            VehiclesOnHire = activeHires.Select(x => x.Hire.VehicleId).Distinct().Count(),
            AccruedCharges = openClaims.SelectMany(c => c.Hires).Sum(h => HireCalculator.Charge(h, today)),
            OverdueTaskCount = overdueTasks.Count,
            OverdueTasks = overdueTasks,
            HireAlerts = alerts,
        };
    }

    public async Task<FleetData> GetFleetAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var vehicles = await db.Vehicles
            .AsNoTracking()
            .Include(v => v.Hires).ThenInclude(h => h.Claim).ThenInclude(c => c.Driver)
            .OrderBy(v => v.Registration)
            .ToListAsync(ct);

        var today = Today;
        var soonLimit = today.AddDays(30);
        var items = vehicles.Select(v =>
        {
            var current = v.Hires.FirstOrDefault(h => Covers(h, today));
            return new FleetVehicleItem(
                v.Id,
                v.Registration,
                v.Class,
                v.LicensingAuthority,
                v.PlateExpiry,
                PlateExpired: v.PlateExpiry < today,
                PlateExpiringSoon: v.PlateExpiry >= today && v.PlateExpiry <= soonLimit,
                v.DailyRate,
                v.MotStatus,
                v.TaxStatus,
                OnHireToday: current is not null,
                current?.Claim.Reference,
                current?.Claim.Driver.Name);
        }).ToList();

        return new FleetData
        {
            Vehicles = items,
            VehiclesOnHireToday = items.Count(v => v.OnHireToday),
            FleetSize = items.Count,
        };
    }

    public async Task<IReadOnlyList<Hire>> GetHiresForCalendarAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Hires
            .AsNoTracking()
            .Include(h => h.Claim).ThenInclude(c => c.Driver)
            .Include(h => h.Vehicle)
            .OrderBy(h => h.StartDate)
            .ToListAsync(ct);
    }

    public static bool Covers(Hire hire, DateOnly day) =>
        hire.StartDate <= day && (hire.EndDate is null || hire.EndDate >= day);
}
