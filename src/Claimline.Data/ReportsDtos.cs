using Claimline.Core;

namespace Claimline.Data;

public sealed record HireExceptionRow(
    int ClaimId,
    string Reference,
    string DriverName,
    LicensingAuthority Authority,
    string VehicleRegistration,
    DateOnly HireStart,
    int Days,
    decimal DailyRate,
    decimal AccruedCharge,
    HirePeriodLevel PeriodLevel,
    HireExceptionSeverity Severity,
    DateOnly? ExpectedRepairDate,
    int DaysOverExpectedRepair,
    RepairStatus RepairStatus,
    int OverdueTaskCount);

public sealed class HireExceptionsReport
{
    public DateOnly AsOf { get; init; }
    public IReadOnlyList<HireExceptionRow> Rows { get; init; } = [];
    public int OpenHireCount => Rows.Count;
    public int WarningCount => Rows.Count(r => r.Severity == HireExceptionSeverity.Warning);
    public int AlertCount => Rows.Count(r => r.Severity == HireExceptionSeverity.Alert);
    public int RepairOverdueCount => Rows.Count(r => r.DaysOverExpectedRepair > 0);
}

public sealed record ExposureBreakdownRow(
    string Label,
    int OpenClaims,
    int OpenHires,
    decimal AccruedCharges,
    decimal DailyRunRate);

public sealed class ExposureReport
{
    public DateOnly AsOf { get; init; }
    public int OpenClaims { get; init; }
    public int OpenHires { get; init; }
    public decimal AccruedCharges { get; init; }
    public decimal DailyRunRate { get; init; }
    public decimal ClosedClaimsCharges { get; init; }
    public IReadOnlyList<ExposureBreakdownRow> ByStatus { get; init; } = [];
    public IReadOnlyList<ExposureBreakdownRow> ByAuthority { get; init; } = [];
    public IReadOnlyList<ExposureBreakdownRow> ByInsurer { get; init; } = [];
}

public sealed record PipelineStatusRow(ClaimStatus Status, int Count, decimal Percentage);

public sealed record PipelineLiabilityRow(LiabilityStatus Liability, int Count, decimal Percentage);

public sealed record PipelineAgeBandRow(AgeBand Band, int Count, decimal Percentage);

public sealed class PipelineReport
{
    public DateOnly AsOf { get; init; }
    public int TotalClaims { get; init; }
    public int OpenClaims { get; init; }
    public int ClosedClaims { get; init; }
    public IReadOnlyList<PipelineStatusRow> ByStatus { get; init; } = [];
    public IReadOnlyList<PipelineLiabilityRow> ByLiability { get; init; } = [];
    public IReadOnlyList<PipelineAgeBandRow> OpenByAgeBand { get; init; } = [];
}

public sealed record FleetReportVehicleRow(
    int VehicleId,
    string Registration,
    VehicleClass Class,
    LicensingAuthority Authority,
    DateOnly PlateExpiry,
    PlateExpiryStatus PlateStatus,
    decimal DailyRate,
    VehicleCheckStatus MotStatus,
    VehicleCheckStatus TaxStatus,
    bool OnHireToday,
    int? CurrentClaimId,
    string? CurrentClaimReference,
    string? CurrentDriverName,
    int DaysOnHireInPeriod);

public sealed class FleetReport
{
    public DateOnly AsOf { get; init; }
    public int PeriodDays { get; init; }
    public DateOnly PeriodStart { get; init; }
    public DateOnly PeriodEnd { get; init; }
    public int FleetSize { get; init; }
    public int VehiclesOnHireToday { get; init; }
    public decimal UtilisationTodayPercent { get; init; }
    public int VehicleDaysInPeriod { get; init; }
    public decimal PeriodUtilisationPercent { get; init; }
    public IReadOnlyList<FleetReportVehicleRow> Vehicles { get; init; } = [];
}

public sealed record InsurerScorecardRow(
    string Insurer,
    int ClaimCount,
    int OpenClaims,
    int ClosedClaims,
    int Accepted,
    int Rejected,
    int Pending,
    decimal AcceptanceRate,
    decimal AverageHireDays,
    decimal AccruedCharges,
    decimal ClosedClaimsCharges,
    int Exceptions,
    decimal ExceptionRate,
    int AwaitingPaymentPack);

public sealed class InsurerScorecardReport
{
    public DateOnly AsOf { get; init; }
    public IReadOnlyList<InsurerScorecardRow> Rows { get; init; } = [];
}
