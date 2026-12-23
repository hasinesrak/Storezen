# Storezen

Storezen is an ASP.NET Core MVC inventory management, point-of-sale (POS), and retail operations platform backed by MySQL. It covers product catalog management, batch tracking and expiry alerts, supplier purchasing, customer sales and invoicing, returns, reporting, sandbox payment gateways, and an AI-powered store assistant.

## Features

- **Dashboard & System Health**: Overview metrics for sales, inventory, and alerts, plus a database connectivity diagnostics view (`Home/SystemHealth`).
- **Authentication & Roles**: Cookie-based authentication with `Admin` and `Staff` roles, user management, and account settings (`AccountController`).
- **Inventory Management**: CRUD operations for categories and products (with SKU, pricing, reorder levels, and image uploads), stock batch tracking, restocking, and low-stock / expiry alerts.
- **Purchasing & Suppliers**: Supplier directory and purchase order creation and history.
- **Sales, POS & Returns**: Customer management, POS checkout, printable invoices, and return/refund processing.
- **Payments Ledger (Sandbox)**:
  - **SSLCommerz Sandbox** for local payment methods (bKash, Rocket, Nagad, local cards).
  - **Stripe Test Mode** for international card payments with configurable `USD_EXCHANGE_RATE`.
  - Built-in interactive sandbox simulator when gateway credentials are left blank.
- **Reports & Analytics**: Sales, inventory, and revenue reporting views.
- **AI Store Assistant**: Chat interface and automated store insights (restock advice, expiry actions, revenue summaries) powered by the Groq API (`GROQ_API_KEY`, `GROQ_MODEL`).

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

- .NET SDK supporting `net11.0`
- MySQL Server (local or remote)

### 1. Database Setup

Import `database.sql` into your MySQL instance to create the `storezen` schema (12 tables) and seed sample suppliers, products, customers, stock batches, alerts, AI insights, and demo users:

```bash
mysql -u root -p < database.sql
```

### 2. Environment Configuration

Copy `.env.example` to `.env` (or create `.env` in the repository root) and configure your values:

```env
# Database Configuration (Local MySQL)
DB_HOST=127.0.0.1
DB_PORT=3307
DB_DATABASE=storezen
DB_USERNAME=root
DB_PASSWORD=

# SSLCommerz Sandbox (leave blank for built-in simulator)
SSLCOMMERZ_IS_SANDBOX=true
SSLCOMMERZ_STORE_ID=
SSLCOMMERZ_STORE_PASSWD=

# Stripe Sandbox / Test Mode (leave blank for built-in simulator)
STRIPE_SECRET_KEY=
STRIPE_PUBLISHABLE_KEY=
USD_EXCHANGE_RATE=120

# Groq AI API (for AI Store Assistant)
GROQ_API_KEY=
GROQ_MODEL=qwen/qwen3.8-27b
```

> **Note:** `.env` is ignored by Git. Never commit real credentials or API keys.

### 3. Run the Application

```bash
dotnet restore
dotnet run
```

Open the local URL printed in the terminal. Visit `/Home/SystemHealth` to verify the MySQL connection.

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
