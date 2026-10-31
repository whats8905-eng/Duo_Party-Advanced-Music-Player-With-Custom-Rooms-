-- UK PAPA's Music player: enable app-side read access for the uploaded music library.
-- Run this in Supabase Dashboard > SQL Editor AFTER running the earlier song-request/library setup SQL.
-- IMPORTANT: the bucket is intentionally made PUBLIC so the app can play uploaded tracks using a public key.
-- Anyone with an audio URL can access those files. Only upload music you own or have permission to distribute.

-- Allow public (anon-key) and signed-in/anonymous app users to read available catalogue rows.
grant select on table public.music_tracks to anon, authenticated;

drop policy if exists "Authenticated users can view available tracks" on public.music_tracks;
drop policy if exists "Public and authenticated users can view available tracks" on public.music_tracks;
create policy "Public and authenticated users can view available tracks"
    on public.music_tracks
    for select
    to anon, authenticated
    using (is_available = true);

-- Ensure the bucket exists and is public. If it existed as private, this updates it.
insert into storage.buckets (id, name, public, file_size_limit, allowed_mime_types)
values (
    'ukpapa-music',
    'ukpapa-music',
    true,
    52428800,
    array['audio/mpeg', 'audio/mp4', 'audio/aac', 'audio/ogg', 'audio/wav', 'audio/x-wav']
)
on conflict (id) do update
set public = true,
    file_size_limit = 52428800,
    allowed_mime_types = excluded.allowed_mime_types;

-- Deliberately do NOT grant uploads from the public app. Upload audio yourself in the dashboard.
