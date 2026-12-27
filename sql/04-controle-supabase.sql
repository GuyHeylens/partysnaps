-- Uitvoeren in: Supabase > SQL Editor. Leest enkel.
select p.party_slug::text collate "C" as slug, p.party_name::text as naam, p.party_date::date as datum, p.package::text as pakket, p.payment_status::text = 'paid' as betaald,
       count(o.id) as fotos, coalesce(sum((o.metadata->>'size')::bigint), 0)::bigint as bytes
from public.parties p
left join storage.objects o on o.bucket_id = 'pictures' and o.name like p.id || '/%' and o.name not like '%/.init'
group by p.id
union all
select '= TOTAAL', (select count(*) from auth.users where email is not null and deleted_at is null) || ' gebruikers, ' || (select count(*) from public.parties) || ' feesten',
       null, null, null, count(*), coalesce(sum((o.metadata->>'size')::bigint), 0)::bigint
from storage.objects o join public.parties p on o.name like p.id || '/%'
where o.bucket_id = 'pictures' and o.name not like '%/.init'
order by 1;
