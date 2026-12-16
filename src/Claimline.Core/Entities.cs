namespace Claimline.Core;

public enum ClaimStatus
{
    New,
    LiabilityReview,
    OnHire,
    HireEnded,
    Invoiced,
    Rejected,
}

public enum LiabilityStatus
{
    Pending,
    Accepted,
    Rejected,
}

public enum VehicleClass
{
    Saloon,
    Mpv,
    WheelchairAccessible,
}

public enum LicensingAuthority
{
    Northbrook,
    Eastgate,
    Westmere,
}

public enum RepairStatus
{
    NotReported,
    Booked,
    InRepair,
    Complete,
}

public enum VehicleCheckStatus
{
    Valid,
    Expired,
}

public class Claim
{
    public int Id { get; set; }
    public string Reference { get; set; } = string.Empty;
    public ClaimStatus Status { get; set; } = ClaimStatus.New;
    public LiabilityStatus Liability { get; set; } = LiabilityStatus.Pending;
    public int DriverId { get; set; }
    public Driver Driver { get; set; } = null!;
    public DateOnly AccidentDate { get; set; }
    public string AccidentLocation { get; set; } = string.Empty;
    public string ThirdPartyInsurer { get; set; } = string.Empty;
    public RepairStatus RepairStatus { get; set; } = RepairStatus.NotReported;
    public DateOnly? ExpectedRepairDate { get; set; }
    public List<Hire> Hires { get; set; } = [];
    public List<ClaimEvent> Events { get; set; } = [];
    public List<ClaimTask> Tasks { get; set; } = [];
}

public class Driver
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public LicensingAuthority LicensingAuthority { get; set; }
    public string BadgeNumber { get; set; } = string.Empty;
    public List<Claim> Claims { get; set; } = [];
}

public class Vehicle
{
    public int Id { get; set; }
    public string Registration { get; set; } = string.Empty;
    public VehicleClass Class { get; set; }
    public LicensingAuthority LicensingAuthority { get; set; }
    public DateOnly PlateExpiry { get; set; }
    public decimal DailyRate { get; set; }
    public VehicleCheckStatus MotStatus { get; set; }
    public VehicleCheckStatus TaxStatus { get; set; }
    public List<Hire> Hires { get; set; } = [];
}

public class Hire
{
    public int Id { get; set; }
    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;
    public int VehicleId { get; set; }
    public Vehicle Vehicle { get; set; } = null!;
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public decimal DailyRate { get; set; }
}

public class ClaimEvent
{
    public int Id { get; set; }
    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;
    public DateTimeOffset Timestamp { get; set; }
    public string User { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

public class ClaimTask
{
    public int Id { get; set; }
    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;
    public string Title { get; set; } = string.Empty;
    public DateOnly DueDate { get; set; }
    public DateOnly? CompletedDate { get; set; }
}
