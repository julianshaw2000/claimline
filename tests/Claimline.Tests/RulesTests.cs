using Claimline.Core;

namespace Claimline.Tests;

public class RulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 16);

    private static Claim MakeClaim(ClaimStatus status = ClaimStatus.New, LiabilityStatus liability = LiabilityStatus.Pending) => new()
    {
        Id = 1,
        Reference = "CL-0001",
        Status = status,
        Liability = liability,
        AccidentDate = Today.AddDays(-5),
        AccidentLocation = "Made-up Street",
        ThirdPartyInsurer = "Example Insurer",
        Driver = MakeDriver(),
    };

    private static Driver MakeDriver(LicensingAuthority authority = LicensingAuthority.Northbrook) => new()
    {
        Id = 1,
        Name = "Alex Example",
        Phone = "07000 000001",
        LicensingAuthority = authority,
        BadgeNumber = "NB-1001",
    };

    private static Vehicle MakeVehicle(
        LicensingAuthority authority = LicensingAuthority.Northbrook,
        DateOnly? plateExpiry = null,
        decimal dailyRate = 85m) => new()
    {
        Id = 1,
        Registration = "AB12 CDE",
        Class = VehicleClass.Saloon,
        LicensingAuthority = authority,
        PlateExpiry = plateExpiry ?? Today.AddMonths(6),
        DailyRate = dailyRate,
        MotStatus = VehicleCheckStatus.Valid,
        TaxStatus = VehicleCheckStatus.Valid,
    };

    private static Hire MakeHire(DateOnly start, DateOnly? end, decimal rate = 85m) => new()
    {
        Id = 1,
        StartDate = start,
        EndDate = end,
        DailyRate = rate,
    };

    // R1 / R2 — status transitions
    [Fact]
    public void New_can_move_to_liability_review()
    {
        var result = ClaimWorkflow.CanTransition(MakeClaim(), ClaimStatus.LiabilityReview);
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void New_cannot_skip_to_on_hire_or_later_steps()
    {
        foreach (var target in new[] { ClaimStatus.OnHire, ClaimStatus.HireEnded, ClaimStatus.Invoiced, ClaimStatus.Rejected })
        {
            var result = ClaimWorkflow.CanTransition(MakeClaim(), target);
            Assert.False(result.IsSuccess, $"New -> {target} should be refused");
            Assert.False(string.IsNullOrWhiteSpace(result.Error));
        }
    }

    [Fact]
    public void Liability_review_moves_to_on_hire_when_accepted_and_hire_allocated()
    {
        var claim = MakeClaim(ClaimStatus.LiabilityReview, LiabilityStatus.Accepted);
        var hire = MakeHire(Today, null);

        var result = ClaimWorkflow.CanTransition(claim, ClaimStatus.OnHire, hire);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Liability_review_cannot_move_to_on_hire_without_accepted_liability()
    {
        var claim = MakeClaim(ClaimStatus.LiabilityReview, LiabilityStatus.Pending);
        var result = ClaimWorkflow.CanTransition(claim, ClaimStatus.OnHire, MakeHire(Today, null));
        Assert.False(result.IsSuccess);
    }

    [Fact]
    public void Liability_review_cannot_move_to_on_hire_without_an_open_hire()
    {
        var claim = MakeClaim(ClaimStatus.LiabilityReview, LiabilityStatus.Accepted);
        Assert.False(ClaimWorkflow.CanTransition(claim, ClaimStatus.OnHire, null).IsSuccess);
        Assert.False(ClaimWorkflow.CanTransition(claim, ClaimStatus.OnHire, MakeHire(Today, Today)).IsSuccess);
    }

    [Fact]
    public void On_hire_moves_to_hire_ended_only_when_hire_has_ended()
    {
        var claim = MakeClaim(ClaimStatus.OnHire, LiabilityStatus.Accepted);

        Assert.True(ClaimWorkflow.CanTransition(claim, ClaimStatus.HireEnded, MakeHire(Today.AddDays(-3), Today)).IsSuccess);
        Assert.False(ClaimWorkflow.CanTransition(claim, ClaimStatus.HireEnded, MakeHire(Today.AddDays(-3), null)).IsSuccess);
        Assert.False(ClaimWorkflow.CanTransition(claim, ClaimStatus.HireEnded, null).IsSuccess);
    }

    [Fact]
    public void Hire_ended_moves_to_invoiced()
    {
        var claim = MakeClaim(ClaimStatus.HireEnded, LiabilityStatus.Accepted);
        Assert.True(ClaimWorkflow.CanTransition(claim, ClaimStatus.Invoiced).IsSuccess);
        Assert.True(ClaimRules.CanMarkPaymentPackIssued(claim).IsSuccess);
    }

    [Fact]
    public void Payment_pack_cannot_be_issued_before_hire_ended()
    {
        foreach (var status in new[] { ClaimStatus.New, ClaimStatus.LiabilityReview, ClaimStatus.OnHire, ClaimStatus.Invoiced, ClaimStatus.Rejected })
        {
            var result = ClaimRules.CanMarkPaymentPackIssued(MakeClaim(status));
            Assert.False(result.IsSuccess);
        }
    }

    [Fact]
    public void No_status_can_be_skipped_or_reversed()
    {
        var statuses = new[]
        {
            ClaimStatus.New, ClaimStatus.LiabilityReview, ClaimStatus.OnHire,
            ClaimStatus.HireEnded, ClaimStatus.Invoiced,
        };
        var hire = MakeHire(Today.AddDays(-5), Today);

        for (var from = 0; from < statuses.Length; from++)
        {
            for (var to = 0; to < statuses.Length; to++)
            {
                if (to == from + 1)
                {
                    continue; // forward one step is tested elsewhere
                }

                var claim = MakeClaim(statuses[from], LiabilityStatus.Accepted);
                var result = ClaimWorkflow.CanTransition(claim, statuses[to], hire);
                Assert.False(result.IsSuccess, $"{statuses[from]} -> {statuses[to]} should be refused");
            }
        }
    }

    [Fact]
    public void Liability_review_can_be_rejected_and_rejection_is_final()
    {
        var claim = MakeClaim(ClaimStatus.LiabilityReview, LiabilityStatus.Accepted);
        Assert.True(ClaimWorkflow.CanTransition(claim, ClaimStatus.Rejected).IsSuccess);

        var rejected = MakeClaim(ClaimStatus.Rejected, LiabilityStatus.Rejected);
        foreach (var target in Enum.GetValues<ClaimStatus>())
        {
            if (target == ClaimStatus.Rejected)
            {
                continue;
            }

            Assert.False(ClaimWorkflow.CanTransition(rejected, target, MakeHire(Today, null)).IsSuccess);
        }
    }

    [Fact]
    public void Only_a_claim_in_liability_review_can_be_rejected()
    {
        foreach (var status in new[] { ClaimStatus.New, ClaimStatus.OnHire, ClaimStatus.HireEnded, ClaimStatus.Invoiced })
        {
            Assert.False(ClaimWorkflow.CanTransition(MakeClaim(status), ClaimStatus.Rejected, MakeHire(Today, null)).IsSuccess);
        }
    }

    [Fact]
    public void Liability_can_only_be_recorded_during_liability_review()
    {
        Assert.True(ClaimWorkflow.CanRecordLiability(MakeClaim(ClaimStatus.LiabilityReview), LiabilityStatus.Accepted).IsSuccess);
        Assert.True(ClaimWorkflow.CanRecordLiability(MakeClaim(ClaimStatus.LiabilityReview), LiabilityStatus.Rejected).IsSuccess);
        Assert.False(ClaimWorkflow.CanRecordLiability(MakeClaim(ClaimStatus.New), LiabilityStatus.Accepted).IsSuccess);
        Assert.False(ClaimWorkflow.CanRecordLiability(MakeClaim(ClaimStatus.OnHire), LiabilityStatus.Accepted).IsSuccess);
    }

    // R3 + R4 — allocation checks
    [Fact]
    public void Vehicle_can_be_allocated_when_all_rules_pass()
    {
        var claim = MakeClaim(ClaimStatus.LiabilityReview, LiabilityStatus.Accepted);
        var result = AllocationRules.CanAllocate(claim, MakeDriver(), MakeVehicle(), Today, [], claimHasHire: false);
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Allocation_refused_when_liability_not_accepted_R3()
    {
        var claim = MakeClaim(ClaimStatus.LiabilityReview, LiabilityStatus.Pending);
        var result = AllocationRules.CanAllocate(claim, MakeDriver(), MakeVehicle(), Today, [], false);
        Assert.False(result.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public void Allocation_refused_unless_claim_is_in_liability_review_R3()
    {
        var claim = MakeClaim(ClaimStatus.New, LiabilityStatus.Accepted);
        Assert.False(AllocationRules.CanAllocate(claim, MakeDriver(), MakeVehicle(), Today, [], false).IsSuccess);

        var onHire = MakeClaim(ClaimStatus.OnHire, LiabilityStatus.Accepted);
        Assert.False(AllocationRules.CanAllocate(onHire, MakeDriver(), MakeVehicle(), Today, [], claimHasHire: true).IsSuccess);
    }

    [Fact]
    public void Allocation_refused_when_claim_already_has_hire()
    {
        var claim = MakeClaim(ClaimStatus.LiabilityReview, LiabilityStatus.Accepted);
        var result = AllocationRules.CanAllocate(claim, MakeDriver(), MakeVehicle(), Today, [], claimHasHire: true);
        Assert.False(result.IsSuccess);
    }

    [Fact]
    public void Allocation_refused_when_authorities_differ_R4()
    {
        var claim = MakeClaim(ClaimStatus.LiabilityReview, LiabilityStatus.Accepted);
        var result = AllocationRules.CanAllocate(
            claim,
            MakeDriver(LicensingAuthority.Northbrook),
            MakeVehicle(LicensingAuthority.Eastgate),
            Today,
            [],
            false);

        Assert.False(result.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    // R5 — plate expiry
    [Fact]
    public void Vehicle_with_plate_expired_before_start_cannot_be_allocated_R5()
    {
        var claim = MakeClaim(ClaimStatus.LiabilityReview, LiabilityStatus.Accepted);
        var vehicle = MakeVehicle(plateExpiry: Today.AddDays(-1));

        var result = AllocationRules.CanAllocate(claim, MakeDriver(), vehicle, Today, [], false);

        Assert.False(result.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public void Vehicle_with_plate_expiring_on_start_date_is_still_valid_R5()
    {
        var claim = MakeClaim(ClaimStatus.LiabilityReview, LiabilityStatus.Accepted);
        var vehicle = MakeVehicle(plateExpiry: Today);

        var result = AllocationRules.CanAllocate(claim, MakeDriver(), vehicle, Today, [], false);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Vehicle_with_plate_expiring_after_start_is_valid_R5()
    {
        var claim = MakeClaim(ClaimStatus.LiabilityReview, LiabilityStatus.Accepted);
        var vehicle = MakeVehicle(plateExpiry: Today.AddDays(1));
        Assert.True(AllocationRules.CanAllocate(claim, MakeDriver(), vehicle, Today, [], false).IsSuccess);
    }

    // R6 — overlap
    [Fact]
    public void Adjacent_hires_do_not_overlap_R6()
    {
        // Existing hire 1–10, new hire starts 11.
        Assert.False(AllocationRules.Overlaps(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 11), new DateOnly(2026, 12, 15)));
        // New hire ends 30/11, existing starts 1/12.
        Assert.False(AllocationRules.Overlaps(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10), new DateOnly(2026, 11, 20), new DateOnly(2026, 11, 30)));
    }

    [Fact]
    public void Same_day_hire_overlaps_R6()
    {
        Assert.True(AllocationRules.Overlaps(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1)));
        // Existing ends 10th, new starts 10th: both count the 10th.
        Assert.True(AllocationRules.Overlaps(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 12)));
    }

    [Fact]
    public void Open_hire_overlaps_any_later_or_covering_hire_R6()
    {
        // Existing open from 1st; a later closed hire overlaps.
        Assert.True(AllocationRules.Overlaps(new DateOnly(2026, 12, 1), null, new DateOnly(2026, 12, 20), new DateOnly(2026, 12, 22)));
        // A closed hire that ended before the open hire started does not overlap.
        Assert.False(AllocationRules.Overlaps(new DateOnly(2026, 12, 1), null, new DateOnly(2026, 11, 20), new DateOnly(2026, 11, 25)));
        // Two open hires always overlap.
        Assert.True(AllocationRules.Overlaps(new DateOnly(2026, 12, 1), null, new DateOnly(2026, 11, 20), null));
        // New open hire overlaps an existing closed hire that has not ended before it.
        Assert.True(AllocationRules.Overlaps(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 5), null));
        // New open hire starting after the existing hire ended does not overlap.
        Assert.False(AllocationRules.Overlaps(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 11), null));
    }

    [Fact]
    public void Allocation_refused_when_vehicle_has_overlapping_hire_R6()
    {
        var claim = MakeClaim(ClaimStatus.LiabilityReview, LiabilityStatus.Accepted);
        var existing = new[] { MakeHire(Today.AddDays(-2), Today.AddDays(2)) };

        var result = AllocationRules.CanAllocate(claim, MakeDriver(), MakeVehicle(), Today, existing, false);

        Assert.False(result.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public void Allocation_allowed_after_previous_hire_ended_R6()
    {
        var claim = MakeClaim(ClaimStatus.LiabilityReview, LiabilityStatus.Accepted);
        var existing = new[] { MakeHire(Today.AddDays(-10), Today.AddDays(-1)) };

        Assert.True(AllocationRules.CanAllocate(claim, MakeDriver(), MakeVehicle(), Today, existing, false).IsSuccess);
    }

    // R7 — hire days
    [Fact]
    public void Same_day_hire_is_one_day_R7()
    {
        Assert.Equal(1, HireCalculator.HireDays(Today, Today, Today));
    }

    [Fact]
    public void Closed_hire_counts_both_start_and_end_date_R7()
    {
        Assert.Equal(1, HireCalculator.HireDays(Today, Today, Today.AddDays(30)));
        Assert.Equal(2, HireCalculator.HireDays(Today, Today.AddDays(1), Today.AddDays(30)));
        Assert.Equal(5, HireCalculator.HireDays(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), Today));
    }

    [Fact]
    public void Open_hire_counts_up_to_today_inclusive_R7()
    {
        Assert.Equal(1, HireCalculator.HireDays(Today, null, Today));
        Assert.Equal(7, HireCalculator.HireDays(Today.AddDays(-6), null, Today));
        Assert.Equal(30, HireCalculator.HireDays(Today.AddDays(-29), null, Today));
    }

    [Fact]
    public void Future_dated_open_hire_counts_zero_days_R7()
    {
        Assert.Equal(0, HireCalculator.HireDays(Today.AddDays(3), null, Today));
    }

    // R8 — charge
    [Fact]
    public void Charge_is_days_times_rate_saved_at_allocation_R8()
    {
        var hire = MakeHire(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5), rate: 92.50m);
        Assert.Equal(462.50m, HireCalculator.Charge(hire, Today));
    }

    [Fact]
    public void Open_hire_charge_accrues_to_today_R8()
    {
        var hire = MakeHire(Today.AddDays(-3), null, rate: 80m);
        // 4 days (today, -1, -2, -3) x 80
        Assert.Equal(320m, HireCalculator.Charge(hire, Today));
    }

    [Fact]
    public void Charge_uses_saved_hire_rate_not_current_vehicle_rate_R8()
    {
        var hire = MakeHire(Today, Today, rate: 55m);
        hire.Vehicle = MakeVehicle(dailyRate: 120m);
        Assert.Equal(55m, HireCalculator.Charge(hire, Today));
    }

    // R10 — warnings and alerts
    [Theory]
    [InlineData(1, HirePeriodLevel.None)]
    [InlineData(14, HirePeriodLevel.None)]
    [InlineData(15, HirePeriodLevel.Warning)]
    [InlineData(28, HirePeriodLevel.Warning)]
    [InlineData(29, HirePeriodLevel.Alert)]
    [InlineData(40, HirePeriodLevel.Alert)]
    public void Hire_period_level_boundaries_R10(int days, HirePeriodLevel expected)
    {
        Assert.Equal(expected, HireCalculator.PeriodLevel(days));
    }

    [Fact]
    public void Open_hire_warning_uses_days_to_today_R10()
    {
        var day14 = MakeHire(Today.AddDays(-13), null);
        var day15 = MakeHire(Today.AddDays(-14), null);
        var day29 = MakeHire(Today.AddDays(-28), null);

        Assert.Equal(HirePeriodLevel.None, HireCalculator.PeriodLevel(day14, Today));
        Assert.Equal(HirePeriodLevel.Warning, HireCalculator.PeriodLevel(day15, Today));
        Assert.Equal(HirePeriodLevel.Alert, HireCalculator.PeriodLevel(day29, Today));
    }

    // End hire validation
    [Fact]
    public void End_hire_requires_on_hire_status_open_hire_and_sensible_end_date()
    {
        var claim = MakeClaim(ClaimStatus.OnHire, LiabilityStatus.Accepted);
        var openHire = MakeHire(Today.AddDays(-3), null);

        Assert.True(ClaimWorkflow.CanEndHire(claim, openHire, Today, Today).IsSuccess);
        Assert.False(ClaimWorkflow.CanEndHire(claim, openHire, Today.AddDays(-4), Today).IsSuccess);
        Assert.False(ClaimWorkflow.CanEndHire(claim, openHire, Today.AddDays(1), Today).IsSuccess);
        Assert.False(ClaimWorkflow.CanEndHire(claim, MakeHire(Today.AddDays(-3), Today), Today, Today).IsSuccess);
        Assert.False(ClaimWorkflow.CanEndHire(MakeClaim(ClaimStatus.LiabilityReview, LiabilityStatus.Accepted), openHire, Today, Today).IsSuccess);
    }

    [Fact]
    public void Rejecting_a_claim_closes_an_open_hire_on_today_or_its_start_if_future()
    {
        var openHire = MakeHire(Today.AddDays(-3), null);
        Assert.Equal(Today, ClaimWorkflow.HireEndDateOnRejection(openHire, Today));

        var futureHire = MakeHire(Today.AddDays(3), null);
        Assert.Equal(Today.AddDays(3), ClaimWorkflow.HireEndDateOnRejection(futureHire, Today));

        var closedHire = MakeHire(Today.AddDays(-5), Today.AddDays(-2));
        Assert.Equal(Today.AddDays(-2), ClaimWorkflow.HireEndDateOnRejection(closedHire, Today));
    }

    [Fact]
    public void Claim_open_definition_excludes_invoiced_and_rejected()
    {
        Assert.True(ClaimWorkflow.IsOpen(MakeClaim(ClaimStatus.New)));
        Assert.True(ClaimWorkflow.IsOpen(MakeClaim(ClaimStatus.LiabilityReview)));
        Assert.True(ClaimWorkflow.IsOpen(MakeClaim(ClaimStatus.OnHire)));
        Assert.True(ClaimWorkflow.IsOpen(MakeClaim(ClaimStatus.HireEnded)));
        Assert.False(ClaimWorkflow.IsOpen(MakeClaim(ClaimStatus.Invoiced)));
        Assert.False(ClaimWorkflow.IsOpen(MakeClaim(ClaimStatus.Rejected)));
    }
}
