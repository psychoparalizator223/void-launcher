# VOID desktop account setup

The desktop client uses the same Supabase project as the website.

1. Create/configure the Supabase project and run `supabase/schema.sql`.
2. Copy the project URL and the **public anon/publishable key** (never service_role) from Supabase Project Settings → API.
3. Create `%APPDATA%\VOID\Launcher\backend.json` with this shape:

```json
{
  "url": "https://YOUR-PROJECT.supabase.co",
  "anonKey": "YOUR_PUBLIC_ANON_KEY"
}
```

4. Build and start VOID Launcher, open Account and sign in with the same account used on the website.

Session handling:
- The launcher keeps only the rotating refresh token, protected with Windows DPAPI for the current Windows user.
- Short-lived access tokens remain in memory and are refreshed through Supabase Auth.
- Subscription is read from the user's own row in `public.subscriptions`; RLS must remain enabled.
- Premium is granted only for `plan=premium` and `status=active` or `trialing`, with a valid period end.
- Any missing/invalid response fails closed to Free. Do not add a local Premium override.

Important:
- The website and desktop client may contain the public anon key. This is expected.
- Never put Supabase service_role, Stripe secret, or webhook signing secrets in this file, the website, or the launcher.
- This is client-side entitlement display/gating, not DRM. A determined local attacker can patch a client executable. Premium value should increasingly live in server-backed services and data.
- Real Premium activation still requires a trusted payment webhook/server process to update the subscription row. No payment credentials or fake entitlement are included here.
