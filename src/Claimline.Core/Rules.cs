using System.Globalization;

namespace Claimline.Core;

public enum HirePeriodLevel
{
    None,
    Warning,
    Alert,
}

public sealed class OperationResult
{
    private OperationResult(bool isSuccess, string? error)
    {
        IsSuccess = isSuccess;
        Error = error;
    }

    public bool IsSuccess { get; }
    public string? Error { get; }

    public static OperationResult Ok() => new(true, null);

    public static OperationResult Fail(string error) =>
        new(false, string.IsNullOrWhiteSpace(error) ? "That action is not allowed." : error);
}

public sealed class OperationResult<T>
{
    private OperationResult(bool isSuccess, T? value, string? error)
    {
        IsSuccess = isSuccess;
        Value = value;
        Error = error;
    }

    public bool IsSuccess { get; }
    public T? Value { get; }
    public string? Error { get; }

    public static OperationResult<T> Ok(T value) => new(true, value, null);

    public static OperationResult<T> Fail(string error) =>
        new(false, default, string.IsNullOrWhiteSpace(error) ? "That action is not allowed." : error);
}

public static class Formats
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");

    public static string Date(DateOnly date) => date.ToString("dd/MM/yyyy", Uk);

    public static string Date(DateOnly? date) => date is DateOnly value ? Date(value) : "—";

    public static string Money(decimal amount) => amount.ToString("C", Uk);
}

public static class DisplayText
{
    public static string ToDisplayText(this ClaimStatus status) => status switch
    {
        ClaimStatus.New => "New",
        ClaimStatus.LiabilityReview => "Liability review",
        ClaimStatus.OnHire => "On hire",
        ClaimStatus.HireEnded => "Hire ended",
        ClaimStatus.Invoiced => "Invoiced",
        ClaimStatus.Rejected => "Rejected",
        _ => status.ToString(),
    };

    public static string ToDisplayText(this LiabilityStatus status) => status switch
    {
        LiabilityStatus.Pending => "Pending",
        LiabilityStatus.Accepted => "Accepted",
        LiabilityStatus.Rejected => "Rejected",
        _ => status.ToString(),
    };

    public static string ToDisplayText(this VehicleClass vehicleClass) => vehicleClass switch
    {
        VehicleClass.Saloon => "Saloon",
        VehicleClass.Mpv => "MPV",
        VehicleClass.WheelchairAccessible => "Wheelchair accessible",
        _ => vehicleClass.ToString(),
    };

    public static string ToDisplayText(this LicensingAuthority authority) => authority switch
    {
        LicensingAuthority.Northbrook => "Northbrook",
        LicensingAuthority.Eastgate => "Eastgate",
        LicensingAuthority.Westmere => "Westmere",
        _ => authority.ToString(),
    };

    public static string ToDisplayText(this RepairStatus status) => status switch
    {
        RepairStatus.NotReported => "Not reported",
        RepairStatus.Booked => "Booked",
        RepairStatus.InRepair => "In repair",
        RepairStatus.Complete => "Complete",
        _ => status.ToString(),
    };

    public static string ToDisplayText(this VehicleCheckStatus status) => status switch
    {
        VehicleCheckStatus.Valid => "Valid",
        VehicleCheckStatus.Expired => "Expired",
        _ => status.ToString(),
    };

    public static string ToDisplayText(this HirePeriodLevel level) => level switch
    {
        HirePeriodLevel.Warning => "Warning — hire over 14 days",
        HirePeriodLevel.Alert => "Alert — hire over 28 days",
        _ => "Within normal period",
    };
}

public static class ClaimWorkflow
{
    public const string DemoUser = "Demo user";

    public static bool IsOpen(Claim claim) =>
        claim.Status is not (ClaimStatus.Invoiced or ClaimStatus.Rejected);

    public static OperationResult CanTransition(Claim claim, ClaimStatus target, Hire? hire = null)
    {
        if (claim.Status == target)
        {
            return OperationResult.Fail($"The claim is already {target.ToDisplayText()}.");
        }

        if (claim.Status == ClaimStatus.Rejected)
        {
            return OperationResult.Fail("A rejected claim is final and cannot be changed.");
        }

        if (target == ClaimStatus.Rejected)
        {
            return claim.Status == ClaimStatus.LiabilityReview
                ? OperationResult.Ok()
                : OperationResult.Fail("Only a claim in Liability review can be rejected.");
        }

        return (claim.Status, target) switch
        {
            (ClaimStatus.New, ClaimStatus.LiabilityReview) => OperationResult.Ok(),
            (ClaimStatus.LiabilityReview, ClaimStatus.OnHire) =>
                claim.Liability != LiabilityStatus.Accepted
                    ? OperationResult.Fail("Liability must be accepted before the claim can go on hire.")
                    : hire is null || hire.EndDate is not null
                        ? OperationResult.Fail("Allocate an open hire before moving the claim to On hire.")
                        : OperationResult.Ok(),
            (ClaimStatus.OnHire, ClaimStatus.HireEnded) =>
                hire is null
                    ? OperationResult.Fail("There is no hire on this claim.")
                    : hire.EndDate is null
                        ? OperationResult.Fail("End the hire before moving the claim to Hire ended.")
                        : OperationResult.Ok(),
            (ClaimStatus.HireEnded, ClaimStatus.Invoiced) => OperationResult.Ok(),
            _ => OperationResult.Fail(
                $"A claim cannot move from {claim.Status.ToDisplayText()} to {target.ToDisplayText()}."),
        };
    }

    public static OperationResult CanRecordLiability(Claim claim, LiabilityStatus liability)
    {
        if (claim.Status == ClaimStatus.Rejected)
        {
            return OperationResult.Fail("A rejected claim is final and cannot be changed.");
        }

        if (claim.Status != ClaimStatus.LiabilityReview)
        {
            return OperationResult.Fail("Liability can only be recorded while the claim is in Liability review.");
        }

        if (liability == LiabilityStatus.Pending)
        {
            return OperationResult.Fail("Choose Accepted or Rejected for liability.");
        }

        return OperationResult.Ok();
    }

    /// <summary>
    /// Rejecting a claim is final, so any open hire on it must be closed as part of the rejection.
    /// The hire ends today, or on its start date if that start is still in the future.
    /// </summary>
    public static DateOnly HireEndDateOnRejection(Hire hire, DateOnly today) =>
        hire.EndDate ?? (hire.StartDate > today ? hire.StartDate : today);

    public static OperationResult CanEndHire(Claim claim, Hire hire, DateOnly endDate, DateOnly today)
    {
        if (claim.Status != ClaimStatus.OnHire)
        {
            return OperationResult.Fail("Only a claim that is On hire can have its hire ended.");
        }

        if (hire.EndDate is not null)
        {
            return OperationResult.Fail("This hire has already ended.");
        }

        if (endDate < hire.StartDate)
        {
            return OperationResult.Fail("The end date cannot be before the hire start date.");
        }

        if (endDate > today)
        {
            return OperationResult.Fail("The end date cannot be in the future.");
        }

        return OperationResult.Ok();
    }
}

public static class ClaimRules
{
    public static OperationResult CanMarkPaymentPackIssued(Claim claim) =>
        claim.Status == ClaimStatus.HireEnded
            ? OperationResult.Ok()
            : OperationResult.Fail("Only a claim with status Hire ended can be marked as invoiced.");

    public static OperationResult CanUpdateRepair(Claim claim, RepairStatus repairStatus, DateOnly? expectedDate, DateOnly today) =>
        OperationResult.Ok();
}

public static class AllocationRules
{
    public static bool Overlaps(DateOnly startA, DateOnly? endA, DateOnly startB, DateOnly? endB) =>
        (endA is null || startB <= endA) && (endB is null || startA <= endB);

    public static OperationResult CanAllocate(
        Claim claim,
        Driver driver,
        Vehicle vehicle,
        DateOnly startDate,
        IEnumerable<Hire> existingVehicleHires,
        bool claimHasHire)
    {
        if (claimHasHire)
        {
            return OperationResult.Fail("This claim already has a hire.");
        }

        if (claim.Status != ClaimStatus.LiabilityReview)
        {
            return OperationResult.Fail("A vehicle can only be allocated while the claim is in Liability review.");
        }

        if (claim.Liability != LiabilityStatus.Accepted)
        {
            return OperationResult.Fail("Liability must be accepted before a vehicle can be allocated.");
        }

        if (driver.LicensingAuthority != vehicle.LicensingAuthority)
        {
            return OperationResult.Fail(
                $"The vehicle is licensed by {vehicle.LicensingAuthority.ToDisplayText()}, but the driver is licensed by " +
                $"{driver.LicensingAuthority.ToDisplayText()}. The replacement vehicle must be licensed by the same authority as the driver.");
        }

        if (vehicle.PlateExpiry < startDate)
        {
            return OperationResult.Fail(
                $"The vehicle's plate expired on {Formats.Date(vehicle.PlateExpiry)}, before the hire start date of {Formats.Date(startDate)}.");
        }

        var clash = existingVehicleHires.FirstOrDefault(h => Overlaps(h.StartDate, h.EndDate, startDate, null));
        if (clash is not null)
        {
            var period = clash.EndDate is DateOnly end
                ? $"{Formats.Date(clash.StartDate)} to {Formats.Date(end)}"
                : $"from {Formats.Date(clash.StartDate)} (open hire)";
            return OperationResult.Fail($"This vehicle is already on hire {period}, which overlaps the new hire.");
        }

        return OperationResult.Ok();
    }
}

public static class HireCalculator
{
    public static int HireDays(DateOnly start, DateOnly? end, DateOnly today)
    {
        if (end is DateOnly endDate)
        {
            return endDate < start ? 0 : endDate.DayNumber - start.DayNumber + 1;
        }

        return Math.Max(0, today.DayNumber - start.DayNumber + 1);
    }

    public static int HireDays(Hire hire, DateOnly today) => HireDays(hire.StartDate, hire.EndDate, today);

    public static decimal Charge(Hire hire, DateOnly today) => HireDays(hire, today) * hire.DailyRate;

    public static HirePeriodLevel PeriodLevel(int days) =>
        days > 28 ? HirePeriodLevel.Alert
        : days > 14 ? HirePeriodLevel.Warning
        : HirePeriodLevel.None;

    public static HirePeriodLevel PeriodLevel(Hire hire, DateOnly today) => PeriodLevel(HireDays(hire, today));
}
