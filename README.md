# Storezen

Storezen is an ASP.NET Core MVC inventory management, point-of-sale (POS), and retail operations platform backed by MySQL. It covers product catalog management, batch tracking and expiry alerts, supplier purchasing, customer sales and invoicing, returns, reporting, sandbox payment gateways, and an AI-powered store assistant.

## Features

- **Dashboard & System Health**: Overview metrics for sales, inventory, and alerts, plus a database connectivity diagnostics view (`Home/SystemHealth`).
- **Authentication & Roles**: Cookie-based authentication with `Admin` and `Staff` roles, user management, and account settings (`AccountController`).
- **Inventory Management**: CRUD operations for categories and products (with SKU, pricing, reorder levels, and image uploads), stock batch tracking, restocking, and low-stock / expiry alerts.
- **Purchasing & Suppliers**: Supplier directory and purchase order creation and history.
- **Sales, POS & Returns**: Customer management, POS checkout, printable invoices, and return/refund processing.
- **Payments Ledger (Dual Sandbox)**:
  - **SSLCommerz Sandbox** for local Bangladesh payment methods (bKash, Rocket, Nagad, local cards in BDT) with Validation API verification.
  - **Stripe Test Mode** for international card payments in USD with configurable `USD_EXCHANGE_RATE`.
- **Reports & Analytics**: Sales, inventory, and revenue reporting views.
- **AI Store Assistant**: Floating chat bubble + dedicated `/AiAssistant` workspace with saved MySQL sessions and a read-only database query tool powered by the Groq API (`GROQ_API_KEY`, `GROQ_MODEL=qwen/qwen3.8-27b`).

## Tech Stack

- **Runtime & Framework**: .NET (`net11.0`), ASP.NET Core MVC (Razor Views)
- **Database**: MySQL via `MySqlConnector` (`3.0.0`)
- **Authentication**: Cookie Authentication (`Microsoft.AspNetCore.Authentication.Cookies`)
- **Integrations**: SSLCommerz Sandbox, Stripe Sandbox/Test API, Groq AI API

## Project Structure

```text
Storezen/
├── Controllers/       # MVC controllers (Account, AiAssistant, Categories, Customers, Home, Payments, Products, Purchases, Reports, Returns, Sales, Stock, Suppliers)
├── Data/              # MySQL connection factory, env loader, and DB health service
├── Models/            # Domain models, enums, and ViewModels
├── Services/          # Store repository, payment gateway service, and AI assistant service
├── Views/             # Razor views organized by controller
├── wwwroot/           # Static assets (CSS, favicon, brand & product SVGs)
├── database.sql       # Full MySQL schema and demo seed data
├── Program.cs         # DI registration, cookie auth, and middleware pipeline
├── Storezen.csproj    # Project manifest (net11.0, MySqlConnector)
└── DEVELOPMENT.md     # Local development notes
```

## Getting Started

### Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/download) (`net11.0`)
- **MySQL Server** via [XAMPP](https://www.apachefriends.org/) (recommended) or standalone MySQL 8.0+

---

### 1. Start MySQL & Import `database.sql`

Importing `database.sql` automatically creates the `storezen` database (**16 tables**) and seeds default categories, suppliers, mobile accessories, customers, stock batches, alerts, AI insights, and demo users.

#### Option A: Using XAMPP (Windows / macOS)
1. Open the **XAMPP Control Panel** and click **Start** on both **Apache** and **MySQL**.
2. Note the **Port** shown next to MySQL (default is `3306`; some setups use `3307`).
3. Open **http://localhost/phpmyadmin** in your browser.
4. Click the **Import** tab at the top, select `database.sql` from the project root, and click **Import / Go**.
5. Verify that the `storezen` database appears on the left with all **16 tables**.

> **macOS Port Conflict Tip:** If XAMPP MySQL fails to start because Homebrew MySQL is already using port `3306`, run `brew services stop mysql` first and start MySQL in XAMPP again.

#### Option B: Using MySQL CLI (Terminal)
```bash
mysql -h 127.0.0.1 -P 3306 -u root < database.sql
```
*(Add `-p` if your root user has a password, or change `-P 3306` to match your MySQL port.)*

---

### 2. Configure Environment Variables (`.env`)

Copy `.env.example` to `.env` in the repository root:

```bash
cp .env.example .env
```

Edit `.env` with your local MySQL settings and free sandbox API keys:

```env
# Database Configuration (XAMPP / Local MySQL)
# Always use 127.0.0.1 so MySqlConnector connects over TCP cleanly
DB_HOST=127.0.0.1
DB_PORT=3306
DB_DATABASE=storezen
DB_USERNAME=root
DB_PASSWORD=

# SSLCommerz Sandbox (Local BD: bKash, Rocket, Nagad, Local Cards in BDT)
# Free registration: https://developer.sslcommerz.com/registration/
SSLCOMMERZ_IS_SANDBOX=true
SSLCOMMERZ_STORE_ID=your_sslcommerz_store_id
SSLCOMMERZ_STORE_PASSWD=your_sslcommerz_store_password

# Stripe Test Mode (International Cards in USD)
# Free test keys: https://dashboard.stripe.com/test/apikeys
STRIPE_SECRET_KEY=sk_test_your_stripe_secret_key
STRIPE_PUBLISHABLE_KEY=pk_test_your_stripe_publishable_key
USD_EXCHANGE_RATE=120

# Groq AI API (Read-Only Live DB AI Store Assistant)
# Free API key: https://console.groq.com/keys
GROQ_API_KEY=gsk_your_groq_api_key
GROQ_MODEL=qwen/qwen3.8-27b
```

> **Note:** `.env` is ignored by Git. Never commit real credentials or API keys.

---

### 3. Run & Verify the Application

```bash
dotnet restore
dotnet run
```

1. Open the local URL shown in the terminal (default: **http://localhost:5122**).
2. You will be redirected to `/Account/Login` — sign in with one of the demo accounts below (or click **Fill Admin** / **Fill Staff**).
3. Open **System Health (`/Home/SystemHealth`)** from the sidebar to confirm:
   - MySQL shows **Connected** with **16 tables ready**
   - SSLCommerz Sandbox and Stripe Test Mode show **Connected**

## Default Demo Accounts

Seeded by `database.sql` for local development and testing:

| Role | Email | Password |
| --- | --- | --- |
| Admin | `admin@storezen.com` | `admin123` |
| Staff | `staff@storezen.com` | `staff123` |

## Contributors

- **Hasin Esrak** ([@hasinesrak](https://github.com/hasinesrak)) — Backend architecture, database schema, authentication, repository layer, and AI Assistant
- **Khandakar Rafiur Rahman Rifat** ([@RafiurRahmanRifat](https://github.com/RafiurRahmanRifat)) — Backend domain controllers and payment gateway services
- **Md. Sabbir Islam** ([@sabbirsrabon16626](https://github.com/sabbirsrabon16626)) — Layout shell, dashboard UI, global stylesheet, brand assets, and inventory views
- **Rima Akter** ([@rimanishi489](https://github.com/rimanishi489)) — Account, payments, reports, customers, suppliers, purchases, sales, invoice, and returns views

For additional contributor workflow details, see [DEVELOPMENT.md](DEVELOPMENT.md).
