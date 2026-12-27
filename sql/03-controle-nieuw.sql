-- Uitvoeren op: databank "partysnaps" (lokaal of op de server), na de migratie.
-- Vergelijk met 04-controle-supabase.sql: beide geven dezelfde rijen in dezelfde volgorde.
select p."Slug" collate "C" as slug, p."Name" as naam, p."Date" as datum, p."Package" as pakket, p."IsPaid" as betaald,
       count(f."Id") as fotos, coalesce(sum(f."Size"), 0)::bigint as bytes
from "Parties" p
left join "Photos" f on f."PartyId" = p."Id"
group by p."Id"
union all
select '= TOTAAL', (select count(*) from "AspNetUsers") || ' gebruikers, ' || (select count(*) from "Parties") || ' feesten',
       null, null, null, (select count(*) from "Photos"), (select coalesce(sum("Size"), 0)::bigint from "Photos")
order by 1;
