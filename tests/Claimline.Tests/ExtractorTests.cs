using Claimline.Core;

namespace Claimline.Tests;

public class ExtractorTests
{
    private static readonly DateOnly Today = new(2026, 12, 16);

    [Fact]
    public void Extractor_is_offline_demo_extraction()
    {
        IClaimExtractor extractor = new DemoClaimExtractor();
        Assert.Equal("Demo extraction", extractor.DisplayName);
    }

    [Fact]
    public void Extractor_pulls_fields_from_a_labelled_call_note()
    {
        const string note = """
            Driver: Jamie Sample
            Phone: 07000 000123
            Authority: Eastgate
            Badge: EG-4471
            Accident date: 14/12/2026
            Location: Example Road, Eastgate
            Insurer: Fictional Insurance Ltd
            """;

        var draft = new DemoClaimExtractor().Extract(note, Today);

        Assert.Equal("Jamie Sample", draft.DriverName);
        Assert.Equal("07000 000123", draft.DriverPhone);
        Assert.Equal(LicensingAuthority.Eastgate, draft.LicensingAuthority);
        Assert.Equal("EG-4471", draft.BadgeNumber);
        Assert.Equal(new DateOnly(2026, 12, 14), draft.AccidentDate);
        Assert.Equal("Example Road, Eastgate", draft.AccidentLocation);
        Assert.Equal("Fictional Insurance Ltd", draft.ThirdPartyInsurer);
        Assert.Equal(note, draft.CallNote);
        Assert.Empty(ClaimDraftValidator.Validate(draft, Today));
    }

    [Fact]
    public void Extractor_is_deterministic()
    {
        const string note = "Driver: Sam Demo, Phone: 07000 111222, Authority: Westmere, Badge: WM-2, Accident date: yesterday, Location: Demo Lane, Insurer: Test Insurers";
        var extractor = new DemoClaimExtractor();

        var first = extractor.Extract(note, Today);
        var second = extractor.Extract(note, Today);

        Assert.Equal("Sam Demo", first.DriverName);
        Assert.Equal("07000 111222", first.DriverPhone);
        Assert.Equal(LicensingAuthority.Westmere, first.LicensingAuthority);
        Assert.Equal("WM-2", first.BadgeNumber);
        Assert.Equal(Today.AddDays(-1), first.AccidentDate);
        Assert.Equal("Demo Lane", first.AccidentLocation);
        Assert.Equal("Test Insurers", first.ThirdPartyInsurer);

        Assert.Equal(first.DriverName, second.DriverName);
        Assert.Equal(first.DriverPhone, second.DriverPhone);
        Assert.Equal(first.LicensingAuthority, second.LicensingAuthority);
        Assert.Equal(first.AccidentDate, second.AccidentDate);
        Assert.Equal(first.AccidentLocation, second.AccidentLocation);
        Assert.Equal(first.ThirdPartyInsurer, second.ThirdPartyInsurer);
    }

    [Fact]
    public void Extractor_leaves_unrecognised_fields_empty()
    {
        var draft = new DemoClaimExtractor().Extract("Caller said something vague about a bump.", Today);

        Assert.Equal(string.Empty, draft.DriverName);
        Assert.Null(draft.AccidentDate);
        Assert.Null(draft.LicensingAuthority);
        Assert.NotEmpty(ClaimDraftValidator.Validate(draft, Today));
    }

    [Fact]
    public void Validation_requires_all_fields_and_accident_not_in_future()
    {
        var valid = new ClaimDraft
        {
            DriverName = "Alex Example",
            DriverPhone = "07000 000001",
            LicensingAuthority = LicensingAuthority.Northbrook,
            BadgeNumber = "NB-1",
            AccidentDate = Today,
            AccidentLocation = "Test Street",
            ThirdPartyInsurer = "Example Insurer",
        };
        Assert.Empty(ClaimDraftValidator.Validate(valid, Today));

        var empty = new ClaimDraft();
        var errors = ClaimDraftValidator.Validate(empty, Today);
        Assert.Contains(errors, e => e.Field == nameof(ClaimDraft.DriverName));
        Assert.Contains(errors, e => e.Field == nameof(ClaimDraft.DriverPhone));
        Assert.Contains(errors, e => e.Field == nameof(ClaimDraft.LicensingAuthority));
        Assert.Contains(errors, e => e.Field == nameof(ClaimDraft.BadgeNumber));
        Assert.Contains(errors, e => e.Field == nameof(ClaimDraft.AccidentDate));
        Assert.Contains(errors, e => e.Field == nameof(ClaimDraft.AccidentLocation));
        Assert.Contains(errors, e => e.Field == nameof(ClaimDraft.ThirdPartyInsurer));

        var future = new ClaimDraft
        {
            DriverName = "Alex Example",
            DriverPhone = "07000 000001",
            LicensingAuthority = LicensingAuthority.Northbrook,
            BadgeNumber = "NB-1",
            AccidentDate = Today.AddDays(1),
            AccidentLocation = "Test Street",
            ThirdPartyInsurer = "Example Insurer",
        };
        Assert.Contains(ClaimDraftValidator.Validate(future, Today), e => e.Field == nameof(ClaimDraft.AccidentDate));
    }

    [Fact]
    public void Repair_details_can_be_updated_on_any_claim_and_date()
    {
        Assert.True(ClaimRules.CanUpdateRepair(MakeClaim(ClaimStatus.HireEnded), RepairStatus.Booked, Today.AddDays(-1), Today).IsSuccess);
        Assert.True(ClaimRules.CanUpdateRepair(MakeClaim(ClaimStatus.New), RepairStatus.Booked, Today, Today).IsSuccess);
        Assert.True(ClaimRules.CanUpdateRepair(MakeClaim(ClaimStatus.New), RepairStatus.NotReported, null, Today).IsSuccess);
        Assert.True(ClaimRules.CanUpdateRepair(MakeClaim(ClaimStatus.Invoiced), RepairStatus.Complete, Today, Today).IsSuccess);
        Assert.True(ClaimRules.CanUpdateRepair(MakeClaim(ClaimStatus.Rejected), RepairStatus.Complete, Today, Today).IsSuccess);
    }

    private static Claim MakeClaim(ClaimStatus status) => new()
    {
        Status = status,
        Liability = LiabilityStatus.Pending,
        Driver = new Driver
        {
            Name = "Alex Example",
            Phone = "07000 000001",
            LicensingAuthority = LicensingAuthority.Northbrook,
            BadgeNumber = "NB-1",
        },
    };
}
