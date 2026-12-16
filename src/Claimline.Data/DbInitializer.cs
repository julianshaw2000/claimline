using Claimline.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Claimline.Data;

public sealed class DbInitializer(
    IDbContextFactory<ClaimlineDbContext> factory,
    TimeProvider timeProvider,
    ILogger<DbInitializer> logger)
{
    private const int MaxAttempts = 10;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var db = await factory.CreateDbContextAsync(ct);
                await db.Database.MigrateAsync(ct);
                await SeedIfEmptyAsync(db, ct);
                return;
            }
            catch (Exception ex) when (attempt < MaxAttempts && ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Database not ready (attempt {Attempt}/{Max}). Retrying in 3 seconds.", attempt, MaxAttempts);
                await Task.Delay(TimeSpan.FromSeconds(3), ct);
            }
        }
    }

    private async Task SeedIfEmptyAsync(ClaimlineDbContext db, CancellationToken ct)
    {
        if (await db.Claims.AnyAsync(ct))
        {
            return;
        }

        logger.LogInformation("Seeding demo data.");
        await SeedAsync(db, timeProvider, ct);
        logger.LogInformation("Seeding complete.");
    }

    private static async Task SeedAsync(ClaimlineDbContext db, TimeProvider timeProvider, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var today = DateOnly.FromDateTime(timeProvider.GetLocalNow().DateTime);
        DateTimeOffset Ago(int days) => now.AddDays(-days);

        string[] names =
        [
            "Amy Sample", "Ben Demo", "Cara Test", "Dan Fictional", "Eve Placeholder",
            "Finn Mock", "Gina Trial", "Hugo Specimen", "Iris Draft", "Jack Example",
            "Kara Sample", "Liam Demo", "Mia Test", "Noah Fictional", "Olive Placeholder",
            "Pete Mock", "Quinn Trial", "Rosa Specimen", "Sam Draft", "Tara Example",
            "Uma Sample", "Vic Demo", "Wes Test", "Xena Fictional", "Yuri Placeholder",
            "Zara Mock", "Abe Trial", "Bea Specimen", "Cal Draft", "Dee Example",
        ];
        string[] locations =
        [
            "Example High Street", "Made-up Road", "Test Avenue", "Sample Square",
            "Fictional Lane", "Placeholder Parade", "Demo Drive", "Mockingbird Way",
        ];
        string[] insurers =
        [
            "Example Insurer", "Fictional Assurance", "Demo Cover Ltd", "Placeholder Underwriting",
        ];

        string BadgePrefix(LicensingAuthority authority) => authority switch
        {
            LicensingAuthority.Northbrook => "NB",
            LicensingAuthority.Eastgate => "EG",
            _ => "WM",
        };

        // 12 vehicles across 3 licensing authorities. NB24 DDD has an expired plate;
        // EG32 FFF has a plate expiring within 30 days.
        var vehicles = new List<Vehicle>
        {
            NewVehicle("NB21 AAA", VehicleClass.Saloon, LicensingAuthority.Northbrook, today.AddMonths(8), 75m, VehicleCheckStatus.Valid, VehicleCheckStatus.Valid),
            NewVehicle("NB22 BBB", VehicleClass.Mpv, LicensingAuthority.Northbrook, today.AddMonths(5), 95m, VehicleCheckStatus.Valid, VehicleCheckStatus.Valid),
            NewVehicle("NB23 CCC", VehicleClass.WheelchairAccessible, LicensingAuthority.Northbrook, today.AddMonths(11), 110m, VehicleCheckStatus.Valid, VehicleCheckStatus.Valid),
            NewVehicle("NB24 DDD", VehicleClass.Saloon, LicensingAuthority.Northbrook, today.AddDays(-10), 70m, VehicleCheckStatus.Expired, VehicleCheckStatus.Valid),
            NewVehicle("EG31 EEE", VehicleClass.Saloon, LicensingAuthority.Eastgate, today.AddMonths(3), 80m, VehicleCheckStatus.Valid, VehicleCheckStatus.Valid),
            NewVehicle("EG32 FFF", VehicleClass.Mpv, LicensingAuthority.Eastgate, today.AddDays(20), 98m, VehicleCheckStatus.Valid, VehicleCheckStatus.Valid),
            NewVehicle("EG33 GGG", VehicleClass.WheelchairAccessible, LicensingAuthority.Eastgate, today.AddMonths(7), 112m, VehicleCheckStatus.Valid, VehicleCheckStatus.Valid),
            NewVehicle("EG34 HHH", VehicleClass.Saloon, LicensingAuthority.Eastgate, today.AddMonths(9), 72m, VehicleCheckStatus.Valid, VehicleCheckStatus.Expired),
            NewVehicle("WM41 JJJ", VehicleClass.Saloon, LicensingAuthority.Westmere, today.AddMonths(6), 78m, VehicleCheckStatus.Valid, VehicleCheckStatus.Valid),
            NewVehicle("WM42 KKK", VehicleClass.Mpv, LicensingAuthority.Westmere, today.AddMonths(10), 96m, VehicleCheckStatus.Valid, VehicleCheckStatus.Valid),
            NewVehicle("WM43 LLL", VehicleClass.WheelchairAccessible, LicensingAuthority.Westmere, today.AddMonths(4), 108m, VehicleCheckStatus.Expired, VehicleCheckStatus.Valid),
            NewVehicle("WM44 MMM", VehicleClass.Saloon, LicensingAuthority.Westmere, today.AddMonths(12), 74m, VehicleCheckStatus.Valid, VehicleCheckStatus.Valid),
        };
        db.Vehicles.AddRange(vehicles);

        Claim AddClaim(
            int number,
            ClaimStatus status,
            LiabilityStatus liability,
            LicensingAuthority authority,
            int accidentDaysAgo,
            RepairStatus repair = RepairStatus.NotReported,
            int? expectedRepairInDays = null)
        {
            var driver = new Driver
            {
                Name = names[number - 1],
                Phone = $"07000 0000{number:00}",
                LicensingAuthority = authority,
                BadgeNumber = $"{BadgePrefix(authority)}-{number:0000}",
            };
            var claim = new Claim
            {
                Reference = $"CL-{number:0000}",
                Status = status,
                Liability = liability,
                Driver = driver,
                AccidentDate = today.AddDays(-accidentDaysAgo),
                AccidentLocation = locations[(number - 1) % locations.Length],
                ThirdPartyInsurer = insurers[(number - 1) % insurers.Length],
                RepairStatus = repair,
                ExpectedRepairDate = expectedRepairInDays is int days ? today.AddDays(days) : null,
            };
            db.Claims.Add(claim);
            return claim;
        }

        static void AddEvent(Claim claim, DateTimeOffset when, string description) =>
            claim.Events.Add(new ClaimEvent { Timestamp = when, User = ClaimWorkflow.DemoUser, Description = description });

        static void AddTask(Claim claim, string title, DateOnly dueDate, DateOnly? completedDate = null) =>
            claim.Tasks.Add(new ClaimTask { Title = title, DueDate = dueDate, CompletedDate = completedDate });

        // 1-4: New
        LicensingAuthority[] newAuthorities =
            [LicensingAuthority.Northbrook, LicensingAuthority.Eastgate, LicensingAuthority.Westmere, LicensingAuthority.Northbrook];
        int[] newAccidentDays = [2, 5, 8, 12];
        for (var i = 0; i < 4; i++)
        {
            var claim = AddClaim(i + 1, ClaimStatus.New, LiabilityStatus.Pending, newAuthorities[i], newAccidentDays[i]);
            AddEvent(claim, Ago(newAccidentDays[i]), "Claim created");
            AddTask(claim, "Chase liability", today.AddDays(3));
        }

        // 5-9: Liability review without a hire
        var c5 = AddClaim(5, ClaimStatus.LiabilityReview, LiabilityStatus.Pending, LicensingAuthority.Northbrook, 10);
        AddEvent(c5, Ago(4), "Claim created");
        AddEvent(c5, Ago(3), "Status changed from New to Liability review");
        AddTask(c5, "Chase liability", today.AddDays(-5)); // overdue

        var c6 = AddClaim(6, ClaimStatus.LiabilityReview, LiabilityStatus.Pending, LicensingAuthority.Eastgate, 12);
        AddEvent(c6, Ago(6), "Claim created");
        AddEvent(c6, Ago(5), "Status changed from New to Liability review");
        AddTask(c6, "Chase liability", today.AddDays(-2)); // overdue

        var c7 = AddClaim(7, ClaimStatus.LiabilityReview, LiabilityStatus.Accepted, LicensingAuthority.Westmere, 9);
        AddEvent(c7, Ago(7), "Claim created");
        AddEvent(c7, Ago(6), "Status changed from New to Liability review");
        AddEvent(c7, Ago(4), "Liability recorded as Accepted");
        AddTask(c7, "Chase liability", today.AddDays(1));

        var c8 = AddClaim(8, ClaimStatus.LiabilityReview, LiabilityStatus.Accepted, LicensingAuthority.Northbrook, 6);
        AddEvent(c8, Ago(5), "Claim created");
        AddEvent(c8, Ago(4), "Status changed from New to Liability review");
        AddEvent(c8, Ago(2), "Liability recorded as Accepted");
        AddTask(c8, "Chase liability", today.AddDays(2));

        var c9 = AddClaim(9, ClaimStatus.LiabilityReview, LiabilityStatus.Rejected, LicensingAuthority.Eastgate, 11);
        AddEvent(c9, Ago(9), "Claim created");
        AddEvent(c9, Ago(8), "Status changed from New to Liability review");
        AddEvent(c9, Ago(6), "Liability recorded as Rejected");
        AddTask(c9, "Chase liability", today.AddDays(3));

        // 10: Liability review, liability accepted, open hire allocated but status not yet moved to On hire
        var vehicleFor10 = vehicles[8]; // WM41 JJJ, Westmere
        var c10 = AddClaim(10, ClaimStatus.LiabilityReview, LiabilityStatus.Accepted, LicensingAuthority.Westmere, 12, RepairStatus.InRepair, 4);
        AddEvent(c10, Ago(10), "Claim created");
        AddEvent(c10, Ago(9), "Status changed from New to Liability review");
        AddEvent(c10, Ago(8), "Liability recorded as Accepted");
        var c10Hire = new Hire { Vehicle = vehicleFor10, StartDate = today.AddDays(-3), EndDate = null, DailyRate = vehicleFor10.DailyRate };
        c10.Hires.Add(c10Hire);
        AddEvent(c10, Ago(3), $"Vehicle {vehicleFor10.Registration} allocated from {Formats.Date(today.AddDays(-3))} at {Formats.Money(vehicleFor10.DailyRate)} per day");
        AddTask(c10, "Chase liability", today.AddDays(-3), today.AddDays(-3));

        // 11-12: Rejected
        var c11 = AddClaim(11, ClaimStatus.Rejected, LiabilityStatus.Rejected, LicensingAuthority.Northbrook, 24);
        AddEvent(c11, Ago(20), "Claim created");
        AddEvent(c11, Ago(19), "Status changed from New to Liability review");
        AddEvent(c11, Ago(17), "Liability recorded as Rejected");
        AddEvent(c11, Ago(15), "Claim rejected — status changed to Rejected");
        AddTask(c11, "Chase liability", today.AddDays(-18), today.AddDays(-17));

        var c12 = AddClaim(12, ClaimStatus.Rejected, LiabilityStatus.Rejected, LicensingAuthority.Westmere, 29);
        AddEvent(c12, Ago(25), "Claim created");
        AddEvent(c12, Ago(24), "Status changed from New to Liability review");
        AddEvent(c12, Ago(22), "Liability recorded as Rejected");
        AddEvent(c12, Ago(20), "Claim rejected — status changed to Rejected");
        AddTask(c12, "Chase liability", today.AddDays(-23), today.AddDays(-22));

        // 13-20: On hire (open hires), vehicles 0-7
        void AddOnHireClaim(int number, Vehicle vehicle, int startDaysAgo, RepairStatus repair, int? expectedInDays)
        {
            var start = today.AddDays(-startDaysAgo);
            var claim = AddClaim(number, ClaimStatus.OnHire, LiabilityStatus.Accepted, vehicle.LicensingAuthority, startDaysAgo + 7, repair, expectedInDays);
            AddEvent(claim, Ago(startDaysAgo + 6), "Claim created");
            AddEvent(claim, Ago(startDaysAgo + 5), "Status changed from New to Liability review");
            AddEvent(claim, Ago(startDaysAgo + 4), "Liability recorded as Accepted");
            claim.Hires.Add(new Hire { Vehicle = vehicle, StartDate = start, EndDate = null, DailyRate = vehicle.DailyRate });
            AddEvent(claim, Ago(startDaysAgo), $"Vehicle {vehicle.Registration} allocated from {Formats.Date(start)} at {Formats.Money(vehicle.DailyRate)} per day");
            AddEvent(claim, Ago(startDaysAgo), "Status changed from Liability review to On hire");
            AddTask(claim, "Chase liability", start.AddDays(-2), start.AddDays(-1));
        }

        AddOnHireClaim(13, vehicles[0], 35, RepairStatus.Booked, 3);    // Alert — 36 days today
        AddOnHireClaim(14, vehicles[1], 20, RepairStatus.InRepair, 5);  // Warning — 21 days today
        AddOnHireClaim(15, vehicles[2], 5, RepairStatus.InRepair, 2);   // 6 days today
        // Claim 16 uses WM42 KKK rather than NB24 DDD, whose plate is already expired (R5).
        AddOnHireClaim(16, vehicles[9], 1, RepairStatus.NotReported, null); // 2 days today
        AddOnHireClaim(17, vehicles[4], 12, RepairStatus.Booked, 7);    // 13 days today
        AddOnHireClaim(18, vehicles[5], 8, RepairStatus.Complete, null); // 9 days today
        AddOnHireClaim(19, vehicles[6], 2, RepairStatus.NotReported, null); // 3 days today
        AddOnHireClaim(20, vehicles[7], 10, RepairStatus.Booked, 4);    // 11 days today

        // 21-30: Closed hires. 21-25 Hire ended, 26-30 Invoiced.
        void AddClosedHireClaim(int number, Vehicle vehicle, int startDaysAgo, int hireDays, bool invoiced, RepairStatus repair)
        {
            var start = today.AddDays(-startDaysAgo);
            var end = start.AddDays(hireDays - 1);
            var claim = AddClaim(
                number,
                invoiced ? ClaimStatus.Invoiced : ClaimStatus.HireEnded,
                LiabilityStatus.Accepted,
                vehicle.LicensingAuthority,
                startDaysAgo + 6,
                repair);
            var created = Ago(startDaysAgo + 5);
            AddEvent(claim, created, "Claim created");
            AddEvent(claim, created.AddDays(1), "Status changed from New to Liability review");
            AddEvent(claim, created.AddDays(2), "Liability recorded as Accepted");
            var hire = new Hire { Vehicle = vehicle, StartDate = start, EndDate = end, DailyRate = vehicle.DailyRate };
            claim.Hires.Add(hire);
            AddEvent(claim, created.AddDays(3), $"Vehicle {vehicle.Registration} allocated from {Formats.Date(start)} at {Formats.Money(vehicle.DailyRate)} per day");
            AddEvent(claim, created.AddDays(4), "Status changed from Liability review to On hire");

            var endedDaysAgo = Math.Max(0, startDaysAgo - hireDays + 1);
            var endedAt = Ago(endedDaysAgo);
            var days = HireCalculator.HireDays(hire, today);
            var charge = HireCalculator.Charge(hire, today);
            AddEvent(claim, endedAt, $"Hire ended on {Formats.Date(end)} — {days} day{(days == 1 ? string.Empty : "s")}, charge {Formats.Money(charge)}");
            AddEvent(claim, endedAt, "Status changed from On hire to Hire ended");
            if (invoiced)
            {
                AddEvent(claim, endedAt.AddDays(1), "Payment pack issued — status changed to Invoiced");
            }

            AddTask(claim, "Chase liability", start.AddDays(-2), start.AddDays(-1));
        }

        AddClosedHireClaim(21, vehicles[9], 120, 6, invoiced: false, RepairStatus.Complete);   // WM42 KKK
        AddClosedHireClaim(22, vehicles[10], 110, 7, invoiced: false, RepairStatus.Complete);  // WM43 LLL
        AddClosedHireClaim(23, vehicles[11], 100, 11, invoiced: false, RepairStatus.Complete); // WM44 MMM
        AddClosedHireClaim(24, vehicles[9], 90, 11, invoiced: false, RepairStatus.Complete);   // WM42 KKK
        AddClosedHireClaim(25, vehicles[10], 80, 11, invoiced: false, RepairStatus.InRepair);  // WM43 LLL

        AddClosedHireClaim(26, vehicles[11], 70, 13, invoiced: true, RepairStatus.Complete);   // WM44 MMM
        AddClosedHireClaim(27, vehicles[0], 60, 11, invoiced: true, RepairStatus.Complete);    // NB21 AAA
        AddClosedHireClaim(28, vehicles[1], 58, 14, invoiced: true, RepairStatus.Complete);    // NB22 BBB
        AddClosedHireClaim(29, vehicles[10], 50, 26, invoiced: true, RepairStatus.Complete);   // WM43 LLL
        AddClosedHireClaim(30, vehicles[11], 45, 6, invoiced: true, RepairStatus.Complete);    // WM44 MMM

        // A non-overdue open task so the task diary has work in progress.
        AddTask(c8, "Obtain repair estimate", today.AddDays(4));

        await db.SaveChangesAsync(ct);
    }

    private static Vehicle NewVehicle(
        string registration,
        VehicleClass vehicleClass,
        LicensingAuthority authority,
        DateOnly plateExpiry,
        decimal dailyRate,
        VehicleCheckStatus motStatus,
        VehicleCheckStatus taxStatus) => new()
    {
        Registration = registration,
        Class = vehicleClass,
        LicensingAuthority = authority,
        PlateExpiry = plateExpiry,
        DailyRate = dailyRate,
        MotStatus = motStatus,
        TaxStatus = taxStatus,
    };
}
