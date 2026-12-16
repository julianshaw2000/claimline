using Claimline.Core;
using Microsoft.EntityFrameworkCore;

namespace Claimline.Data;

public sealed class ClaimService(IDbContextFactory<ClaimlineDbContext> factory, TimeProvider timeProvider)
{
    private DateOnly Today => DateOnly.FromDateTime(timeProvider.GetLocalNow().DateTime);
    private DateTimeOffset Now => timeProvider.GetUtcNow();

    private static void AddEvent(Claim claim, DateTimeOffset timestamp, string description) =>
        claim.Events.Add(new ClaimEvent
        {
            Timestamp = timestamp,
            User = ClaimWorkflow.DemoUser,
            Description = description,
        });

    public async Task<OperationResult<int>> CreateClaimAsync(ClaimDraft draft, CancellationToken ct = default)
    {
        var today = Today;
        var errors = ClaimDraftValidator.Validate(draft, today);
        if (errors.Count > 0)
        {
            return OperationResult<int>.Fail(string.Join(" ", errors.Select(e => e.Message)));
        }

        await using var db = await factory.CreateDbContextAsync(ct);

        var nextNumber = await db.Claims.CountAsync(ct) + 1;
        string reference;
        do
        {
            reference = $"CL-{nextNumber:0000}";
            nextNumber++;
        }
        while (await db.Claims.AnyAsync(c => c.Reference == reference, ct));

        var now = Now;
        var driver = new Driver
        {
            Name = draft.DriverName.Trim(),
            Phone = draft.DriverPhone.Trim(),
            LicensingAuthority = draft.LicensingAuthority!.Value,
            BadgeNumber = draft.BadgeNumber.Trim(),
        };
        var claim = new Claim
        {
            Reference = reference,
            Status = ClaimStatus.New,
            Liability = LiabilityStatus.Pending,
            Driver = driver,
            AccidentDate = draft.AccidentDate!.Value,
            AccidentLocation = draft.AccidentLocation.Trim(),
            ThirdPartyInsurer = draft.ThirdPartyInsurer.Trim(),
            RepairStatus = RepairStatus.NotReported,
        };
        AddEvent(claim, now, "Claim created");
        var taskDue = today.AddDays(3);
        claim.Tasks.Add(new ClaimTask
        {
            Title = "Chase liability",
            DueDate = taskDue,
        });
        AddEvent(claim, now, $"Task added: Chase liability (due {Formats.Date(taskDue)})");

        db.Claims.Add(claim);
        await db.SaveChangesAsync(ct);
        return OperationResult<int>.Ok(claim.Id);
    }

    public async Task<OperationResult> StartLiabilityReviewAsync(int claimId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var claim = await LoadAsync(db, claimId, ct);
        if (claim is null)
        {
            return OperationResult.Fail("Claim not found.");
        }

        var hire = claim.Hires.FirstOrDefault();
        var check = ClaimWorkflow.CanTransition(claim, ClaimStatus.LiabilityReview, hire);
        if (!check.IsSuccess)
        {
            return check;
        }

        var previous = claim.Status;
        claim.Status = ClaimStatus.LiabilityReview;
        AddEvent(claim, Now, $"Status changed from {previous.ToDisplayText()} to {ClaimStatus.LiabilityReview.ToDisplayText()}");
        await db.SaveChangesAsync(ct);
        return OperationResult.Ok();
    }

    public async Task<OperationResult> RecordLiabilityAsync(int claimId, LiabilityStatus liability, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var claim = await LoadAsync(db, claimId, ct);
        if (claim is null)
        {
            return OperationResult.Fail("Claim not found.");
        }

        var check = ClaimWorkflow.CanRecordLiability(claim, liability);
        if (!check.IsSuccess)
        {
            return check;
        }

        if (claim.Liability == liability)
        {
            return OperationResult.Ok();
        }

        claim.Liability = liability;
        AddEvent(claim, Now, $"Liability recorded as {liability.ToDisplayText()}");
        await db.SaveChangesAsync(ct);
        return OperationResult.Ok();
    }

    public async Task<OperationResult> RejectClaimAsync(int claimId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var claim = await LoadAsync(db, claimId, ct);
        if (claim is null)
        {
            return OperationResult.Fail("Claim not found.");
        }

        var check = ClaimWorkflow.CanTransition(claim, ClaimStatus.Rejected);
        if (!check.IsSuccess)
        {
            return check;
        }

        var today = Today;
        foreach (var openHire in claim.Hires.Where(h => h.EndDate is null))
        {
            var endDate = ClaimWorkflow.HireEndDateOnRejection(openHire, today);
            openHire.EndDate = endDate;
            var days = HireCalculator.HireDays(openHire, today);
            var charge = HireCalculator.Charge(openHire, today);
            AddEvent(claim, Now, $"Hire ended on {Formats.Date(endDate)} — {days} day{(days == 1 ? string.Empty : "s")}, charge {Formats.Money(charge)}");
        }

        claim.Status = ClaimStatus.Rejected;
        AddEvent(claim, Now, "Claim rejected — status changed to Rejected");
        await db.SaveChangesAsync(ct);
        return OperationResult.Ok();
    }

    public async Task<OperationResult> MoveToOnHireAsync(int claimId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var claim = await LoadAsync(db, claimId, ct);
        if (claim is null)
        {
            return OperationResult.Fail("Claim not found.");
        }

        var hire = claim.Hires.FirstOrDefault();
        var check = ClaimWorkflow.CanTransition(claim, ClaimStatus.OnHire, hire);
        if (!check.IsSuccess)
        {
            return check;
        }

        claim.Status = ClaimStatus.OnHire;
        AddEvent(claim, Now, "Status changed from Liability review to On hire");
        await db.SaveChangesAsync(ct);
        return OperationResult.Ok();
    }

    public async Task<OperationResult> AllocateVehicleAsync(int claimId, int vehicleId, DateOnly startDate, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var claim = await db.Claims
            .Include(c => c.Driver)
            .Include(c => c.Hires)
            .FirstOrDefaultAsync(c => c.Id == claimId, ct);
        if (claim is null)
        {
            return OperationResult.Fail("Claim not found.");
        }

        var vehicle = await db.Vehicles.FirstOrDefaultAsync(v => v.Id == vehicleId, ct);
        if (vehicle is null)
        {
            return OperationResult.Fail("Vehicle not found.");
        }

        var vehicleHires = await db.Hires.AsNoTracking().Where(h => h.VehicleId == vehicleId).ToListAsync(ct);
        var check = AllocationRules.CanAllocate(claim, claim.Driver, vehicle, startDate, vehicleHires, claim.Hires.Count > 0);
        if (!check.IsSuccess)
        {
            return check;
        }

        claim.Hires.Add(new Hire
        {
            VehicleId = vehicle.Id,
            Vehicle = vehicle,
            StartDate = startDate,
            EndDate = null,
            DailyRate = vehicle.DailyRate,
        });
        AddEvent(claim, Now, $"Vehicle {vehicle.Registration} allocated from {Formats.Date(startDate)} at {Formats.Money(vehicle.DailyRate)} per day");
        await db.SaveChangesAsync(ct);
        return OperationResult.Ok();
    }

    public async Task<OperationResult> EndHireAsync(int claimId, DateOnly endDate, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var claim = await LoadAsync(db, claimId, ct);
        if (claim is null)
        {
            return OperationResult.Fail("Claim not found.");
        }

        var hire = claim.Hires.FirstOrDefault();
        if (hire is null)
        {
            return OperationResult.Fail("There is no hire on this claim.");
        }

        var today = Today;
        var check = ClaimWorkflow.CanEndHire(claim, hire, endDate, today);
        if (!check.IsSuccess)
        {
            return check;
        }

        hire.EndDate = endDate;
        var days = HireCalculator.HireDays(hire, today);
        var charge = HireCalculator.Charge(hire, today);
        AddEvent(claim, Now, $"Hire ended on {Formats.Date(endDate)} — {days} day{(days == 1 ? string.Empty : "s")}, charge {Formats.Money(charge)}");

        var transition = ClaimWorkflow.CanTransition(claim, ClaimStatus.HireEnded, hire);
        if (!transition.IsSuccess)
        {
            return transition;
        }

        claim.Status = ClaimStatus.HireEnded;
        AddEvent(claim, Now, "Status changed from On hire to Hire ended");
        await db.SaveChangesAsync(ct);
        return OperationResult.Ok();
    }

    public async Task<OperationResult> MarkPaymentPackIssuedAsync(int claimId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var claim = await LoadAsync(db, claimId, ct);
        if (claim is null)
        {
            return OperationResult.Fail("Claim not found.");
        }

        var check = ClaimRules.CanMarkPaymentPackIssued(claim);
        if (!check.IsSuccess)
        {
            return check;
        }

        claim.Status = ClaimStatus.Invoiced;
        AddEvent(claim, Now, "Payment pack issued — status changed to Invoiced");
        await db.SaveChangesAsync(ct);
        return OperationResult.Ok();
    }

    public async Task<OperationResult> AddTaskAsync(int claimId, string title, DateOnly dueDate, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return OperationResult.Fail("Enter a title for the task.");
        }

        await using var db = await factory.CreateDbContextAsync(ct);
        var claim = await LoadAsync(db, claimId, ct);
        if (claim is null)
        {
            return OperationResult.Fail("Claim not found.");
        }

        var trimmed = title.Trim();
        claim.Tasks.Add(new ClaimTask { Title = trimmed, DueDate = dueDate });
        AddEvent(claim, Now, $"Task added: {trimmed} (due {Formats.Date(dueDate)})");
        await db.SaveChangesAsync(ct);
        return OperationResult.Ok();
    }

    public async Task<OperationResult> CompleteTaskAsync(int claimId, int taskId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var claim = await LoadAsync(db, claimId, ct);
        if (claim is null)
        {
            return OperationResult.Fail("Claim not found.");
        }

        var task = claim.Tasks.FirstOrDefault(t => t.Id == taskId);
        if (task is null)
        {
            return OperationResult.Fail("Task not found.");
        }

        if (task.CompletedDate is not null)
        {
            return OperationResult.Fail("This task is already completed.");
        }

        task.CompletedDate = Today;
        AddEvent(claim, Now, $"Task completed: {task.Title}");
        await db.SaveChangesAsync(ct);
        return OperationResult.Ok();
    }

    public async Task<OperationResult> UpdateRepairAsync(int claimId, RepairStatus repairStatus, DateOnly? expectedDate, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var claim = await LoadAsync(db, claimId, ct);
        if (claim is null)
        {
            return OperationResult.Fail("Claim not found.");
        }

        var check = ClaimRules.CanUpdateRepair(claim, repairStatus, expectedDate, Today);
        if (!check.IsSuccess)
        {
            return check;
        }

        claim.RepairStatus = repairStatus;
        claim.ExpectedRepairDate = expectedDate;
        var expected = expectedDate is null ? string.Empty : $" (expected {Formats.Date(expectedDate.Value)})";
        AddEvent(claim, Now, $"Repair tracking updated: {repairStatus.ToDisplayText()}{expected}");
        await db.SaveChangesAsync(ct);
        return OperationResult.Ok();
    }

    private static Task<Claim?> LoadAsync(ClaimlineDbContext db, int claimId, CancellationToken ct) =>
        db.Claims
            .Include(c => c.Driver)
            .Include(c => c.Hires).ThenInclude(h => h.Vehicle)
            .Include(c => c.Events)
            .Include(c => c.Tasks)
            .FirstOrDefaultAsync(c => c.Id == claimId, ct);
}
