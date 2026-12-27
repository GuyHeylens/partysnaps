using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PartySnaps.Web.Data;

namespace PartySnaps.Web.Services;

public partial class MollieService(HttpClient http, IConfiguration config, IDbContextFactory<AppDb> dbFactory, Texts texts, ILogger<MollieService> logger)
{
    /// <summary>Maakt een betaling voor het gekozen pakket en geeft de betaalpagina van Mollie terug.</summary>
    public async Task<string> CreatePaymentAsync(Party party)
    {
        var package = Package.Get(party.Package);
        var baseUrl = config["App:BaseUrl"]!.TrimEnd('/');
        var payment = await SendAsync(HttpMethod.Post, "payments", new
        {
            amount = new { currency = "EUR", value = package.Price.ToString("0.00", CultureInfo.InvariantCulture) },
            description = $"PartySnaps {package.Name} - {party.Name}",
            redirectUrl = $"{baseUrl}/payment/return",
            // Mollie weigert een adres dat het niet kan bereiken; lokaal volstaat de controle bij terugkeer
            webhookUrl = new Uri(baseUrl).IsLoopback ? null : $"{baseUrl}/api/webhooks/mollie",
            locale = texts.Language switch { "nl" => "nl_BE", "fr" => "fr_BE", "de" => "de_DE", _ => "en_GB" },
            metadata = new { partyId = party.Id, package = package.Name },
        }) ?? throw new HttpRequestException("Mollie gaf geen betaling terug.");

        var id = payment.GetProperty("id").GetString();
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.Parties.Where(p => p.Id == party.Id && !p.IsPaid)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.PaymentId, id));
        return payment.GetProperty("_links").GetProperty("checkout").GetProperty("href").GetString()!;
    }

    /// <summary>
    /// Vraagt de status op bij Mollie en zet het feest op betaald als dat klopt. Feest en pakket komen uit de
    /// metadata van de betaling: wie na het starten van de betaling een duurder pakket kiest, krijgt wat betaald is.
    /// </summary>
    public async Task SyncPaymentAsync(string paymentId)
    {
        if (!PaymentIdFormat().IsMatch(paymentId)) return;
        if (await SendAsync(HttpMethod.Get, $"payments/{paymentId}") is not { } payment) return;
        if (payment.GetProperty("status").GetString() != "paid") return;
        if (!payment.TryGetProperty("metadata", out var metadata) || metadata.ValueKind != JsonValueKind.Object
            || !metadata.TryGetProperty("partyId", out var partyIdJson) || !partyIdJson.TryGetGuid(out var partyId))
            return;

        var package = Package.Get(metadata.GetProperty("package").GetString()!);
        await using var db = await dbFactory.CreateDbContextAsync();
        var updated = await db.Parties.Where(p => p.Id == partyId && !p.IsPaid).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.IsPaid, true)
            .SetProperty(p => p.PaymentId, paymentId)
            .SetProperty(p => p.Package, package.Name)
            .SetProperty(p => p.GalleryPublic, package.HasGallery));
        if (updated == 0 && !await db.Parties.AnyAsync(p => p.Id == partyId && p.PaymentId == paymentId))
            logger.LogWarning("Betaling {PaymentId} is betaald, maar feest {PartyId} was al betaald of bestaat niet: terugbetalen?", paymentId, partyId);
    }

    async Task<JsonElement?> SendAsync(HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, config["Mollie:ApiUrl"] + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config["Mollie:ApiKey"]);
        if (body is not null) request.Content = JsonContent.Create(body, options: JsonOptions);
        using var response = await http.SendAsync(request);
        if (method == HttpMethod.Get && response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Mollie gaf {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    [GeneratedRegex(@"^tr_\w{1,64}\z")] private static partial Regex PaymentIdFormat();
}
