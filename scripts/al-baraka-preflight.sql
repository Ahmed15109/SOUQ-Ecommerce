-- READ ONLY. Run against a restored production copy before the September launch migrations.
-- Keep scripts/migration-preflight.sql for earlier July hardening prerequisites.
SET NOCOUNT ON;
SELECT DB_NAME() AS DatabaseName, SYSUTCDATETIME() AS ObservedAtUtc;
IF OBJECT_ID(N'dbo.__EFMigrationsHistory') IS NULL
BEGIN
    SELECT N'Missing EF migration history. Do not apply an assumed upgrade path.' AS Blocker;
    RETURN;
END;
SELECT MigrationId, ProductVersion FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;
IF OBJECT_ID(N'dbo.Orders') IS NULL OR OBJECT_ID(N'dbo.OrderItems') IS NULL
BEGIN
    SELECT N'Expected order schema missing. Inspect the deployed schema first.' AS Blocker;
    RETURN;
END;
SELECT COUNT_BIG(*) AS NegativeLegacyLinesBlockingDiscountConstraint FROM dbo.OrderItems WHERE LineTotal < 0;
SELECT TOP (100) Id, OrderId, LineTotal FROM dbo.OrderItems WHERE LineTotal < 0 ORDER BY Id;
SELECT COUNT_BIG(*) AS ExistingOrders, SUM(CASE WHEN Status = 3 THEN CONVERT(bigint,1) ELSE 0 END) AS DeliveredOrders
FROM dbo.Orders;
SELECT COUNT_BIG(*) AS LegacyOrderItems FROM dbo.OrderItems;
SELECT COUNT_BIG(*) AS OverlappingWeightTierPairs
FROM dbo.ProductWeightTiers a JOIN dbo.ProductWeightTiers b ON a.ProductId=b.ProductId AND a.Id<b.Id
WHERE a.FromKg < b.ToKg AND b.FromKg < a.ToKg;
SELECT COUNT_BIG(*) AS DuplicateCartOwners FROM (SELECT UserId FROM dbo.Carts GROUP BY UserId HAVING COUNT_BIG(*)>1) d;
SELECT COUNT_BIG(*) AS DuplicateDefaultAddressOwners FROM (SELECT UserId FROM dbo.Addresses WHERE IsDefault=1 GROUP BY UserId HAVING COUNT_BIG(*)>1) d;
-- Dynamic read-only statements allow this script to run before or after the additive columns exist.
IF COL_LENGTH(N'dbo.Orders', N'PricingVersion') IS NOT NULL
    EXEC(N'SELECT PricingVersion, COUNT_BIG(*) AS Orders FROM dbo.Orders GROUP BY PricingVersion;
           SELECT COUNT_BIG(*) AS LegacyDeliveredWithoutKnownCompletion FROM dbo.Orders WHERE Status=3 AND CompletedAtUtc IS NULL;
           SELECT COUNT_BIG(*) AS InvalidNewFinancialSnapshots FROM dbo.Orders WHERE PricingVersion=1 AND
             (DiscountTotal<0 OR DiscountTotal>Subtotal OR DeliveryFee<>15 OR Total<>Subtotal-DiscountTotal+DeliveryFee);');
SELECT N'No data changed. Review findings; never fabricate payment dates, classifications, or repair money automatically.' AS ReviewInstruction;
