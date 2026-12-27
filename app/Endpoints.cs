using System.IO.Compression;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PartySnaps.Web.Data;
using PartySnaps.Web.Services;
using QRCoder;

namespace PartySnaps.Web;

public static class Endpoints
{
    public const int MaxPhotoBytes = 25 * 1024 * 1024;

    public static Guid UserId(this ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    /// <summary>Enkel een pad binnen de site, zodat een link niet naar een andere site kan doorsturen.</summary>
    public static string LocalPath(string? url, string fallback) =>
        url is ['/', ..] && !url.StartsWith("//") && !url.StartsWith("/\\") && !url.Any(char.IsControl) ? url : fallback;

    public static void MapPartySnaps(this WebApplication app)
    {
        app.MapGet("/culture", (string lang, string? returnUrl, HttpContext ctx) =>
        {
            if (Texts.Languages.Contains(lang))
                ctx.Response.Cookies.Append(CookieRequestCultureProvider.DefaultCookieName,
                    CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(lang)),
                    new CookieOptions { MaxAge = TimeSpan.FromDays(365), IsEssential = true, SameSite = SameSiteMode.Lax, Secure = ctx.Request.IsHttps });
            return Results.LocalRedirect(LocalPath(returnUrl, "/"));
        });

        app.MapPost("/logout", async (HttpContext ctx, IAntiforgery antiforgery, SignInManager<AppUser> signIn) =>
        {
            if (await antiforgery.IsRequestValidAsync(ctx)) await signIn.SignOutAsync();
            return Results.LocalRedirect("/");
        });

        // Betalen: Mollie meldt enkel een id; de status vragen we altijd zelf op bij Mollie
        app.MapPost("/api/webhooks/mollie", async ([FromForm] string id, MollieService mollie) =>
        {
            await mollie.SyncPaymentAsync(id);
            return Results.Ok();
        }).DisableAntiforgery();

        app.MapGet("/payment/return", async (ClaimsPrincipal user, PartyService parties, MollieService mollie, ILogger<MollieService> logger) =>
        {
            var party = await parties.GetLatestAsync(user.UserId());
            if (party is { IsPaid: false, PaymentId: { } paymentId })
            {
                try { await mollie.SyncPaymentAsync(paymentId); }
                // De webhook brengt de status alsnog in orde
                catch (HttpRequestException ex) { logger.LogError(ex, "Status van {PaymentId} niet opgehaald", paymentId); }
            }
            return Results.LocalRedirect("/userdashboard");
        }).RequireAuthorization();

        app.MapPost("/api/parties/{slug}/photos", UploadPhoto)
            .DisableAntiforgery() // anoniem formulier zonder cookies, dus niets om te misbruiken
            .WithMetadata(new RequestSizeLimitAttribute(MaxPhotoBytes + 64 * 1024));

        // Voor de diavoorstelling: alle foto's, oudste eerst
        app.MapGet("/api/parties/{slug}/photos", async (string slug, PartyService parties) =>
        {
            if (await parties.FindBySlugAsync(slug) is not { GalleryPublic: true } party) return Results.NotFound();
            var photos = await parties.GetPhotosAsync(party.Id);
            return Results.Ok(photos.AsEnumerable().Reverse().Select(p => p.Id));
        });

        // Vast adres per foto; controleert de toegang en stuurt door naar een tijdelijke link
        app.MapGet("/photos/{id:guid}", async (Guid id, ClaimsPrincipal user, AppDb db, PhotoStorage storage, HttpContext ctx) =>
        {
            var userId = user.Identity?.IsAuthenticated == true ? user.UserId() : Guid.Empty;
            var key = await (from photo in db.Photos
                             join party in db.Parties on photo.PartyId equals party.Id
                             where photo.Id == id && (party.UserId == userId || party.GalleryPublic && party.IsActive && party.IsPaid)
                             select photo.Key).FirstOrDefaultAsync();
            if (key is null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "private, max-age=3600";
            return Results.Redirect(storage.GetUrl(key));
        });

        app.MapGet("/parties/{id:guid}/photos.zip", async (Guid id, ClaimsPrincipal user, AppDb db, PhotoStorage storage, HttpContext ctx) =>
        {
            var userId = user.UserId();
            var party = await db.Parties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.UserId == userId);
            if (party is null) return Results.NotFound();
            var photos = await db.Photos.AsNoTracking().Where(p => p.PartyId == id).OrderBy(p => p.CreatedAt).ToListAsync();

            // ZipArchive schrijft bij het sluiten van elk bestand nog enkele bytes synchroon, ook via de async-methodes
            ctx.Features.GetRequiredFeature<IHttpBodyControlFeature>().AllowSynchronousIO = true;
            return Results.Stream(async output =>
            {
                // Foto's zijn al gecomprimeerd; rechtstreeks doorsturen zonder alles in het geheugen te laden
                await using var zip = await ZipArchive.CreateAsync(output, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null);
                foreach (var photo in photos)
                {
                    await using var source = await storage.OpenAsync(photo.Key, ctx.RequestAborted);
                    await using var target = await zip.CreateEntry(Path.GetFileName(photo.Key), CompressionLevel.NoCompression).OpenAsync(ctx.RequestAborted);
                    await source.CopyToAsync(target, ctx.RequestAborted);
                }
            }, "application/zip", $"{party.Slug}.zip");
        }).RequireAuthorization();

        app.MapGet("/parties/{id:guid}/qr.png", async (Guid id, ClaimsPrincipal user, AppDb db, IConfiguration config) =>
        {
            var userId = user.UserId();
            var slug = await db.Parties.Where(p => p.Id == id && p.UserId == userId && p.IsPaid).Select(p => p.Slug).FirstOrDefaultAsync();
            if (slug is null) return Results.NotFound();
            using var data = QRCodeGenerator.GenerateQrCode($"{config["App:BaseUrl"]!.TrimEnd('/')}/photo-upload/{slug}", QRCodeGenerator.ECCLevel.M);
            return Results.Bytes(new PngByteQRCode(data).GetGraphic(20), "image/png");
        }).RequireAuthorization();
    }

    static async Task<IResult> UploadPhoto(string slug, IFormFile file, PartyService parties, AppDb db, PhotoStorage storage, CancellationToken ct)
    {
        if (await parties.FindBySlugAsync(slug) is not { } party) return Results.NotFound();
        if (!PartyService.UploadOpen(party)) return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (file.Length > MaxPhotoBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        if (Package.Get(party.Package).MaxPhotos is { } max && await db.Photos.CountAsync(p => p.PartyId == party.Id, ct) >= max)
            return Results.Conflict();

        await using var stream = file.OpenReadStream();
        var header = new byte[12];
        await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
        if (DetectImage(header) is not var (extension, contentType)) return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        stream.Position = 0;

        var photo = new Photo { PartyId = party.Id, ContentType = contentType, Size = file.Length };
        photo.Key = storage.KeyFor(party.Id, $"{photo.Id}.{extension}");
        await storage.UploadAsync(photo.Key, stream, contentType, ct);
        db.Photos.Add(photo);
        await db.SaveChangesAsync(CancellationToken.None);
        return Results.NoContent();
    }

    /// <summary>Kijkt naar de inhoud; naam en type uit de browser zijn niet te vertrouwen.</summary>
    static (string Extension, string ContentType)? DetectImage(ReadOnlySpan<byte> h) => h switch
    {
        [0xFF, 0xD8, 0xFF, ..] => ("jpg", "image/jpeg"),
        [0x89, (byte)'P', (byte)'N', (byte)'G', ..] => ("png", "image/png"),
        [(byte)'G', (byte)'I', (byte)'F', (byte)'8', ..] => ("gif", "image/gif"),
        [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] => ("webp", "image/webp"),
        _ => null,
    };
}
