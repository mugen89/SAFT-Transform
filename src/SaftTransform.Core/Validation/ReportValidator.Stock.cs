using SaftTransform.Core.Model;
using SaftTransform.Core.Reference;

namespace SaftTransform.Core.Validation;

public static partial class ReportValidator
{
    private sealed partial class Run
    {
        /// <summary>+1 for movement types that bring goods in, −1 for those that take goods out, 0 when either sign is possible.</summary>
        private static int Direction(string? movementType) => movementType?.Trim() switch
        {
            "10" or "20" or "40" or "60" or "110" => 1,
            "30" or "50" or "65" or "70" or "120" or "150" or "160" or "170" => -1,
            _ => 0,
        };

        private void MovementTypes()
        {
            const string S = "MovementTypes";
            var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in _f.MasterFiles.MovementTypeTable)
            {
                if (IsPlaceholder(t.SourceRef)) continue;
                if (Required(t.MovementType, t.SourceRef, S, "MovementType"))
                {
                    listed.Add(t.MovementType!.Trim());
                    InList(ListNames.StockMovementTypes, t.MovementType, t.SourceRef, S, "MovementType", "MT-NOM");
                }
                Required(t.Description, t.SourceRef, S, "Description");
            }
            foreach (var used in _f.SourceDocuments.MovementOfGoods.StockMovements.Where(m => !IsPlaceholder(m.SourceRef))
                         .Select(m => m.MovementType?.Trim()).Where(t => !Blank(t)).Distinct(StringComparer.OrdinalIgnoreCase))
                if (!listed.Contains(used!))
                    Error("MT-MISSING", $"Вид движение „{used}“ се използва, но липсва в таблицата с видове движения.",
                        $"Movement type '{used}' is used but missing from the movement types table.", SheetName(S), "MovementType", used);
        }

        private void PhysicalStock()
        {
            const string S = "PhysicalStock";
            var stock = new Dictionary<string, (decimal Open, decimal Close, string? Src)>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in _f.MasterFiles.PhysicalStock)
            {
                if (IsPlaceholder(p.SourceRef)) continue;
                var s = p.SourceRef;
                Required(p.WarehouseID, s, S, "WarehouseID");
                if (Required(p.ProductCode, s, S, "ProductCode") && !_products.ContainsKey(p.ProductCode!.Trim()))
                    Error("PS-PRD", $"Продукт „{p.ProductCode}“ липсва в лист „{SheetName("Products")}“.", $"Product '{p.ProductCode}' is missing from the '{SheetName("Products")}' sheet.",
                        At(s, "ProductCode"), "ProductCode", p.ProductCode);
                if (Required(p.ProductType, s, S, "ProductType")) InList(ListNames.InventoryTypes, p.ProductType, s, S, "ProductType", "PS-TYPE");
                if (Required(p.StockAccountCommodityCode, s, S, "StockAccountCommodityCode")) CnCode(p.StockAccountCommodityCode!, null, s, "StockAccountCommodityCode");
                Party(p.OwnerID, s, S, "OwnerID", null, "Owners");
                if (IsReal(p.OwnerID) && _owners.Count > 0 && !_owners.Contains(p.OwnerID!.Trim()))
                    Warn("PS-OWNER", $"Собственик „{p.OwnerID}“ липсва в лист „{SheetName("Owners")}“.", $"Owner '{p.OwnerID}' is missing from the '{SheetName("Owners")}' sheet.",
                        At(s, "OwnerID"), "OwnerID", p.OwnerID);
                Required(p.UOMPhysicalStock, s, S, "UOMPhysicalStock");
                RequiredValue(p.UOMToUOMBaseConversionFactor, s, S, "UOMToUOMBaseConversionFactor");
                RequiredValue(p.UnitPriceBegin, s, S, "UnitPriceBegin");
                RequiredValue(p.UnitPriceEnd, s, S, "UnitPriceEnd");
                RequiredValue(p.OpeningStockQuantity, s, S, "OpeningStockQuantity");
                RequiredValue(p.OpeningStockValue, s, S, "OpeningStockValue");
                RequiredValue(p.ClosingStockQuantity, s, S, "ClosingStockQuantity");
                RequiredValue(p.ClosingStockValue, s, S, "ClosingStockValue");
                StockValue(p.OpeningStockQuantity, p.UnitPriceBegin, p.OpeningStockValue, s, "OpeningStockValue", "начална", "opening");
                StockValue(p.ClosingStockQuantity, p.UnitPriceEnd, p.ClosingStockValue, s, "ClosingStockValue", "крайна", "closing");
                if (!Blank(p.ProductCode))
                {
                    var key = p.ProductCode!.Trim();
                    var v = stock.TryGetValue(key, out var prev) ? prev : (Open: 0m, Close: 0m, Src: s);
                    stock[key] = (v.Open + (p.OpeningStockQuantity ?? 0m), v.Close + (p.ClosingStockQuantity ?? 0m), v.Src ?? s);
                }
            }

            // Opening quantity + movements = closing quantity, per product (warehouse transfers cancel out).
            var moved = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in _f.SourceDocuments.MovementOfGoods.StockMovements.Where(m => !IsPlaceholder(m.SourceRef)).SelectMany(m => m.Lines))
                if (!Blank(l.ProductCode) && l.Quantity is { } q)
                    moved[l.ProductCode!.Trim()] = moved.GetValueOrDefault(l.ProductCode.Trim()) + q * (l.UOMToUOMPhysicalStockConversionFactor ?? 1m);
            foreach (var (code, (open, close, src)) in stock)
            {
                var m = moved.GetValueOrDefault(code);
                if (Math.Abs(open + m - close) > 0.001m)
                    Warn("PS-QTY", $"Продукт {code}: начално количество {Q(open)} + движения {Q(m)} = {Q(open + m)}, а крайното количество е {Q(close)}.",
                        $"Product {code}: opening quantity {Q(open)} + movements {Q(m)} = {Q(open + m)}, but the closing quantity is {Q(close)}.",
                        At(src, "ClosingStockQuantity"), "ClosingStockQuantity", Q(close));
            }
        }

        private void StockValue(decimal? qty, decimal? price, decimal? value, string? src, string key, string whichBg, string whichEn)
        {
            if (qty is not { } q || price is not { } p || value is not { } v) return;
            var expected = Math.Round(q * p, 2, MidpointRounding.AwayFromZero);
            if (Math.Abs(expected - v) > Math.Max(0.05m, Math.Abs(v) * 0.01m))
                Info("PS-VALUE", $"Количество {Q(q)} × единична цена {F(p)} = {F(expected)}, а {whichBg}та стойност е {F(v)}.",
                    $"Quantity {Q(q)} × unit price {F(p)} = {F(expected)}, but the {whichEn} value is {F(v)}.", At(src, key), key, F(v));
        }

        private void Movements()
        {
            const string H = "StockMovements", Ls = "StockMovementLines";
            var mg = _f.SourceDocuments.MovementOfGoods;
            var refs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var real = mg.StockMovements.Where(m => !IsPlaceholder(m.SourceRef)).ToList();
            foreach (var m in real)
            {
                var s = m.SourceRef;
                if (Required(m.MovementReference, s, H, "MovementReference") && !refs.Add(m.MovementReference!.Trim()))
                    Error("MG-DUP", $"Номерът на движението „{m.MovementReference}“ се повтаря.", $"Movement reference '{m.MovementReference}' is repeated.",
                        At(s, "MovementReference"), "MovementReference", m.MovementReference);
                if (RequiredValue(m.MovementDate, s, H, "MovementDate") && !InPeriod(m.MovementDate))
                    Warn("MG-DATE", $"Датата на движението {m.MovementDate:dd.MM.yyyy} е извън периода на файла.", $"The movement date {m.MovementDate:dd.MM.yyyy} is outside the file period.",
                        At(s, "MovementDate"), "MovementDate");
                if (Required(m.MovementType, s, H, "MovementType")) InList(ListNames.StockMovementTypes, m.MovementType, s, H, "MovementType", "MG-TYPE");
                Required(m.SourceID, s, H, "SourceID");
                Required(m.SystemID, s, H, "SystemID");
                Required(m.DocumentType, s, H, "DocumentType");
                Required(m.DocumentNumber, s, H, "DocumentNumber");
                if (m.Lines.Count == 0)
                {
                    Error("MG-NOLINES", $"Движение „{m.MovementReference}“ няма редове (лист „{SheetName(Ls)}“).", $"Movement '{m.MovementReference}' has no lines (sheet '{SheetName(Ls)}').",
                        At(s, "MovementReference"), "MovementReference", m.MovementReference);
                    continue;
                }
                var direction = Direction(m.MovementType);
                var lineNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var l in m.Lines)
                {
                    var ls = l.SourceRef;
                    if (Required(l.LineNumber, ls, Ls, "LineNumber") && !lineNumbers.Add(l.LineNumber!.Trim()))
                        Error("MGL-DUP", $"Номер на ред „{l.LineNumber}“ се повтаря в движение „{m.MovementReference}“.",
                            $"Line number '{l.LineNumber}' is repeated in movement '{m.MovementReference}'.", At(ls, "LineNumber"), "LineNumber", l.LineNumber);
                    Account(l.AccountID, ls, Ls, "AccountID");
                    Required(l.TransactionID, ls, Ls, "TransactionID");
                    Party(l.CustomerID, ls, Ls, "CustomerID", null, "Customers");
                    Party(l.SupplierID, ls, Ls, "SupplierID", null, "Suppliers");
                    if (Required(l.ProductCode, ls, Ls, "ProductCode") && l.ProductCode!.Trim() != "0" && !_products.ContainsKey(l.ProductCode.Trim()))
                        Error("MGL-PRD", $"Продукт „{l.ProductCode}“ липсва в лист „{SheetName("Products")}“.", $"Product '{l.ProductCode}' is missing from the '{SheetName("Products")}' sheet.",
                            At(ls, "ProductCode"), "ProductCode", l.ProductCode);
                    if (RequiredValue(l.Quantity, ls, Ls, "Quantity") && direction != 0 && l.Quantity!.Value != 0 && Math.Sign(l.Quantity.Value) != direction)
                        Warn("MGL-SIGN", direction > 0
                                ? $"Вид движение {m.MovementType} е постъпване — количеството трябва да е положително (+ за входящи, − за изходящи)."
                                : $"Вид движение {m.MovementType} е изписване — количеството трябва да е отрицателно (+ за входящи, − за изходящи).",
                            direction > 0
                                ? $"Movement type {m.MovementType} is incoming — the quantity should be positive (+ incoming, − outgoing)."
                                : $"Movement type {m.MovementType} is outgoing — the quantity should be negative (+ incoming, − outgoing).",
                            At(ls, "Quantity"), "Quantity", Q(l.Quantity.Value));
                    Required(l.UnitOfMeasure, ls, Ls, "UnitOfMeasure");
                    RequiredValue(l.UOMToUOMPhysicalStockConversionFactor, ls, Ls, "UOMToUOMPhysicalStockConversionFactor");
                    RequiredValue(l.BookValue, ls, Ls, "BookValue");
                    Required(l.MovementSubType, ls, Ls, "MovementSubType");
                    foreach (var t in l.TaxInformation) Tax(t, ls, Ls, null, null);
                }
            }

            if (real.Count > 0 && real.Count == mg.StockMovements.Count)
            {
                var c = Totals.ForMovements(mg);
                var at = SheetName(H);
                if (mg.DeclaredNumberOfMovementLines is { } n && n != c.Lines)
                    Error("TOT-COUNT", $"Движения: декларираният брой редове {n} ≠ действителния {c.Lines}.", $"Movements: the declared number of lines {n} ≠ the actual {c.Lines}.", at);
                if (mg.DeclaredTotalQuantityReceived is { } rec && Math.Abs(rec - c.Received) > 0.000001m)
                    Error("TOT-RECEIVED", $"Движения: декларираното общо постъпило количество {Q(rec)} ≠ сбора {Q(c.Received)}.",
                        $"Movements: the declared total quantity received {Q(rec)} ≠ the sum {Q(c.Received)}.", at);
                if (mg.DeclaredTotalQuantityIssued is { } iss && Math.Abs(Math.Abs(iss) - Math.Abs(c.Issued)) > 0.000001m)
                    Error("TOT-ISSUED", $"Движения: декларираното общо изписано количество {Q(iss)} ≠ сбора {Q(c.Issued)}.",
                        $"Movements: the declared total quantity issued {Q(iss)} ≠ the sum {Q(c.Issued)}.", at);
            }
        }
    }
}
