// Zet gebruikers, feesten en foto's over van Supabase naar Postgres en Hetzner S3. Zie README.md.
// Leest enkel uit Supabase. Kan herhaald worden, ook naar een andere database: foto's die al op S3 staan, worden niet opnieuw gekopieerd.
using System.Net.Http.Headers;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using PartySnaps.Web.Data;
using PartySnaps.Web.Services;

var config = new ConfigurationBuilder()
    .AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Storage:S3:ServiceUrl"] = "https://nbg1.your-objectstorage.com",
        ["Storage:S3:Region"] = "nbg1",
        ["Storage:S3:BucketName"] = "mosp-partysnaps",
        ["Storage:S3:Prefix"] = "partysnaps_eu",
    })
    .AddUserSecrets(System.Reflection.Assembly.GetExecutingAssembly())
    .AddEnvironmentVariables()
    .Build();
string Required(string key) => config[key] is { Length: > 0 } v ? v : throw new InvalidOperationException($"{key} is niet ingesteld.");

var storage = new PhotoStorage(config);
var supabaseUrl = Required("Supabase:Url").TrimEnd('/');
using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };

// Feestfoto's zijn privé: stop als de map zonder login leesbaar is
var probe = storage.KeyFor(Guid.Empty, "probe.txt");
await storage.UploadAsync(probe, new MemoryStream(Encoding.UTF8.GetBytes("probe")), "text/plain");
try
{
    using var response = await http.GetAsync(storage.PublicUrlBase + probe);
    if (response.IsSuccessStatusCode)
    {
        Console.Error.WriteLine("GESTOPT: bestanden in deze map zijn voor iedereen leesbaar. Maak de bucket of map eerst privé.");
        return 1;
    }
}
finally { await storage.DeleteAsync(probe); }

// Een nieuwe secret key (sb_secret_...) mag enkel in apikey; de oude service_role key (eyJ...) moet ook als Bearer
var supabaseKey = Required("Supabase:ServiceRoleKey").Trim();
http.DefaultRequestHeaders.Add("apikey", supabaseKey);
if (supabaseKey.StartsWith("eyJ")) http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", supabaseKey);

var dbOptions = new DbContextOptionsBuilder<AppDb>().UseNpgsql(Required("ConnectionStrings:DefaultConnection")).Options;
await using var source = new NpgsqlConnection(Required("Supabase:ConnectionString"));
await source.OpenAsync();
await using var db = new AppDb(dbOptions);
await db.Database.MigrateAsync();

static string? Text(NpgsqlDataReader r, string column) => r[column] as string;
static DateTimeOffset Time(NpgsqlDataReader r, string column) => new((DateTime)r[column], TimeSpan.Zero);

var users = await db.Users.ToDictionaryAsync(u => u.Id);
await using (var command = new NpgsqlCommand("select id, email, encrypted_password, created_at from auth.users where email is not null and deleted_at is null", source))
await using (var r = await command.ExecuteReaderAsync())
    while (await r.ReadAsync())
    {
        var id = (Guid)r["id"];
        if (!users.TryGetValue(id, out var user))
        {
            users[id] = user = new AppUser { Id = id, SecurityStamp = Guid.NewGuid().ToString(), LockoutEnabled = true };
            db.Users.Add(user);
        }
        user.Email = user.UserName = Text(r, "email");
        user.NormalizedEmail = user.NormalizedUserName = user.Email!.ToUpperInvariant();
        user.CreatedAt = Time(r, "created_at");
        // Een wachtwoord dat al op de nieuwe site gebruikt is, blijft staan
        if (user.PasswordHash is null || user.PasswordHash.StartsWith("$2"))
            user.PasswordHash = Text(r, "encrypted_password") is { Length: > 0 } hash ? hash : null;
    }

var parties = await db.Parties.ToDictionaryAsync(p => p.Id);
await using (var command = new NpgsqlCommand("select *, referral_code::text ref, discount_code::text disc from public.parties", source))
await using (var r = await command.ExecuteReaderAsync())
    while (await r.ReadAsync())
    {
        var id = (Guid)r["id"];
        if (r["user_id"] is not Guid userId || !users.ContainsKey(userId) || r["party_date"] is not (DateTime or DateOnly))
        {
            Console.WriteLine($"Feest {id} overgeslagen: geen gebruiker of datum");
            continue;
        }
        if (!parties.TryGetValue(id, out var party))
        {
            parties[id] = party = new Party { Id = id };
            db.Parties.Add(party);
        }
        party.UserId = userId;
        party.Name = Text(r, "party_name") ?? "";
        party.Slug = Text(r, "party_slug")!;
        party.Date = r["party_date"] is DateOnly d ? d : DateOnly.FromDateTime((DateTime)r["party_date"]);
        party.Venue = Text(r, "venue") ?? "";
        party.AdditionalInfo = Text(r, "additional_info");
        party.ReferralName = Text(r, "referral_name");
        party.ReferralCode = Text(r, "ref");
        party.DiscountCode = Text(r, "disc");
        party.Package = Text(r, "package") ?? "basic";
        party.IsPaid = Text(r, "payment_status") == "paid";
        party.PaymentId = Text(r, "payment_id");
        party.IsActive = r["party_active"] as bool? ?? true;
        party.GalleryPublic = r["gallery_public"] as bool? ?? false;
        party.CreatedAt = Time(r, "created_at");
    }
await db.SaveChangesAsync();
Console.WriteLine($"{users.Count} gebruikers en {parties.Count} feesten in de nieuwe database");

var done = await db.Photos.Select(p => p.Key).ToHashSetAsync();
var todo = new List<(string Name, Photo Photo)>();
var total = 0;
var skipped = 0;
await using (var command = new NpgsqlCommand("""
    select name, created_at, metadata->>'mimetype' mime, (metadata->>'size')::bigint size
    from storage.objects where bucket_id = 'pictures' and name not like '%/.init' order by created_at
    """, source))
await using (var r = await command.ExecuteReaderAsync())
    while (await r.ReadAsync())
    {
        var name = (string)r["name"];
        if (name.Split('/') is not [var folder, var file] || !Guid.TryParse(folder, out var partyId) || !parties.ContainsKey(partyId))
        {
            skipped++;
            continue;
        }
        total++;
        var key = storage.KeyFor(partyId, file);
        if (!done.Contains(key))
            todo.Add((name, new Photo { PartyId = partyId, Key = key, ContentType = Text(r, "mime") ?? "application/octet-stream", Size = (long)r["size"], CreatedAt = Time(r, "created_at") }));
    }
Console.WriteLine($"{total} foto's in Supabase, {todo.Count} nog over te zetten ({todo.Sum(t => t.Photo.Size) / 1024 / 1024} MB); {skipped} bestanden zonder feest overgeslagen");

var stored = await storage.ListAsync();
Console.WriteLine($"{todo.Count(t => stored.GetValueOrDefault(t.Photo.Key, -1) == t.Photo.Size)} daarvan staan al op S3 en worden enkel in de database gezet");

int copied = 0, failed = 0;
await Parallel.ForEachAsync(todo, new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (item, ct) =>
{
    try
    {
        if (stored.GetValueOrDefault(item.Photo.Key, -1) != item.Photo.Size)
        {
            var url = $"{supabaseUrl}/storage/v1/object/pictures/{string.Join('/', item.Name.Split('/').Select(Uri.EscapeDataString))}";
            var bytes = await http.GetByteArrayAsync(url, ct);
            if (bytes.Length != item.Photo.Size) throw new InvalidDataException($"{bytes.Length} bytes in plaats van {item.Photo.Size}");
            await storage.UploadAsync(item.Photo.Key, new MemoryStream(bytes), item.Photo.ContentType, ct);
        }
        await using var photoDb = new AppDb(dbOptions);
        photoDb.Photos.Add(item.Photo);
        await photoDb.SaveChangesAsync(ct);
        if (Interlocked.Increment(ref copied) % 50 == 0) Console.WriteLine($"{copied}/{todo.Count}");
    }
    catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
    {
        Interlocked.Increment(ref failed);
        Console.Error.WriteLine($"MISLUKT {item.Name}: {ex.Message}");
    }
});
Console.WriteLine($"Klaar: {copied} foto's overgezet, {failed} mislukt, {await db.Photos.CountAsync()} van {total} in de nieuwe opslag");
return failed == 0 ? 0 : 1;
