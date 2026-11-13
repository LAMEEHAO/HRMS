using HrmsLogin.Models;

namespace HrmsLogin.Services;

/// <summary>Static description of one kind of accounting document.</summary>
public sealed record AccDocTypeInfo(
    string Code,
    string Label,
    string PluralLabel,
    string Side, // "Purchase" or "Sales"
    string Slug, // module slug that controls access
    bool ContactIsSupplier,
    string ContactLabel, // Supplier / Customer
    string ReferenceLabel, // what the other party's number is called
    string DateLabel,
    string DueLabel,
    string[] Statuses,
    string[] EditableStatuses,
    bool IsPayable, // bills and invoices carry payments
    string OpenStatus // the status in which a payable document waits for payment
);

/// <summary>One button on a document: moves it from one status to another.</summary>
public sealed record AccTransition(
    string Action,
    string Label,
    string[] From,
    string To,
    bool NeedsApprove = false,
    bool Danger = false
);

/// <summary>Creating the next document in the chain from this one.</summary>
public sealed record AccConversion(
    string FromType,
    string[] FromStatuses,
    string ToType,
    string SourceStatusAfter,
    string ButtonLabel,
    string? ReferencePrompt // asks for the other party's number when the next document needs it
);

public static class AccDocTypes
{
    //Procurement
    public const string Rfq = "RFQ";
    public const string SupplierQuote = "SQ";
    public const string PurchaseOrder = "PO";
    public const string VendorBill = "VBILL";

    //Sales
    public const string SalesQuote = "SQUOTE";
    public const string SalesOrder = "SORDER";
    public const string SalesInvoice = "SINV";

    public static readonly IReadOnlyList<AccDocTypeInfo> All =
    [
        // Procurement
        new(Rfq, "Request for Quotation", "Requests for Quotation", "Purchase", "purchase-rfq",
            true, "Supplier", "Our reference", "RFQ date", "Reply needed by",
            ["Draft", "Sent", "Quoted", "Cancelled"],
            ["Draft", "Sent"], false, ""),
        new(SupplierQuote, "Supplier Quotation", "Supplier Quotations", "Purchase", "purchase-rfq",
            true, "Supplier", "Supplier quotation no.", "Quotation date", "Valid until",
            ["Draft", "Received", "Converted", "Rejected", "Expired", "Cancelled"],
            ["Draft"], false, ""),
        new(PurchaseOrder, "Purchase Order", "Purchase Orders", "Purchase", "purchase-orders",
            true, "Supplier", "Supplier quotation no.", "Order date", "Expected delivery",
            ["Draft", "Issued", "Received", "Billed", "Cancelled"],
            ["Draft"], false, ""),
        new(VendorBill, "Purchase Invoice", "Purchase Invoices", "Purchase", "purchase-invoices",
            true, "Supplier", "Supplier invoice no.", "Bill date", "Payment due",
            ["Draft", "Posted", "PartiallyPaid", "Paid", "Cancelled"],
            ["Draft"], true, "Posted"),
        
        // Sales
        new(SalesQuote, "Sales Quotation", "Sales Quotations", "Sales", "sales-quotations",
            false, "Customer", "Customer enquiry no.", "Quotation date", "Valid until",
            ["Draft", "Sent", "Accepted", "Converted", "Rejected", "Expired", "Cancelled"],
            ["Draft"], false, ""),
        new(SalesOrder, "Customer Purchase Order", "Customer Purchase Orders", "Sales", "sales-orders",
            false, "Customer", "Customer PO no.", "PO received on", "Delivery date",
            ["Draft", "Confirmed", "Invoiced", "Cancelled"],
            ["Draft"], false, ""),
        new(SalesInvoice, "Sales Invoice", "Sales Invoices", "Sales", "sales-invoices",
            false, "Customer", "Customer PO no.", "Invoice date", "Payment due",
            ["Draft", "Issued", "PartiallyPaid", "Paid", "Cancelled"],
            ["Draft"], true, "Issued"),
    ];

    public static AccDocTypeInfo? Find(string? code) =>
        All.FirstOrDefault(t => string.Equals(t.Code, code, StringComparison.OrdinalIgnoreCase));

    public static AccDocTypeInfo? FindBySlug(string? slug) =>
        All.FirstOrDefault(t => string.Equals(t.Slug, slug, StringComparison.OrdinalIgnoreCase));
}

public static class AccountingWorkflow
{
    public static readonly IReadOnlyDictionary<string, AccTransition[]> Transitions =
        new Dictionary<string, AccTransition[]>
        {
            // Procurement
            [AccDocTypes.Rfq] =
            [
                new("send", "Mark as sent to supplier", ["Draft"], "Sent"),
                new("cancel", "Cancel RFQ", ["Draft", "Sent"], "Cancelled", Danger: true),
            ],
            [AccDocTypes.SupplierQuote] =
            [
                new("confirm", "Confirm quotation", ["Draft"], "Received"),
                new("reopen", "Reopen for editing", ["Received"], "Draft"),
                new("reject", "Mark as rejected", ["Received"], "Rejected", Danger: true),
                new("expire", "Mark as expired", ["Received"], "Expired", Danger: true),
                new("cancel", "Cancel quotation", ["Draft", "Received"], "Cancelled", Danger: true),
            ],
            [AccDocTypes.PurchaseOrder] =
            [
                new("issue", "Issue to supplier", ["Draft"], "Issued", NeedsApprove: true),
                new("receive", "Mark goods / services received", ["Issued"], "Received"),
                new("cancel", "Cancel order", ["Draft", "Issued"], "Cancelled", Danger: true),
            ],
            [AccDocTypes.VendorBill] =
            [
                new("post", "Post bill", ["Draft"], "Posted", NeedsApprove: true),
                new("cancel", "Cancel bill", ["Draft", "Posted"], "Cancelled", Danger: true),
            ],

            // Sales
            [AccDocTypes.SalesQuote] =
            [
                new("send", "Mark as sent to customer", ["Draft"], "Sent"),
                new("accept", "Customer accepted", ["Sent"], "Accepted"),
                new("reject", "Customer rejected", ["Sent"], "Rejected", Danger: true),
                new("expire", "Mark as expired", ["Sent"], "Expired", Danger: true),
                new("cancel", "Cancel quotation", ["Draft", "Sent"], "Cancelled", Danger: true),
            ],
            [AccDocTypes.SalesOrder] =
            [
                new("confirm", "Confirm order", ["Draft"], "Confirmed"),
                new("cancel", "Cancel order", ["Draft", "Confirmed"], "Cancelled", Danger: true),
            ],
            [AccDocTypes.SalesInvoice] =
            [
                new("issue", "Issue invoice", ["Draft"], "Issued", NeedsApprove: true),
                new("cancel", "Cancel invoice", ["Draft", "Issued"], "Cancelled", Danger: true),
            ],
        };

    public static readonly IReadOnlyList<AccConversion> Conversions =
    [
        new(AccDocTypes.Rfq, ["Sent"], AccDocTypes.SupplierQuote, "Quoted", "Record supplier quotation", null),
        new(AccDocTypes.SupplierQuote, ["Received"], AccDocTypes.PurchaseOrder, "Converted", "Create purchase order", null),        
        new(AccDocTypes.PurchaseOrder, ["Issued", "Received"], AccDocTypes.VendorBill, "Billed",
            "Create purchase invoice", "Supplier invoice number"),
        new(AccDocTypes.SalesQuote, ["Accepted"], AccDocTypes.SalesOrder, "Converted",
            "Record customer purchase order", "Customer PO number"),
        new(AccDocTypes.SalesOrder, ["Confirmed"], AccDocTypes.SalesInvoice, "Invoiced", "Create sales invoice", null),
    ];

    public static AccTransition? FindTransition(string docType, string action) =>
        Transitions.TryGetValue(docType, out var list)
            ? list.FirstOrDefault(t => string.Equals(t.Action, action, StringComparison.OrdinalIgnoreCase))
            : null;

    public static AccConversion? FindConversion(string docType) =>
        Conversions.FirstOrDefault(c => c.FromType == docType);

    public static IEnumerable<AccTransition> AvailableTransitions(AccDocument doc)
    {
        if (!Transitions.TryGetValue(doc.DocType, out var list))
            return [];

        return list.Where(t =>
            t.From.Contains(doc.Status)
            // A bill or invoice that already has payments cannot simply be cancelled.
            && !(t.Action == "cancel" && doc.AmountPaid > 0)
        );
    }

    public static bool IsEditable(AccDocument doc)
    {
        var info = AccDocTypes.Find(doc.DocType);
        return info != null && info.EditableStatuses.Contains(doc.Status);
    }

    /// <summary>The status a bill or invoice should have for the amount paid so far.</summary>
    public static string StatusForPayment(AccDocTypeInfo info, decimal total, decimal paid) =>
        paid <= 0m ? info.OpenStatus
        : paid >= total ? "Paid"
        : "PartiallyPaid";

    public static bool IsOverdue(AccDocument doc, DateTime today) =>
        AccDocTypes.Find(doc.DocType) is { IsPayable: true }
        && doc.Status is "Posted" or "Issued" or "PartiallyPaid"
        && doc.DueDate.HasValue
        && doc.DueDate.Value.Date < today.Date
        && doc.Balance > 0m;

    /// <summary>CSS class (company-status) used to colour a status chip.</summary>
    public static string StatusClass(string status) =>
        status switch
        {
            "Draft" => "draft",
            "Sent" or "Quoted" or "Issued" => "info",
            "Accepted" or "Received" or "Confirmed" => "approved",
            "Converted" or "Billed" or "Invoiced" => "completed",
            "Posted" => "pending",
            "PartiallyPaid" => "warn",
            "Paid" => "paid",
            "Rejected" => "rejected",
            "Cancelled" or "Expired" => "cancelled",
            _ => "default",
        };

    public static string StatusLabel(string status) =>
        status switch
        {
            "PartiallyPaid" => "Partially paid",
            _ => status,
        };

    // ------------------------------------------------------------------ line maths
    // quantity x unit price, less discount, plus tax. Every line is rounded to 2 decimals
    // (half away from zero) and the document totals are the sums of those rounded lines.
    public static void CalculateLine(AccDocumentLine line)
    {
        var gross = Round2(line.Quantity * line.UnitPrice);
        var discount = Round2(gross * line.DiscountPercent / 100m);
        var tax = Round2((gross - discount) * line.TaxPercent / 100m);

        line.LineSubtotal = gross;
        line.LineDiscount = discount;
        line.LineTax = tax;
        line.LineTotal = gross - discount + tax;
    }

    public static void CalculateTotals(AccDocument doc)
    {
        foreach (var line in doc.Lines)
            CalculateLine(line);

        doc.Subtotal = doc.Lines.Sum(l => l.LineSubtotal);
        doc.DiscountTotal = doc.Lines.Sum(l => l.LineDiscount);
        doc.TaxTotal = doc.Lines.Sum(l => l.LineTax);
        doc.Total = doc.Subtotal - doc.DiscountTotal + doc.TaxTotal;
    }

    private static decimal Round2(decimal value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

/// <summary>Where each Accounting sidebar slug opens.</summary>
public static class AccountingRoutes
{
    public static bool TryResolve(string? slug, out (string Page, Dictionary<string, string> Query) target)
    {
        target = default;

        if (string.Equals(slug, "acc-suppliers", StringComparison.OrdinalIgnoreCase))
        {
            target = ("/Accounting/Contacts", new() { ["kind"] = "supplier" });
            return true;
        }

        if (string.Equals(slug, "acc-customers", StringComparison.OrdinalIgnoreCase))
        {
            target = ("/Accounting/Contacts", new() { ["kind"] = "customer" });
            return true;
        }

        if (string.Equals(slug, "purchase-rfq", StringComparison.OrdinalIgnoreCase))
        {
            target = ("/Accounting/SupplierQuotations", new());
            return true;
        }

        var type = AccDocTypes.FindBySlug(slug);
        if (type == null)
            return false;

        target = ("/Accounting/Documents", new() { ["type"] = type.Code });
        return true;
    }
}
