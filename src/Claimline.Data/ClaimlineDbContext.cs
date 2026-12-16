using Claimline.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Claimline.Data;

public class ClaimlineDbContext(DbContextOptions<ClaimlineDbContext> options) : DbContext(options)
{
    public DbSet<Claim> Claims => Set<Claim>();
    public DbSet<Driver> Drivers => Set<Driver>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<Hire> Hires => Set<Hire>();
    public DbSet<ClaimEvent> Events => Set<ClaimEvent>();
    public DbSet<ClaimTask> Tasks => Set<ClaimTask>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Claim>(e =>
        {
            e.Property(c => c.Reference).HasMaxLength(20).IsRequired();
            e.HasIndex(c => c.Reference).IsUnique();
            e.Property(c => c.Status).HasConversion<string>().HasMaxLength(30);
            e.Property(c => c.Liability).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.AccidentLocation).HasMaxLength(200).IsRequired();
            e.Property(c => c.ThirdPartyInsurer).HasMaxLength(120).IsRequired();
            e.Property(c => c.RepairStatus).HasConversion<string>().HasMaxLength(20);
            e.HasOne(c => c.Driver)
                .WithMany(d => d.Claims)
                .HasForeignKey(c => c.DriverId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Driver>(e =>
        {
            e.Property(d => d.Name).HasMaxLength(120).IsRequired();
            e.Property(d => d.Phone).HasMaxLength(40).IsRequired();
            e.Property(d => d.LicensingAuthority).HasConversion<string>().HasMaxLength(20);
            e.Property(d => d.BadgeNumber).HasMaxLength(40).IsRequired();
        });

        modelBuilder.Entity<Vehicle>(e =>
        {
            e.Property(v => v.Registration).HasMaxLength(20).IsRequired();
            e.HasIndex(v => v.Registration).IsUnique();
            e.Property(v => v.Class).HasConversion<string>().HasMaxLength(30);
            e.Property(v => v.LicensingAuthority).HasConversion<string>().HasMaxLength(20);
            e.Property(v => v.DailyRate).HasPrecision(18, 2);
            e.Property(v => v.MotStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(v => v.TaxStatus).HasConversion<string>().HasMaxLength(20);
        });

        modelBuilder.Entity<Hire>(e =>
        {
            e.Property(h => h.DailyRate).HasPrecision(18, 2);
            e.HasIndex(h => h.ClaimId).IsUnique();
            e.HasOne(h => h.Claim)
                .WithMany(c => c.Hires)
                .HasForeignKey(h => h.ClaimId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(h => h.Vehicle)
                .WithMany(v => v.Hires)
                .HasForeignKey(h => h.VehicleId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ClaimEvent>(e =>
        {
            e.Property(ev => ev.User).HasMaxLength(60).IsRequired();
            e.Property(ev => ev.Description).HasMaxLength(500).IsRequired();
            e.HasOne(ev => ev.Claim)
                .WithMany(c => c.Events)
                .HasForeignKey(ev => ev.ClaimId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ClaimTask>(e =>
        {
            e.Property(t => t.Title).HasMaxLength(200).IsRequired();
            e.HasOne(t => t.Claim)
                .WithMany(c => c.Tasks)
                .HasForeignKey(t => t.ClaimId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>Used only by `dotnet ef` at design time to generate migrations; never connects to a database.</summary>
public sealed class ClaimlineDbContextFactory : IDesignTimeDbContextFactory<ClaimlineDbContext>
{
    public ClaimlineDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ClaimlineDbContext>()
            .UseSqlServer("Server=localhost;Database=ClaimlineDesignTime;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        return new ClaimlineDbContext(options);
    }
}
