# Storezen — Development & Commit Guide

**Project:** Retail Sales and Stock Analysis System of Mobile Accessories (`Storezen`)  
**Stack:** ASP.NET Core MVC (.NET 11), C#, MySQL (`MySqlConnector`)

---

## 1. Team & GitHub Authors

| Name | University ID | GitHub Username | Primary Ownership |
| :--- | :--- | :--- | :--- |
| **Hasin Esrak** | 22103137 | `hasinesrak` | Project Lead, AI Chat & AI Database/Services, Core Architecture |
| **Md. Sabbir Islam** | 24103113 | `sabbirsrabon16626` | Inventory, Stock & Expiry Modules *(assigned as decided)* |
| **Khandakar Rafiur Rahman Rifat** | 22103143 | `rafiurrahmanrifat` | Suppliers & Purchase Modules *(assigned as decided)* |
| **Rima Akter** | 24103139 | `rimanishi489` | Sales, Customers, Returns & Notifications *(assigned as decided)* |

> **Note:** AI-related schema additions, models, and chat features must always be committed by `hasinesrak`.

---

## 2. Product Flow

```text
Suppliers ──► Purchases ──► Stock Batches (Expiry Tracking) ──► Products (Inventory)
                                                                      │
Customers ◄── Sales & Invoices ◄──────────────────────────────────────┤
    │              │                                                  │
    ▼              ▼                                                  ▼
 Returns      Revenue & Profit                               Low Stock & Expiry
& Refunds       Calculation                                    Notifications
                                                                      │
                                                                      ▼
                                                               Restock Analysis
                                                                      │
                                                                      ▼
                                                             AI Assistant (Hasin)
```

### Core Feature Modules
1. **Revenue Calculation** — Gross revenue, discounts, net revenue (after returns), and profit margin from `sales`, `sale_items`, and `returns`.
2. **Restock Analysis** — Identifies products below `reorder_level` and estimates restock quantities from sales velocity.
3. **Inventory & Stock Management** — Manage mobile accessory categories, SKUs, pricing, and stock levels (`categories`, `products`).
4. **Expiry Stock Management** — Track batch numbers, received/remaining quantities, and expiry/warranty dates (`stock_batches`).
5. **Sales & Customer Management** — Record customer profiles, POS invoices, and line items with unit cost snapshots (`customers`, `sales`, `sale_items`).
6. **Supplier Management** — Maintain vendor directory and contact details (`suppliers`).
7. **Purchase Management** — Record supplier purchase orders and automatically feed stock batches (`purchases`, `purchase_items`).
8. **Return & Refund Management** — Process customer returns, refund amounts, and optional restocking (`returns`).
9. **Low Stock Notification** — Automated alerts for low stock, out-of-stock, expiring soon, and expired batches (`stock_alerts`).

---

## 3. Architecture & SOLID Principles

Keep code **minimal, readable, and strictly modular**:

- **S — Single Responsibility:**
  - `Models/` holds only data models and validation attributes.
  - `Data/` holds database connection factories and focused repositories/services.
  - `Controllers/` only coordinates HTTP requests and views (no raw SQL in controllers).
- **O — Open/Closed:** Add new features via new interfaces and implementations rather than modifying stable core classes.
- **L — Liskov Substitution:** Program against standard abstractions (`DbConnection`, service interfaces).
- **I — Interface Segregation:** Keep interfaces small and feature-specific (`IDbConnectionFactory`, `IDatabaseHealthService`, `IProductRepository`, etc.).
- **D — Dependency Inversion:** Inject all services via ASP.NET Core DI in `Program.cs`.

---

## 4. Local Setup

1. Ensure local MySQL is running on `127.0.0.1:3307` (configured in `.env`, which is gitignored).
2. Import `database.sql` into MySQL (creates the `storezen` database and all tables).
3. Run the app:
   ```bash
   dotnet run
   ```
4. Open the local URL shown in the terminal — the home page confirms live MySQL connectivity and table count.

---

## 5. Git & Commit Rules

### Excluded Files (Never Commit)
- `.env` (local credentials)
- `plan.md`, `agents.md` (local planning / AI notes)
- `bin/`, `obj/`, `.vs/`, `*.user`

### Commit Message Format
Use clean, conventional prefixes:
- `feat(scope): short description` — new feature, model, or table
- `fix(scope): short description` — bug fix
- `docs: short description` — documentation updates
- `chore: short description` — config, `.gitignore`, project setup
- `refactor(scope): short description` — code cleanup without behavior change

**Examples:**
```text
chore: initialize repo, gitignore, and development guide
feat(db): add core MySQL schema in database.sql
feat(models): add inventory, supplier, and purchase MVC models
feat(ai): add AI chat history schema and models
```

### Authoring Commits for Team Members
When authoring a commit on behalf of a teammate, set the Git author explicitly using their GitHub noreply email (or verified GitHub email) so GitHub attributes the commit to their profile:

```bash
# Hasin Esrak (AI & Core Lead)
git commit --author="Hasin Esrak <66720486+hasinesrak@users.noreply.github.com>" -m "feat(ai): ..."

# Md. Sabbir Islam
git commit --author="Md. Sabbir Islam <343843561+sabbirsrabon16626@users.noreply.github.com>" -m "feat(inventory): ..."

# Khandakar Rafiur Rahman Rifat
git commit --author="Khandakar Rafiur Rahman Rifat <189748695+RafiurRahmanRifat@users.noreply.github.com>" -m "feat(purchases): ..."

# Rima Akter
git commit --author="Rima Akter <367886791+rimanishi489@users.noreply.github.com>" -m "feat(sales): ..."
```

> **Tip:** To verify a teammate's exact GitHub noreply address (`<id>+<username>@users.noreply.github.com`), check `gh api users/<username> --jq '"\(.id)+\(.login)@users.noreply.github.com"'`.

### Branching (Simple Workflow)
- `main` — stable, buildable code only.
- Create short-lived feature branches if needed (`feat/inventory-models`, `feat/ai-chat`), or commit cleanly in logical feature chunks directly on `main` during early setup.
- Always run `dotnet build` before committing.
