-- VOID account, entitlement and community schema for Supabase.
-- Run in Supabase SQL Editor. Never expose the service_role key in the website or launcher.

create table if not exists public.profiles (
  id uuid primary key references auth.users(id) on delete cascade,
  display_name text not null check (char_length(display_name) between 2 and 24),
  created_at timestamptz not null default now()
);

create table if not exists public.subscriptions (
  user_id uuid primary key references auth.users(id) on delete cascade,
  plan text not null default 'free' check (plan in ('free','premium')),
  status text not null default 'inactive' check (status in ('inactive','active','past_due','canceled','trialing')),
  current_period_end timestamptz,
  updated_at timestamptz not null default now()
);

create table if not exists public.chat_messages (
  id uuid primary key default gen_random_uuid(),
  user_id uuid not null references auth.users(id) on delete cascade,
  author_name text not null,
  body text not null check (char_length(body) between 1 and 1000),
  created_at timestamptz not null default now()
);

create index if not exists chat_messages_created_at_idx on public.chat_messages(created_at desc);

alter table public.profiles enable row level security;
alter table public.subscriptions enable row level security;
alter table public.chat_messages enable row level security;

drop policy if exists "Profiles visible to authenticated members" on public.profiles;
create policy "Profiles visible to authenticated members" on public.profiles
  for select to authenticated using (true);
drop policy if exists "Users update own profile" on public.profiles;
create policy "Users update own profile" on public.profiles
  for update to authenticated using (auth.uid() = id) with check (auth.uid() = id);

drop policy if exists "Users read own subscription" on public.subscriptions;
create policy "Users read own subscription" on public.subscriptions
  for select to authenticated using (auth.uid() = user_id);
-- No client INSERT/UPDATE/DELETE policies on subscriptions.
-- Only a trusted server/webhook using service_role may grant Premium.

drop policy if exists "Members read chat" on public.chat_messages;
create policy "Members read chat" on public.chat_messages
  for select to authenticated using (true);
drop policy if exists "Members send chat" on public.chat_messages;
create policy "Members send chat" on public.chat_messages
  for insert to authenticated with check (auth.uid() = user_id and char_length(body) between 1 and 1000);

create or replace function public.void_create_user_profile()
returns trigger language plpgsql security definer set search_path = public
as $$
declare safe_name text;
begin
  safe_name := left(trim(coalesce(new.raw_user_meta_data->>'display_name', split_part(new.email, '@', 1), 'Player')), 24);
  if char_length(safe_name) < 2 then safe_name := 'Player'; end if;
  insert into public.profiles(id, display_name) values (new.id, safe_name)
  on conflict (id) do nothing;
  insert into public.subscriptions(user_id, plan, status) values (new.id, 'free', 'inactive')
  on conflict (user_id) do nothing;
  return new;
end;
$$;

drop trigger if exists void_on_auth_user_created on auth.users;
create trigger void_on_auth_user_created
  after insert on auth.users for each row execute procedure public.void_create_user_profile();

create or replace function public.void_prepare_chat_message()
returns trigger language plpgsql security definer set search_path = public
as $$
declare member_name text;
declare recent_count integer;
begin
  if auth.uid() is null or new.user_id <> auth.uid() then
    raise exception 'Authentication required';
  end if;
  new.body := trim(new.body);
  if char_length(new.body) < 1 or char_length(new.body) > 1000 then
    raise exception 'Message must contain 1-1000 characters';
  end if;
  select count(*) into recent_count from public.chat_messages
    where user_id = auth.uid() and created_at > now() - interval '10 seconds';
  if recent_count >= 5 then raise exception 'Slow down and try again shortly'; end if;
  select display_name into member_name from public.profiles where id = auth.uid();
  new.author_name := coalesce(member_name, 'VOID Player');
  return new;
end;
$$;

drop trigger if exists void_chat_message_guard on public.chat_messages;
create trigger void_chat_message_guard
  before insert on public.chat_messages for each row execute procedure public.void_prepare_chat_message();

do $$
begin
  alter publication supabase_realtime add table public.chat_messages;
exception when duplicate_object then null;
when undefined_object then raise notice 'Create the supabase_realtime publication or enable Realtime for chat_messages in the dashboard.';
end $$;

grant select, update on public.profiles to authenticated;
grant select on public.subscriptions to authenticated;
grant select, insert on public.chat_messages to authenticated;
