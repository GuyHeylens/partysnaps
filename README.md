# PartySnaps

Blazor Server (.NET 10) met PostgreSQL, foto's op Hetzner Object Storage en betalingen via Mollie.

- `app/` de website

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

`deploy/fotos-backup.sh` kopieert elke nacht de nieuwe foto's naar een tweede bucket. In de kopie wordt nooit iets gewist: moet een foto echt weg, wis ze dan ook daar.
