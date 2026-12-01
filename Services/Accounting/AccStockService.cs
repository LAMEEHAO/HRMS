using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed record StockLine(AccItem Item, decimal Quantity, List<string> Serials, long? LineId);

public sealed class AccStockService(HrmsDbContext db)
{
    private static readonly char[] Sep = { '\n', '\r', ',', ';' };

    public static List<string> ParseSerials(string? text) =>
        (text ?? "")
            .Split(Sep, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();

    private static List<string> Err(string message) => new() { message };

    public async Task<decimal> OnHandAsync(long companyId, long itemId) =>
        await db
            .AccStockMovements.Where(m => m.CompanyId == companyId && m.ItemId == itemId)
            .SumAsync(m => (decimal?)m.Quantity)
        ?? 0m;

    // ------------------------------------------------------------ transaction wrapper
    private async Task<List<string>> InTransactionAsync(Func<Task<List<string>>> work)
    {
        var errors = new List<string>();
        await db
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync();
                try
                {
                    errors = await work();
                    if (errors.Count == 0)
                    {
                        await db.SaveChangesAsync();
                        await tx.CommitAsync();
                    }
                    else
                        await tx.RollbackAsync();
                }
                catch (DbUpdateConcurrencyException)
                {
                    errors = Err(Loc.T("Someone else changed this document. Reload it and try again."));
                }
            });
        return errors;
    }

    // Holds the item rows until the transaction ends, so stock checks cannot race.
    private Task LockItemsAsync(IEnumerable<long> ids)
    {
        var itemIds = ids.Distinct().OrderBy(x => x).ToArray();
        if (itemIds.Length == 0) return Task.CompletedTask;
        var json=System.Text.Json.JsonSerializer.Serialize(itemIds);
        return db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT Id FROM dbo.AccItems WITH (UPDLOCK, HOLDLOCK) WHERE Id IN (SELECT CONVERT(bigint,[value]) FROM OPENJSON({json}))");

    }

    // ------------------------------------------------------------ checks
    private static IEnumerable<string> CheckSerialCounts(IEnumerable<StockLine> lines, string label)
    {
        foreach (var l in lines)
        {
            if (l.Quantity != decimal.Truncate(l.Quantity))
                yield return Loc.T("{0}: items with serial numbers must be whole units (got {1}).", label, l.Quantity.ToString("0.####"));
            else if (l.Serials.Count != (int)l.Quantity)
                yield return Loc.T("{0}: quantity is {1} but {2} serial number(s) were entered.", label, l.Quantity.ToString("0.####"), l.Serials.Count);
            if (l.Serials.Any(s => s.Length > 100))
                yield return Loc.T("{0}: a serial number is longer than 100 characters.", label);
        }
    }

    private async Task<List<string>> CheckIssueAsync(long companyId, List<StockLine> lines)
    {
        var errors = new List<string>();

        foreach (var g in lines.Where(l => l.Item.TracksStock).GroupBy(l => l.Item.Id))
        {
            var item = g.First().Item;
            var label = $"{item.Code} {item.Name}";
            var need = g.Sum(l => l.Quantity);
            var onHand = await OnHandAsync(companyId, item.Id);

            if (need > onHand)
                errors.Add(
                    Loc.T("{0}: {1} needed but only {2} on hand (short by {3}).", label, need.ToString("0.####"), onHand.ToString("0.####"), (need - onHand).ToString("0.####"))
                );

            if (!item.TracksSerial)
                continue;

            errors.AddRange(CheckSerialCounts(g, label));
            var all = g.SelectMany(l => l.Serials).ToList();

            var dup = all.GroupBy(s => s, StringComparer.OrdinalIgnoreCase)
                .Where(x => x.Count() > 1)
                .Select(x => x.Key)
                .ToList();
            if (dup.Count > 0)
                errors.Add(
                    Loc.T("{0}: serial number(s) entered more than once: {1}.", label, string.Join(", ", dup))
                );

            var rows = await db
                .AccSerials.Where(s =>
                    s.CompanyId == companyId && s.ItemId == item.Id && all.Contains(s.SerialNo)
                )
                .ToListAsync();
            var byNo = rows.ToDictionary(r => r.SerialNo, StringComparer.OrdinalIgnoreCase);

            foreach (var no in all.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!byNo.TryGetValue(no, out var row))
                    errors.Add(
                        Loc.T("{0}: serial {1} is not in the stock records. Record it with a goods received note or a stock adjustment first.", label, no)
                    );
                else if (row.Status == "Sold")
                    errors.Add(
                        Loc.T("{0}: serial {1} was already delivered{2}.", label, no, await DeliveredOnAsync(row))
                    );
                else if (row.Status != "InStock")
                    errors.Add(Loc.T("{0}: serial {1} is not in stock ({2}).", label, no, Loc.T(row.Status)));
            }
        }
        return errors;
    }

    private async Task<string> DeliveredOnAsync(AccSerial row)
    {
        if (row.DeliveredLineId == null)
            return "";
        var no = await db
            .AccStockDocumentLines.Where(l => l.Id == row.DeliveredLineId)
            .Select(l => l.StockDocument!.DocNo)
            .FirstOrDefaultAsync();
        return no == null ? "" : " " + Loc.T("on {0}", no);
    }

    private async Task<List<string>> CheckReceiveAsync(long companyId, List<StockLine> lines)
    {
        var errors = new List<string>();

        foreach (
            var g in lines
                .Where(l => l.Item.TracksStock && l.Item.TracksSerial)
                .GroupBy(l => l.Item.Id)
        )
        {
            var item = g.First().Item;
            var label = $"{item.Code} {item.Name}";
            errors.AddRange(CheckSerialCounts(g, label));
            var all = g.SelectMany(l => l.Serials).ToList();

            var dup = all.GroupBy(s => s, StringComparer.OrdinalIgnoreCase)
                .Where(x => x.Count() > 1)
                .Select(x => x.Key)
                .ToList();
            if (dup.Count > 0)
                errors.Add(
                    Loc.T("{0}: serial number(s) entered more than once: {1}.", label, string.Join(", ", dup))
                );

            var existing = await db
                .AccSerials.Where(s =>
                    s.CompanyId == companyId && s.ItemId == item.Id && all.Contains(s.SerialNo)
                )
                .Select(s => new { s.SerialNo, s.Status })
                .ToListAsync();
            foreach (var e in existing)
                errors.Add(Loc.T("{0}: serial {1} is already recorded ({2}).", label, e.SerialNo, Loc.T(e.Status)));
        }
        return errors;
    }

    private async Task<List<string>> CheckSourceQuantitiesAsync(
        AccStockDocument doc,
        List<AccStockDocumentLine> lines
    )
    {
        var errors = new List<string>();
        var what = doc.Kind == "DO" ? Loc.T("invoice") : Loc.T("bill");

        foreach (var l in lines.Where(x => x.SourceLineId != null))
        {
            var ordered = await db
                .AccDocumentLines.Where(x => x.Id == l.SourceLineId)
                .Select(x => (decimal?)x.Quantity)
                .FirstOrDefaultAsync();
            if (ordered == null)
            {
                errors.Add(Loc.T("Line {0}: the {1} line no longer exists.", l.LineNumber, what));
                continue;
            }

            var others =
                await db
                    .AccStockDocumentLines.Where(x =>
                        x.SourceLineId == l.SourceLineId
                        && x.StockDocumentId != doc.Id
                        && x.StockDocument!.Kind == doc.Kind
                        && x.StockDocument.Status != "Cancelled"
                    )
                    .SumAsync(x => (decimal?)x.Quantity)
                ?? 0m;

            if (others + l.Quantity > ordered)
                errors.Add(
                    Loc.T("Line {0} ({1}): {2} here plus {3} on other documents is more than the {4} on the {5}.", l.LineNumber, l.Description, l.Quantity.ToString("0.####"), others.ToString("0.####"), ordered.Value.ToString("0.####"), what)
                );
        }
        return errors;
    }

    // ------------------------------------------------------------ applying
    private static AccStockMovement Move(
        long companyId,
        StockLine l,
        DateTime date,
        decimal qty,
        string type,
        string src,
        long? srcId,
        string user,
        string? notes
    ) =>
        new()
        {
            CompanyId = companyId,
            ItemId = l.Item.Id,
            MovementDate = date.Date,
            Quantity = qty,
            MovementType = type,
            SourceType = src,
            SourceId = srcId,
            Notes = notes,
            CreatedBy = user,
        };

    private void ApplyReceive(
        long companyId,
        List<StockLine> lines,
        DateTime date,
        string type,
        string src,
        long? srcId,
        string user,
        string? notes
    )
    {
        foreach (var l in lines.Where(x => x.Item.TracksStock))
        {
            db.AccStockMovements.Add(
                Move(companyId, l, date, l.Quantity, type, src, srcId, user, notes)
            );

            if (l.Item.TracksSerial)
                foreach (var no in l.Serials)
                    db.AccSerials.Add(
                        new AccSerial
                        {
                            CompanyId = companyId,
                            ItemId = l.Item.Id,
                            SerialNo = no,
                            Status = "InStock",
                            ReceivedAt = date.Date,
                            ReceivedLineId = l.LineId,
                        }
                    );
        }
    }

    private async Task ApplyIssueAsync(
        long companyId,
        List<StockLine> lines,
        DateTime date,
        string type,
        string src,
        long? srcId,
        string user,
        string? notes,
        long? customerId
    )
    {
        foreach (var l in lines.Where(x => x.Item.TracksStock))
        {
            db.AccStockMovements.Add(
                Move(companyId, l, date, -l.Quantity, type, src, srcId, user, notes)
            );
            if (!l.Item.TracksSerial)
                continue;

            var rows = await db
                .AccSerials.Where(s =>
                    s.CompanyId == companyId
                    && s.ItemId == l.Item.Id
                    && l.Serials.Contains(s.SerialNo)
                )
                .ToListAsync();
            foreach (var r in rows)
            {
                r.Status = type == "Sale" ? "Sold" : "Removed";
                r.DeliveredLineId = l.LineId;
                r.SoldAt = date.Date;
                r.CustomerId = customerId;
            }
        }
    }

    // ------------------------------------------------------------ public operations
    /// <summary>Posts a draft delivery order (stock out) or goods received note (stock in).</summary>
    public Task<List<string>> PostAsync(long companyId, long docId, string user) =>
        InTransactionAsync(async () =>
        {
            var doc = await db
                .AccStockDocuments.Include(d => d.Lines)
                .FirstOrDefaultAsync(d => d.Id == docId && d.CompanyId == companyId);
            if (doc == null)
                return Err(Loc.T("Document not found."));
            if (doc.Status != "Draft")
                return Err(Loc.T("Only a draft can be posted."));

            var lines = doc.Lines.Where(l => l.Quantity > 0).ToList();
            if (lines.Count == 0)
                return Err(Loc.T("Enter a quantity on at least one line."));

            var ids = lines.Select(l => l.ItemId).Distinct().ToList();
            await LockItemsAsync(ids);
            var items = await db
                .AccItems.Where(i => i.CompanyId == companyId && ids.Contains(i.Id))
                .ToDictionaryAsync(i => i.Id);

            var errors = new List<string>();
            var stock = new List<StockLine>();
            foreach (var l in lines)
            {
                if (!items.TryGetValue(l.ItemId, out var item))
                {
                    errors.Add(Loc.T("Line {0}: the stock item no longer exists.", l.LineNumber));
                    continue;
                }
                if (!item.IsActive)
                    errors.Add(Loc.T("{0}: this item is inactive.", item.Code));
                stock.Add(new StockLine(item, l.Quantity, ParseSerials(l.SerialText), l.Id));
            }

            errors.AddRange(await CheckSourceQuantitiesAsync(doc, lines));
            if (errors.Count > 0)
                return errors;

            errors.AddRange(
                doc.Kind == "DO"
                    ? await CheckIssueAsync(companyId, stock)
                    : await CheckReceiveAsync(companyId, stock)
            );
            if (errors.Count > 0)
                return errors;

            if (doc.Kind == "DO")
                await ApplyIssueAsync(
                    companyId,
                    stock,
                    doc.DocDate,
                    "Sale",
                    "DO",
                    doc.Id,
                    user,
                    doc.DocNo,
                    doc.ContactId
                );
            else
                ApplyReceive(
                    companyId,
                    stock,
                    doc.DocDate,
                    "Purchase",
                    "GRN",
                    doc.Id,
                    user,
                    doc.DocNo
                );

            doc.Status = "Posted";
            doc.PostedAt = DateTime.UtcNow;
            doc.PostedBy = user;
            return errors;
        });

    /// <summary>Cancels a posted delivery order: stock and serial numbers go back.</summary>
    public Task<List<string>> CancelDeliveryAsync(
        long companyId,
        long docId,
        string reason,
        string user
    ) =>
        InTransactionAsync(async () =>
        {
            var doc = await db
                .AccStockDocuments.Include(d => d.Lines)
                .FirstOrDefaultAsync(d => d.Id == docId && d.CompanyId == companyId);
            if (doc == null)
                return Err(Loc.T("Document not found."));
            if (doc.Kind != "DO" || doc.Status != "Posted")
                return Err(Loc.T("Only a posted delivery order can be cancelled."));

            var ids = doc.Lines.Select(l => l.ItemId).Distinct().ToList();
            await LockItemsAsync(ids);
            var items = await db
                .AccItems.Where(i => i.CompanyId == companyId && ids.Contains(i.Id))
                .ToDictionaryAsync(i => i.Id);

            foreach (
                var l in doc.Lines.Where(x =>
                    items.ContainsKey(x.ItemId) && items[x.ItemId].TracksStock
                )
            )
                db.AccStockMovements.Add(
                    Move(
                        companyId,
                        new StockLine(items[l.ItemId], l.Quantity, new(), l.Id),
                        DateTime.Today,
                        l.Quantity,
                        "Return",
                        "DO",
                        doc.Id,
                        user,
                        $"{doc.DocNo} cancelled: {reason}"
                    )
                );

            var lineIds = doc.Lines.Select(l => (long?)l.Id).ToList();
            var serials = await db
                .AccSerials.Where(s =>
                    s.CompanyId == companyId && lineIds.Contains(s.DeliveredLineId)
                )
                .ToListAsync();
            foreach (var s in serials)
            {
                s.Status = "InStock";
                s.DeliveredLineId = null;
                s.SoldAt = null;
                s.CustomerId = null;
            }

            doc.Status = "Cancelled";
            doc.CancelledAt = DateTime.UtcNow;
            doc.CancelledBy = user;
            doc.CancelReason = reason;
            return new List<string>();
        });

    /// <summary>Stock adjustment: the way to correct counts or enter opening stock.</summary>
    public Task<List<string>> AdjustAsync(
        long companyId,
        long itemId,
        bool receive,
        decimal qty,
        string? serialText,
        DateTime date,
        string reason,
        string user
    ) =>
        InTransactionAsync(async () =>
        {
            if (qty <= 0m || qty > 1_000_000m)
                return Err(Loc.T("Enter a quantity above 0."));
            if (string.IsNullOrWhiteSpace(reason))
                return Err(Loc.T("A reason is required for a stock adjustment."));
            if (date.Year < 2000 || date.Year > 2100)
                return Err(Loc.T("Enter a valid date."));

            await LockItemsAsync(new[] { itemId });
            var item = await db.AccItems.FirstOrDefaultAsync(i =>
                i.Id == itemId && i.CompanyId == companyId
            );
            if (item == null)
                return Err(Loc.T("Item not found."));
            if (!item.IsActive || !item.TracksStock)
                return Err(Loc.T("Only active, stock-tracked items can be adjusted."));

            var line = new StockLine(item, Math.Round(qty, 4), ParseSerials(serialText), null);
            var errors = receive
                ? await CheckReceiveAsync(companyId, new() { line })
                : await CheckIssueAsync(companyId, new() { line });
            if (errors.Count > 0)
                return errors;

            var note = reason.Trim().Length > 300 ? reason.Trim()[..300] : reason.Trim();
            if (receive)
                ApplyReceive(
                    companyId,
                    new() { line },
                    date,
                    "Adjustment",
                    "ADJ",
                    null,
                    user,
                    note
                );
            else
                await ApplyIssueAsync(
                    companyId,
                    new() { line },
                    date,
                    "Adjustment",
                    "ADJ",
                    null,
                    user,
                    note,
                    null
                );
            return errors;
        });
}
