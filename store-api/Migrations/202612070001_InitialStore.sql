CREATE TABLE "Users" (
    "Id" uuid PRIMARY KEY,
    "Email" text NOT NULL,
    "NormalizedEmail" text NOT NULL UNIQUE,
    "PasswordHash" text NOT NULL,
    "Role" text NOT NULL CHECK ("Role" IN ('Customer', 'Admin')),
    "CreatedAt" timestamptz NOT NULL
);
CREATE TABLE "Sessions" (
    "Id" uuid PRIMARY KEY,
    "UserId" uuid NOT NULL REFERENCES "Users"("Id") ON DELETE CASCADE,
    "TokenHash" text NOT NULL UNIQUE,
    "ExpiresAt" timestamptz NOT NULL
);
CREATE INDEX "IX_Sessions_UserId" ON "Sessions" ("UserId");
CREATE INDEX "IX_Sessions_ExpiresAt" ON "Sessions" ("ExpiresAt");
CREATE TABLE "Categories" (
    "Id" uuid PRIMARY KEY,
    "Name" text NOT NULL,
    "Slug" text NOT NULL UNIQUE
);
CREATE TABLE "Products" (
    "Id" uuid PRIMARY KEY,
    "CategoryId" uuid NOT NULL REFERENCES "Categories"("Id"),
    "Name" text NOT NULL,
    "Description" text NOT NULL,
    "PriceMinor" bigint NOT NULL CHECK ("PriceMinor" >= 0),
    "Stock" integer NOT NULL CHECK ("Stock" >= 0),
    "ImageUrl" text NOT NULL,
    "CreatedAt" timestamptz NOT NULL,
    "UpdatedAt" timestamptz NOT NULL
);
CREATE INDEX "IX_Products_CategoryId" ON "Products" ("CategoryId");
CREATE INDEX "IX_Products_PriceMinor" ON "Products" ("PriceMinor");
CREATE TABLE "Carts" (
    "Id" uuid PRIMARY KEY,
    "UserId" uuid NULL UNIQUE REFERENCES "Users"("Id") ON DELETE CASCADE,
    "GuestTokenHash" text NULL UNIQUE,
    "UpdatedAt" timestamptz NOT NULL,
    CHECK (("UserId" IS NULL) <> ("GuestTokenHash" IS NULL))
);
CREATE TABLE "CartItems" (
    "Id" uuid PRIMARY KEY,
    "CartId" uuid NOT NULL REFERENCES "Carts"("Id") ON DELETE CASCADE,
    "ProductId" uuid NOT NULL REFERENCES "Products"("Id"),
    "Quantity" integer NOT NULL CHECK ("Quantity" BETWEEN 1 AND 99),
    UNIQUE ("CartId", "ProductId")
);
CREATE INDEX "IX_CartItems_ProductId" ON "CartItems" ("ProductId");
CREATE TABLE "Orders" (
    "Id" uuid PRIMARY KEY,
    "UserId" uuid NOT NULL REFERENCES "Users"("Id"),
    "Status" text NOT NULL,
    "TotalMinor" bigint NOT NULL CHECK ("TotalMinor" >= 0),
    "AddressName" text NOT NULL,
    "AddressLine1" text NOT NULL,
    "AddressLine2" text NOT NULL,
    "City" text NOT NULL,
    "Region" text NOT NULL,
    "PostalCode" text NOT NULL,
    "IdempotencyKey" text NOT NULL,
    "CreatedAt" timestamptz NOT NULL,
    UNIQUE ("UserId", "IdempotencyKey")
);
CREATE INDEX "IX_Orders_UserId_CreatedAt" ON "Orders" ("UserId", "CreatedAt" DESC);
CREATE TABLE "OrderItems" (
    "Id" uuid PRIMARY KEY,
    "OrderId" uuid NOT NULL REFERENCES "Orders"("Id") ON DELETE CASCADE,
    "ProductId" uuid NOT NULL REFERENCES "Products"("Id"),
    "ProductName" text NOT NULL,
    "UnitPriceMinor" bigint NOT NULL CHECK ("UnitPriceMinor" >= 0),
    "Quantity" integer NOT NULL CHECK ("Quantity" BETWEEN 1 AND 99)
);
CREATE INDEX "IX_OrderItems_OrderId" ON "OrderItems" ("OrderId");
