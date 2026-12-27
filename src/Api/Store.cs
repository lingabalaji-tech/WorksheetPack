using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace WorksheetPack;

public sealed class Store(DbContextOptions<Store> options) : IdentityDbContext<IdentityUser>(options)
{
    public DbSet<Purchase> Purchases => Set<Purchase>();
    public DbSet<Allowance> Allowances => Set<Allowance>();
    public DbSet<Download> Downloads => Set<Download>();
    public DbSet<Notice> Notices => Set<Notice>();
    public DbSet<BrowserSession> BrowserSessions => Set<BrowserSession>();
    public DbSet<SavedPack> SavedPacks => Set<SavedPack>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<SavedPack>().HasOne<IdentityUser>().WithMany().HasForeignKey(p => p.AccountId);
        model.Entity<BrowserSession>().HasIndex(s => s.IdleUntil);
        model.Entity<BrowserSession>().HasOne<IdentityUser>().WithMany().HasForeignKey(s => s.AccountId);
        model.Entity<Purchase>().HasIndex(x => x.Provider).IsUnique().HasFilter("[Provider] IS NOT NULL");
        model.Entity<Purchase>().HasIndex(x => new { x.Owner, x.Plan }).IsUnique().HasFilter("[Open] = 1");
        model.Entity<Allowance>().HasIndex(x => new { x.OrderId, x.End }).IsUnique();
        model.Entity<Download>().HasIndex(x => new { x.Owner, x.Fingerprint }).IsUnique();
        model.Entity<Download>().HasIndex(x => new { x.Owner, x.Slot }).IsUnique();
        model.Entity<Notice>().HasIndex(x => new { x.Owner, x.Created });
        model.Entity<Allowance>().HasOne<Purchase>().WithMany().HasForeignKey(x => x.OrderId);
        model.Entity<Download>().HasOne<Allowance>().WithMany().HasForeignKey(x => x.Payment);
    }
}

public class Purchase
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Owner { get; set; }
    public required string Plan { get; set; }
    public required int Amount { get; set; }
    public long Created { get; set; }
    public string? Provider { get; set; }
    public string? Link { get; set; }
    public bool Open { get; set; } = true;
    public string Status { get; set; } = "creating";
    public string? ProviderPlan { get; set; }
}

public class Allowance
{
    public required string Id { get; set; }
    public required string Owner { get; set; }
    public Guid OrderId { get; set; }
    public long End { get; set; }
    public long Issued { get; set; }
    public int Quota { get; set; }
    public bool Current { get; set; } = true;
}

public class Download
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Owner { get; set; }
    public required string Fingerprint { get; set; }
    public required string Slot { get; set; }
    public required string Plan { get; set; }
    public string? Payment { get; set; }
    public long Created { get; set; }
    public required string Document { get; set; }
}

public class Notice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Owner { get; set; }
    public required string Message { get; set; }
    public long Created { get; set; }
    public bool Read { get; set; }
}
