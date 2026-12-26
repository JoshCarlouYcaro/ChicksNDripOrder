# Chicks N' Drip

POS, online ordering, inventory and expense web app for a flavored fried chicken shop (unli-rice) in the Philippines.
ASP.NET Core 8 MVC, Entity Framework Core 8, PostgreSQL (Supabase) in production, SQLite for local runs.

Staff sign in at `/` (Admin or Cashier). Customers order as guests at `/Order`.

## 1. Run locally

Requirements: .NET 8 SDK.

```bash
dotnet restore
dotnet build
dotnet run
```

Open http://localhost:5080 (set in `Properties/launchSettings.json`).
Without `DATABASE_URL` the app uses SQLite (`App_Data/chicksndrip.db`, created automatically).

Seeded accounts (only these two, no menu data):

| User    | Default password |
|---------|------------------|
| admin   | admin123         |
| cashier | cashier123       |

Set `ADMIN_PASSWORD` and `CASHIER_PASSWORD` to change them. The passwords are only applied when the account is first created.
The Admin can create or remove accounts in Admin > Users.

First steps after signing in as admin: Categories (add a category) > Inventory (optional shared stock) > Sizes and options (optional) > Products > Settings (delivery fee, GCash number). Use Admin > Test data > "Load sample test data" to practice.

## 2. Supabase setup

1. Create a project at https://supabase.com.
2. Database connection: Project Settings > Database > Connection string > **Session pooler** (port 5432). The direct connection is IPv6-only on the free plan and cannot be reached from Render. URL-encode special characters in the password (`@` becomes `%40`, and so on).
   It looks like `postgresql://postgres.PROJECTREF:PASSWORD@aws-0-REGION.pooler.supabase.com:5432/postgres`.
3. Tables are created automatically at startup (idempotent). Row level security is enabled on every table. The files in `supabase/` are optional manual versions for the SQL Editor. Each one starts with a read-only check, adds only what is missing, and ends with a check query that must return 0 rows.
4. Image storage (optional but recommended on Render): Project Settings > API Keys. Copy the **secret** key (`sb_secret_...`) or the legacy `service_role` key into `SUPABASE_SERVICE_KEY`, and the project URL into `SUPABASE_URL`. Do **not** use the publishable/anon key: uploads fail with "new row violates row-level security policy" and Admin > Settings shows a red WRONG KEY warning. The public bucket `product-images` is created automatically.

## 3. Deploy on Render

```bash
git init
git add .
git commit -m "Chicks N' Drip"
git branch -M main
git remote add origin https://github.com/YOUR_USER/chicks-n-drip.git
git push -u origin main
```

1. Render dashboard > New > Blueprint (uses `render.yaml`) or New > Web Service > Docker, pointing at the repository.
2. Add the environment variables (see `.env.example`): `DATABASE_URL`, `ADMIN_PASSWORD`, `CASHIER_PASSWORD`, `SUPABASE_URL`, `SUPABASE_SERVICE_KEY`, `VAPID_SUBJECT` (for example `mailto:you@example.com`).
3. Health check path: `/healthz`. The container listens on port 10000.
4. After deploy open `https://YOUR-APP.onrender.com`. Share `https://YOUR-APP.onrender.com/Order` (or a QR code of it) with customers.

Notes about free Render services: they **sleep** after about 15 minutes without traffic (the first request after that takes around 30 seconds) and their **disk is ephemeral**. Everything important is in Supabase (database and images), so nothing is lost on restart. If you do not configure Supabase Storage, uploaded images are lost on restart. A sleeping service also cannot ring order alerts, so use a paid instance, or keep the POS tab open, for a busy shop.

## 4. Order alerts

While the POS is open the app beeps, vibrates and shows a banner for each new online order and repeats a reminder every 20 seconds while an order is Waiting. The bell button turns alerts on and off.

Phone and tablet notifications (Web Push, work even when the screen is off):

- **Android and desktop (Chrome, Edge, Firefox):** sign in on the POS, open Online orders, tap the bell button and allow notifications. Test it in Admin > Settings > "Send a test alert".
- **iPhone and iPad (iOS 16.4 or newer):** open the site in Safari, tap Share > **Add to Home Screen**, open the app from the Home Screen icon, sign in, then tap the bell button and allow notifications. Web Push does not work in a normal Safari tab.

VAPID keys are generated once and stored in the database, or taken from `VAPID_PUBLIC_KEY` / `VAPID_PRIVATE_KEY`.

## 5. Environment variables

| Variable | Purpose |
|----------|---------|
| `DATABASE_URL` | PostgreSQL URL. Empty = SQLite. |
| `ADMIN_PASSWORD`, `CASHIER_PASSWORD` | Passwords for the seeded accounts. |
| `SUPABASE_URL`, `SUPABASE_SERVICE_KEY`, `SUPABASE_BUCKET` | Image storage (bucket default `product-images`). |
| `APP_TIMEZONE` | Default `Asia/Manila`. |
| `VAPID_SUBJECT`, `VAPID_PUBLIC_KEY`, `VAPID_PRIVATE_KEY` | Web Push. |
| `UPLOAD_PATH` | Folder for local image storage (for example a mounted disk). |

## 6. Business rules in short

- Sales = food only. Delivery fees are reported separately and are not part of sales or profit. Net profit = sales - COGS - expenses.
- Only Completed orders count. Online orders count once marked Delivered.
- Shared stock pools are counted in pieces; sizes use "pieces used" per sale. Stock is deducted atomically with the order and returned exactly on void, cancel or remove.
- Every delete in the admin needs the word REMOVE typed and is written to the audit log in the same transaction.
