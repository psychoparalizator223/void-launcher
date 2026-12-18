# VOID website backend setup

The website is hosted as a static GitHub Pages site. Authentication and realtime chat require a Supabase project; GitHub Pages alone cannot securely store accounts, subscriptions, or chat messages.

## Enable account registration and chat

1. Create a Supabase project.
2. Open SQL Editor and run `supabase/schema.sql` from this repository.
3. In Authentication → URL Configuration, set the Site URL to `https://psychoparalizator223.github.io/void-launcher/` and add that URL to the allowed redirect URLs.
4. In Authentication → Providers, enable Email. Configure SMTP before public launch; the default email service may be rate-limited.
5. In Project Settings → API, copy the Project URL and the public anon/publishable key (never the service_role key).
6. Put those two public values in `assets/backend-config.js`, commit the change, and wait for GitHub Pages deployment.
7. Test registration, email confirmation, sign-in, sign-out, and two separate accounts exchanging chat messages.

The browser client only receives the public anon key. Row Level Security restricts chat and profile access to signed-in users. The database trigger derives the displayed chat name from the authenticated profile, rejects forged user IDs, validates message length, and applies a basic per-user rate limit.

## Free and Premium

The website now presents Free and Premium plans and a single-launcher upgrade model. The database creates every new member with the Free plan. Users cannot edit their own subscription row.

**Premium purchases are intentionally not enabled yet.** Before taking money, deploy a trusted server-side checkout and payment webhook (for example Stripe). The webhook must verify the provider signature and update `public.subscriptions` using a server-only service role key. The launcher must query the signed-in user's entitlement from this protected table and refresh it after login/checkout; never unlock Premium based only on a local setting or a client-supplied plan value. The same installed launcher can then reveal Premium features after entitlement refresh, without downloading another installer.

## Production checklist

- Add a privacy policy, terms, community rules, account deletion flow, and support contact.
- Configure custom SMTP, abuse reporting, moderation, retention and backup policies.
- Add a server-side purchase portal, verified webhook, cancellation/refund handling, and entitlement expiry.
- Do not store payment card data in VOID.
- Never commit Supabase service_role or payment secret keys.
