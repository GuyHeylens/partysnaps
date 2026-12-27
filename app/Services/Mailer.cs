namespace PartySnaps.Web.Services;

public class Mailer(IHttpClientFactory http, IConfiguration config, IHostEnvironment env, ILogger<Mailer> logger)
{
    // Platte tekst: in html-mails vervangt Brevo elke link door een trackinglink, en dat adres heeft een verlopen certificaat
    public async Task SendAsync(string to, string subject, string text)
    {
        var apiKey = config["Brevo:ApiKey"];
        if (string.IsNullOrEmpty(apiKey))
        {
            // Lokaal staat de mail in de log; in productie enkel de melding, want een mail kan een resetlink bevatten
            if (env.IsDevelopment()) logger.LogInformation("Mail aan {To}: {Subject}\n{Text}", to, subject, text);
            else logger.LogError("Brevo:ApiKey is niet ingesteld; mail niet verstuurd");
            return;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.brevo.com/v3/smtp/email");
        request.Headers.Add("api-key", apiKey);
        request.Content = JsonContent.Create(new
        {
            sender = new { name = "PartySnaps", email = config["Email:From"] },
            to = new[] { new { email = to } },
            subject,
            textContent = text,
        });
        using var response = await http.CreateClient().SendAsync(request);
        if (!response.IsSuccessStatusCode)
            logger.LogError("Brevo gaf {Status}: {Body}", response.StatusCode, await response.Content.ReadAsStringAsync());
    }
}
