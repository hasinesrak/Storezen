-- ============================================================================
-- Storezen: Retail Sales and Stock Analysis System of Mobile Accessories
-- Database Schema (MySQL 8.0+)
-- ============================================================================

CREATE DATABASE IF NOT EXISTS storezen
  CHARACTER SET utf8mb4
  COLLATE utf8mb4_unicode_ci;

USE storezen;

-- ----------------------------------------------------------------------------
-- 1. Users (Staff / Admin)
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS users (
    id INT AUTO_INCREMENT PRIMARY KEY,
    full_name VARCHAR(100) NOT NULL,
    email VARCHAR(120) NOT NULL UNIQUE,
    password_hash VARCHAR(255) NOT NULL,
    role ENUM('Admin', 'Staff') NOT NULL DEFAULT 'Staff',
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP
);

-- ----------------------------------------------------------------------------
-- 2. Categories (Inventory & Stock Management)
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS categories (
    id INT AUTO_INCREMENT PRIMARY KEY,
    name VARCHAR(80) NOT NULL UNIQUE,
    description VARCHAR(255) NULL,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP
);

-- ----------------------------------------------------------------------------
-- 3. Suppliers (Supplier Management)
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS suppliers (
    id INT AUTO_INCREMENT PRIMARY KEY,
    name VARCHAR(120) NOT NULL,
    contact_person VARCHAR(100) NULL,
    phone VARCHAR(30) NOT NULL,
    email VARCHAR(120) NULL,
    address VARCHAR(255) NULL,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP
);

-- ----------------------------------------------------------------------------
-- 4. Products (Inventory, Restock Analysis & Low Stock Threshold)
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS products (
    id INT AUTO_INCREMENT PRIMARY KEY,
    category_id INT NOT NULL,
    sku VARCHAR(50) NOT NULL UNIQUE,
    name VARCHAR(150) NOT NULL,
    brand VARCHAR(80) NULL,
    image_url VARCHAR(255) NULL,
    cost_price DECIMAL(10, 2) NOT NULL DEFAULT 0.00,
    selling_price DECIMAL(10, 2) NOT NULL DEFAULT 0.00,
    stock_quantity INT NOT NULL DEFAULT 0,
    reorder_level INT NOT NULL DEFAULT 10,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    CONSTRAINT fk_products_category FOREIGN KEY (category_id) REFERENCES categories(id),
    INDEX idx_products_stock (stock_quantity, reorder_level)
);

-- ----------------------------------------------------------------------------
-- 5. Purchases & Purchase Items (Purchase Management & Restocking)
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS purchases (
    id INT AUTO_INCREMENT PRIMARY KEY,
    purchase_number VARCHAR(50) NOT NULL UNIQUE,
    supplier_id INT NOT NULL,
    created_by INT NULL,
    purchase_date DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    total_amount DECIMAL(12, 2) NOT NULL DEFAULT 0.00,
    status ENUM('Pending', 'Received', 'Cancelled') NOT NULL DEFAULT 'Received',
    notes VARCHAR(255) NULL,
    CONSTRAINT fk_purchases_supplier FOREIGN KEY (supplier_id) REFERENCES suppliers(id),
    CONSTRAINT fk_purchases_user FOREIGN KEY (created_by) REFERENCES users(id),
    INDEX idx_purchases_date (purchase_date)
);

CREATE TABLE IF NOT EXISTS purchase_items (
    id INT AUTO_INCREMENT PRIMARY KEY,
    purchase_id INT NOT NULL,
    product_id INT NOT NULL,
    quantity INT NOT NULL,
    unit_cost DECIMAL(10, 2) NOT NULL,
    line_total DECIMAL(12, 2) NOT NULL,
    expiry_date DATE NULL,
    CONSTRAINT fk_purchase_items_purchase FOREIGN KEY (purchase_id) REFERENCES purchases(id) ON DELETE CASCADE,
    CONSTRAINT fk_purchase_items_product FOREIGN KEY (product_id) REFERENCES products(id)
);

-- ----------------------------------------------------------------------------
-- 6. Stock Batches (Expiry Stock Management)
-- Tracks batch-level quantities & expiry/warranty dates for accessories
-- (e.g., batteries, power banks, adhesive kits, warranty-sealed packs).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS stock_batches (
    id INT AUTO_INCREMENT PRIMARY KEY,
    product_id INT NOT NULL,
    purchase_id INT NULL,
    batch_number VARCHAR(60) NOT NULL,
    quantity_received INT NOT NULL,
    quantity_remaining INT NOT NULL,
    expiry_date DATE NULL,
    received_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_batches_product FOREIGN KEY (product_id) REFERENCES products(id),
    CONSTRAINT fk_batches_purchase FOREIGN KEY (purchase_id) REFERENCES purchases(id) ON DELETE SET NULL,
    INDEX idx_batches_expiry (expiry_date, quantity_remaining)
);

-- ----------------------------------------------------------------------------
-- 7. Customers (Sales & Customer Management)
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS customers (
    id INT AUTO_INCREMENT PRIMARY KEY,
    full_name VARCHAR(120) NOT NULL,
    phone VARCHAR(30) NOT NULL UNIQUE,
    email VARCHAR(120) NULL,
    address VARCHAR(255) NULL,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP
);

-- ----------------------------------------------------------------------------
-- 8. Sales & Sale Items (Sales Management & Revenue Calculation)
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS sales (
    id INT AUTO_INCREMENT PRIMARY KEY,
    invoice_number VARCHAR(50) NOT NULL UNIQUE,
    customer_id INT NULL,
    created_by INT NULL,
    sale_date DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    subtotal DECIMAL(12, 2) NOT NULL DEFAULT 0.00,
    discount_amount DECIMAL(10, 2) NOT NULL DEFAULT 0.00,
    total_amount DECIMAL(12, 2) NOT NULL DEFAULT 0.00,
    currency VARCHAR(10) NOT NULL DEFAULT 'BDT',
    payment_method ENUM('Cash', 'Card', 'MobileBanking', 'SSLCommerz', 'Stripe') NOT NULL DEFAULT 'Cash',
    payment_channel VARCHAR(50) NOT NULL DEFAULT 'Cash',
    payment_status ENUM('Pending', 'Paid', 'Failed', 'Refunded') NOT NULL DEFAULT 'Paid',
    status ENUM('PendingPayment', 'Completed', 'PartiallyReturned', 'Refunded', 'Cancelled') NOT NULL DEFAULT 'Completed',
    CONSTRAINT fk_sales_customer FOREIGN KEY (customer_id) REFERENCES customers(id) ON DELETE SET NULL,
    CONSTRAINT fk_sales_user FOREIGN KEY (created_by) REFERENCES users(id),
    INDEX idx_sales_date (sale_date)
);

CREATE TABLE IF NOT EXISTS sale_items (
    id INT AUTO_INCREMENT PRIMARY KEY,
    sale_id INT NOT NULL,
    product_id INT NOT NULL,
    batch_id INT NULL,
    quantity INT NOT NULL,
    unit_price DECIMAL(10, 2) NOT NULL,
    cost_price DECIMAL(10, 2) NOT NULL,
    line_total DECIMAL(12, 2) NOT NULL,
    CONSTRAINT fk_sale_items_sale FOREIGN KEY (sale_id) REFERENCES sales(id) ON DELETE CASCADE,
    CONSTRAINT fk_sale_items_product FOREIGN KEY (product_id) REFERENCES products(id),
    CONSTRAINT fk_sale_items_batch FOREIGN KEY (batch_id) REFERENCES stock_batches(id) ON DELETE SET NULL
);

-- ----------------------------------------------------------------------------
-- 9. Returns & Refunds (Return and Refund Management)
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS returns (
    id INT AUTO_INCREMENT PRIMARY KEY,
    sale_id INT NOT NULL,
    product_id INT NOT NULL,
    quantity INT NOT NULL,
    reason VARCHAR(255) NOT NULL,
    refund_amount DECIMAL(10, 2) NOT NULL,
    restock_item BOOLEAN NOT NULL DEFAULT TRUE,
    status ENUM('Pending', 'Approved', 'Refunded', 'Rejected') NOT NULL DEFAULT 'Refunded',
    return_date DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_returns_sale FOREIGN KEY (sale_id) REFERENCES sales(id),
    CONSTRAINT fk_returns_product FOREIGN KEY (product_id) REFERENCES products(id),
    INDEX idx_returns_date (return_date)
);

-- ----------------------------------------------------------------------------
-- 10. Stock Alerts (Low Stock & Expiry Notifications)
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS stock_alerts (
    id INT AUTO_INCREMENT PRIMARY KEY,
    product_id INT NOT NULL,
    alert_type ENUM('LowStock', 'OutOfStock', 'ExpiringSoon', 'Expired') NOT NULL,
    message VARCHAR(255) NOT NULL,
    is_resolved BOOLEAN NOT NULL DEFAULT FALSE,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    resolved_at DATETIME NULL,
    CONSTRAINT fk_alerts_product FOREIGN KEY (product_id) REFERENCES products(id) ON DELETE CASCADE,
    INDEX idx_alerts_unresolved (is_resolved, alert_type)
);

-- ----------------------------------------------------------------------------
-- Seed: Default Mobile Accessory Categories
-- ----------------------------------------------------------------------------
INSERT IGNORE INTO categories (name, description) VALUES
    ('Chargers & Adapters', 'Fast chargers, wall adapters, and car chargers'),
    ('Cables', 'USB-C, Lightning, and braided data/charging cables'),
    ('Audio & Earphones', 'TWS earbuds, wired earphones, and neckbands'),
    ('Cases & Protection', 'Phone cases, tempered glass, and lens protectors'),
    ('Power Banks & Batteries', 'Portable power banks and replacement batteries');

-- ----------------------------------------------------------------------------
-- 11. AI Chat & Insights (AI Store Assistant & Stock Analytics - hasinesrak)
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS ai_chat_sessions (
    id INT AUTO_INCREMENT PRIMARY KEY,
    user_id INT NULL,
    title VARCHAR(150) NOT NULL DEFAULT 'New Store Chat',
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    CONSTRAINT fk_ai_sessions_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE SET NULL
);

CREATE TABLE IF NOT EXISTS ai_chat_messages (
    id INT AUTO_INCREMENT PRIMARY KEY,
    session_id INT NOT NULL,
    sender ENUM('User', 'Assistant') NOT NULL,
    message TEXT NOT NULL,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_ai_messages_session FOREIGN KEY (session_id) REFERENCES ai_chat_sessions(id) ON DELETE CASCADE,
    INDEX idx_ai_messages_session (session_id, created_at)
);

CREATE TABLE IF NOT EXISTS ai_insights (
    id INT AUTO_INCREMENT PRIMARY KEY,
    insight_type ENUM('RestockAdvice', 'ExpiryAction', 'RevenueSummary', 'ReturnInsight') NOT NULL,
    product_id INT NULL,
    summary TEXT NOT NULL,
    is_acknowledged BOOLEAN NOT NULL DEFAULT FALSE,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_ai_insights_product FOREIGN KEY (product_id) REFERENCES products(id) ON DELETE SET NULL,
    INDEX idx_ai_insights_type (insight_type, is_acknowledged)
);

-- ----------------------------------------------------------------------------
-- 12. Payment Transactions (SSLCommerz Sandbox & Stripe Sandbox Ledger)
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS payment_transactions (
    id INT AUTO_INCREMENT PRIMARY KEY,
    sale_id INT NOT NULL,
    gateway ENUM('Cash', 'SSLCommerz', 'Stripe') NOT NULL DEFAULT 'Cash',
    payment_channel VARCHAR(50) NOT NULL DEFAULT 'Cash',
    currency VARCHAR(10) NOT NULL DEFAULT 'BDT',
    amount DECIMAL(12, 2) NOT NULL DEFAULT 0.00,
    merchant_tran_id VARCHAR(100) NOT NULL UNIQUE,
    gateway_session_id VARCHAR(120) NULL,
    gateway_tran_id VARCHAR(120) NULL,
    validation_id VARCHAR(120) NULL,
    status ENUM('Pending', 'Paid', 'Failed', 'Cancelled', 'Refunded') NOT NULL DEFAULT 'Pending',
    is_sandbox BOOLEAN NOT NULL DEFAULT TRUE,
    notes VARCHAR(255) NULL,
    paid_at DATETIME NULL,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_payments_sale FOREIGN KEY (sale_id) REFERENCES sales(id) ON DELETE CASCADE,
    INDEX idx_payments_gateway_status (gateway, status),
    INDEX idx_payments_created (created_at)
);

-- ----------------------------------------------------------------------------
-- Seed: Default Demo Users, Suppliers, Products, Batches & Sample Activity
-- ----------------------------------------------------------------------------
INSERT IGNORE INTO users (full_name, email, password_hash, role, is_active) VALUES
    ('Hasin Esrak', 'admin@storezen.com', 'admin123', 'Admin', TRUE),
    ('Rima Akter', 'staff@storezen.com', 'staff123', 'Staff', TRUE);

INSERT IGNORE INTO suppliers (id, name, contact_person, phone, email, address) VALUES
    (1, 'Dhaka Mobile Wholesale Ltd.', 'Kamrul Hasan', '01711-223344', 'sales@dhakamobile.bd', 'Bashundhara City, Dhaka'),
    (2, 'TechPulse Accessories BD', 'Nusrat Jahan', '01819-556677', 'orders@techpulse.bd', 'Multiplan Center, Elephant Road, Dhaka');

INSERT IGNORE INTO products (id, category_id, sku, name, brand, image_url, cost_price, selling_price, stock_quantity, reorder_level) VALUES
    (1, 1, 'CHG-ANK-65W', 'Anker 65W GaN Fast Charger', 'Anker', '/images/products/charger.svg', 1850.00, 2650.00, 28, 10),
    (2, 2, 'CBL-BAS-100W', 'Baseus 100W USB-C Braided Cable (2m)', 'Baseus', '/images/products/cable.svg', 320.00, 580.00, 6, 15),
    (3, 3, 'AUD-QCY-T13', 'QCY T13 ANC Wireless Earbuds', 'QCY', '/images/products/earbuds.svg', 1450.00, 2150.00, 19, 8),
    (4, 4, 'CAS-SPG-15P', 'Spigen Ultra Hybrid Case (iPhone 15 Pro)', 'Spigen', '/images/products/case.svg', 950.00, 1650.00, 4, 10),
    (5, 5, 'PWB-XMI-20K', 'Xiaomi 20000mAh 33W Power Bank', 'Xiaomi', '/images/products/powerbank.svg', 1900.00, 2750.00, 14, 10),
    (6, 5, 'BAT-SAM-S23', 'Samsung S23 Replacement Battery Pack', 'Samsung OEM', '/images/products/battery.svg', 1200.00, 1950.00, 7, 10);

INSERT IGNORE INTO customers (id, full_name, phone, email, address) VALUES
    (1, 'Tanvir Ahmed', '01755-102030', 'tanvir@example.com', 'Dhanmondi, Dhaka'),
    (2, 'Farhana Rahman', '01911-405060', 'farhana@example.com', 'Uttara, Dhaka'),
    (3, 'Alex Morgan (Intl)', '+1-415-555-0192', 'alex.morgan@example.com', 'San Francisco, USA');

INSERT IGNORE INTO stock_batches (id, product_id, batch_number, quantity_received, quantity_remaining, expiry_date) VALUES
    (1, 5, 'BCH-PWB-2026A', 20, 14, DATE_ADD(CURDATE(), INTERVAL 18 DAY)),
    (2, 6, 'BCH-BAT-2026B', 10, 7, DATE_ADD(CURDATE(), INTERVAL -5 DAY)),
    (3, 1, 'BCH-CHG-2026C', 30, 28, DATE_ADD(CURDATE(), INTERVAL 365 DAY));

INSERT IGNORE INTO stock_alerts (id, product_id, alert_type, message, is_resolved) VALUES
    (1, 2, 'LowStock', 'Baseus 100W USB-C Braided Cable (2m) stock is 6 (reorder level: 15).', FALSE),
    (2, 4, 'LowStock', 'Spigen Ultra Hybrid Case (iPhone 15 Pro) stock is 4 (reorder level: 10).', FALSE),
    (3, 5, 'ExpiringSoon', 'Batch BCH-PWB-2026A for Xiaomi 20000mAh Power Bank expires within 30 days.', FALSE),
    (4, 6, 'Expired', 'Batch BCH-BAT-2026B for Samsung S23 Replacement Battery Pack has expired.', FALSE);

INSERT IGNORE INTO ai_insights (id, insight_type, product_id, summary, is_acknowledged) VALUES
    (1, 'RestockAdvice', 2, 'Baseus 100W USB-C Cable is down to 6 units (below reorder level 15). Suggested restock: 25 units.', FALSE),
    (2, 'ExpiryAction', 5, 'Xiaomi 20000mAh Power Bank batch BCH-PWB-2026A expires in 18 days. Consider a 10% clearance promo.', FALSE),
    (3, 'RevenueSummary', NULL, 'SSLCommerz (bKash/Rocket) and Stripe Sandbox gateways are configured and ready for POS checkout.', FALSE);
