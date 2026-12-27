# PartySnaps

Blazor Server (.NET 10) met PostgreSQL, foto's op Hetzner Object Storage en betalingen via Mollie.

- `app/` de website
- `migrate/` eenmalige overzetting vanuit Supabase

## Lokaal starten

Nodig: .NET 10 SDK, Node.js en Docker.

```
docker compose -f docker-compose.dev.yml up -d
```

Open daarna `PartySnaps.slnx` in Visual Studio en start `PartySnaps.Web`. Database en foto-opslag draaien lokaal in Docker.
Mails (wachtwoord vergeten) verschijnen lokaal in de log. Voor betalen: rechtsklik op `PartySnaps.Web` > Manage User Secrets en plak:

```json
{
  "Mollie:ApiKey": "test_..."
}
```

Laat sleutels die je niet gebruikt weg: een lege waarde overschrijft de lokale instelling.

## Server

1. Database op shared-postgres, in pgAdmin als beheerder: `sql/01-rol.sql` (vul eerst een wachtwoord in) en daarna apart `sql/02-database.sql`.
2. `docker-compose.yml` en `.env` (zie `.env.example`) op de server zetten en `docker compose up -d`.
3. `deploy/Caddyfile.snippet` toevoegen aan de gedeelde Caddyfile.

De tabellen worden bij het opstarten aangemaakt of bijgewerkt.

## Overzetten vanuit Supabase

De tool leest enkel uit Supabase en stopt als de fotomap publiek leesbaar is. Gebruikers houden hun wachtwoord.

De tool draait op je eigen pc, niet op de server. Rechtsklik op `PartySnaps.Migrate` > Manage User Secrets en plak:

```json
{
  "Supabase:Url": "https://<project>.supabase.co",
  "Supabase:ConnectionString": "Host=<session pooler>;Port=5432;Database=postgres;Username=postgres.<project>;Password=...;SSL Mode=Require",
  "Supabase:ServiceRoleKey": "sb_secret_...",
  "ConnectionStrings:DefaultConnection": "Host=localhost;Port=5436;Database=partysnaps;Username=partysnaps;Password=devpassword",
  "Storage:S3:BucketName": "<bucket>",
  "Storage:S3:AccessKeyId": "...",
  "Storage:S3:SecretAccessKey": "..."
}
```

1. **Proefronde:** start `PartySnaps.Migrate`. De foto's gaan naar de echte S3, de gegevens naar de lokale database.
2. **Aantallen vergelijken:** `sql/03-controle-nieuw.sql` in pgAdmin en `sql/04-controle-supabase.sql` in de SQL Editor van Supabase geven dezelfde rijen.
3. **Bekijken:** zet dezelfde drie `Storage:S3`-regels ook in de secrets van `PartySnaps.Web`, samen met `"Storage:S3:ServiceUrl": "https://nbg1.your-objectstorage.com"` en `"Storage:S3:Region": "nbg1"`. Uploads op de lokale site komen dan wel in de echte opslag.
4. **Livegang:** zet `ConnectionStrings:DefaultConnection` op de database van de server en start de tool opnieuw. Foto's die al op S3 staan, worden niet opnieuw gekopieerd.

De tool kan herhaald worden zolang de oude site nog draait. **Niet meer na de livegang**: ze zet feestgegevens terug naar die van Supabase.
