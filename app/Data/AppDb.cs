using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace PartySnaps.Web.Data;

public class AppUser : IdentityUser<Guid>
{
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class Party
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string Name { get; set; } = "";
    public string Slug { get; set; } = "";
    public DateOnly Date { get; set; }
    public string Venue { get; set; } = "";
    public string? AdditionalInfo { get; set; }
    public string? ReferralName { get; set; }
    public string? ReferralCode { get; set; }
    public string? DiscountCode { get; set; }
    public string Package { get; set; } = "basic";
    public bool IsPaid { get; set; }
    public string? PaymentId { get; set; }
    public bool IsActive { get; set; } = true;
    public bool GalleryPublic { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class Photo
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PartyId { get; set; }
    /// <summary>Volledige sleutel in de S3-bucket.</summary>
    public string Key { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class AppDb(DbContextOptions<AppDb> options) : IdentityUserContext<AppUser, Guid>(options)
{
    public DbSet<Party> Parties => Set<Party>();
    public DbSet<Photo> Photos => Set<Photo>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.Entity<Party>(e =>
        {
            e.HasIndex(p => p.Slug).IsUnique();
            e.HasOne<AppUser>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Photo>(e =>
        {
            e.HasIndex(p => p.Key).IsUnique();
            e.HasIndex(p => new { p.PartyId, p.CreatedAt });
            e.HasOne<Party>().WithMany().HasForeignKey(p => p.PartyId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
