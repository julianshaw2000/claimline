using Claimline.Core;

namespace Claimline.Data;

public sealed record ClaimGridRequest
{
    public int Skip { get; init; }
    public int Top { get; init; } = 10;
    public string? OrderBy { get; init; }
    public bool OrderDescending { get; init; }
    public string? Search { get; init; }
    public ClaimStatus? Status { get; init; }
    public LiabilityStatus? Liability { get; init; }
}

public sealed record ClaimListItem(
    int Id,
    string Reference,
    string DriverName,
    ClaimStatus Status,
    LiabilityStatus Liability,
    DateOnly AccidentDate,
    string AccidentLocation,
    string ThirdPartyInsurer);

public sealed class ClaimGridResult
{
    public int Count { get; init; }
    public IReadOnlyList<ClaimListItem> Items { get; init; } = [];
}

public sealed record OverdueTaskItem(int ClaimId, string ClaimReference, string Title, DateOnly DueDate);

public sealed record HireAlertItem(
    int ClaimId,
    string ClaimReference,
    string Registration,
    string DriverName,
    DateOnly StartDate,
    int Days,
    HirePeriodLevel Level,
    decimal Charge);

public sealed class DashboardData
{
    public int OpenClaims { get; init; }
    public int VehiclesOnHire { get; init; }
    public decimal AccruedCharges { get; init; }
    public int OverdueTaskCount { get; init; }
    public IReadOnlyList<OverdueTaskItem> OverdueTasks { get; init; } = [];
    public IReadOnlyList<HireAlertItem> HireAlerts { get; init; } = [];
}

public sealed record FleetVehicleItem(
    int Id,
    string Registration,
    VehicleClass Class,
    LicensingAuthority Authority,
    DateOnly PlateExpiry,
    bool PlateExpired,
    bool PlateExpiringSoon,
    decimal DailyRate,
    VehicleCheckStatus MotStatus,
    VehicleCheckStatus TaxStatus,
    bool OnHireToday,
    string? CurrentHireClaimReference,
    string? CurrentHireDriverName);

public sealed class FleetData
{
    public IReadOnlyList<FleetVehicleItem> Vehicles { get; init; } = [];
    public int VehiclesOnHireToday { get; init; }
    public int FleetSize { get; init; }
    public decimal UtilisationPercent =>
        FleetSize == 0 ? 0m : Math.Round(100m * VehiclesOnHireToday / FleetSize, 1);
}
