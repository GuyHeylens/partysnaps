using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PartySnaps.Web.Data;

namespace PartySnaps.Web.Services;

/// <param name="MaxPhotos">null = onbeperkt</param>
public record Package(string Name, int? MaxPhotos, int StorageMb, int Price)
{
    public static readonly Package[] All =
    [
        new("basic", 100, 1000, 10),
        new("premium", 500, 5000, 25),
        new("luxury", null, 10000, 50),
    ];

    public static Package Get(string name) => All.First(p => p.Name == name);

    public bool HasGallery => Name != "basic";
}

/// <summary>Foutmeldingen zijn sleutels onder partyForm.fields.</summary>
public class PartyForm : IValidatableObject
{
    [Required(ErrorMessage = "partyNameError"), StringLength(100, MinimumLength = 2, ErrorMessage = "partyNameError")]
    public string Name { get; set; } = "";
    [Required(ErrorMessage = "partyDateError")]
    public DateOnly? Date { get; set; }
    [Required(ErrorMessage = "venueError"), StringLength(200, MinimumLength = 2, ErrorMessage = "venueError")]
    public string Venue { get; set; } = "";
    [Required(ErrorMessage = "partySlugMissing"), StringLength(100, MinimumLength = 2, ErrorMessage = "partySlugMissing")]
    [RegularExpression("[a-z0-9-]+", ErrorMessage = "partySlugMissing")]
    public string Slug { get; set; } = "";
    [StringLength(2000)] public string? AdditionalInfo { get; set; }
    [StringLength(200)] public string? ReferralName { get; set; }
    [StringLength(100)] public string? ReferralCode { get; set; }
    [StringLength(100)] public string? DiscountCode { get; set; }
    public string Package { get; set; } = "basic";

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (Date < PartyService.Today) yield return new("partyDateError", [nameof(Date)]);
        if (Services.Package.All.All(p => p.Name != Package)) yield return new("package", [nameof(Package)]);
    }
}

public partial class PartyService(IDbContextFactory<AppDb> dbFactory)
{
    static readonly TimeZoneInfo Brussels = TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");

    public static DateOnly Today => DateOnly.FromDateTime(ToLocal(DateTimeOffset.UtcNow).DateTime);

    public static DateTimeOffset ToLocal(DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, Brussels);

    /// <summary>Gasten kunnen opladen tot en met de dag na het feest.</summary>
    public static bool UploadOpen(Party party) => Today <= party.Date.AddDays(1);

    public async Task<Party?> GetLatestAsync(Guid userId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Parties.AsNoTracking().Where(p => p.UserId == userId)
            .OrderByDescending(p => p.CreatedAt).FirstOrDefaultAsync();
    }

    public async Task<Party?> FindBySlugAsync(string slug)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Parties.AsNoTracking().FirstOrDefaultAsync(p => p.Slug == slug && p.IsActive && p.IsPaid);
    }

    /// <summary>Bewaart het nog niet betaalde feest van de gebruiker, of maakt er een. Geeft null als de slug al bestaat.</summary>
    public async Task<Party?> SaveUnpaidAsync(Guid userId, PartyForm form)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var party = await db.Parties.Where(p => p.UserId == userId && !p.IsPaid)
            .OrderByDescending(p => p.CreatedAt).FirstOrDefaultAsync();
        if (party is null)
            db.Parties.Add(party = new Party { UserId = userId });

        party.Name = form.Name.Trim();
        party.Date = form.Date!.Value;
        party.Venue = form.Venue.Trim();
        party.Slug = form.Slug;
        party.AdditionalInfo = NullIfEmpty(form.AdditionalInfo);
        party.ReferralName = NullIfEmpty(form.ReferralName);
        party.ReferralCode = NullIfEmpty(form.ReferralCode);
        party.DiscountCode = NullIfEmpty(form.DiscountCode);
        party.Package = form.Package;
        party.GalleryPublic = Package.Get(form.Package).HasGallery;
        try
        {
            await db.SaveChangesAsync();
            return party;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return null;
        }
    }

    public async Task SetGalleryPublicAsync(Guid userId, Guid partyId, bool value)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.Parties.Where(p => p.Id == partyId && p.UserId == userId && p.Package != "basic")
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.GalleryPublic, value));
    }

    public async Task<(int Count, long Bytes)> GetUsageAsync(Guid partyId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var photos = db.Photos.Where(p => p.PartyId == partyId);
        return (await photos.CountAsync(), await photos.SumAsync(p => p.Size));
    }

    public async Task<List<Photo>> GetPhotosAsync(Guid partyId, int skip = 0, int take = int.MaxValue)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Photos.AsNoTracking().Where(p => p.PartyId == partyId)
            .OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id).Skip(skip).Take(take).ToListAsync();
    }

    public static string Slugify(string text)
    {
        var plain = string.Concat(text.ToLowerInvariant().Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
        return Whitespace().Replace(NotSlug().Replace(plain, "").Trim(), "-");
    }

    static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    [GeneratedRegex(@"[^a-z0-9\s-]")] private static partial Regex NotSlug();
    [GeneratedRegex(@"\s+")] private static partial Regex Whitespace();
}
