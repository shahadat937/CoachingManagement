using Coaching.Accounts.Domain;
using MediatR;

namespace Coaching.Accounts.Application.Features;

public sealed class FinanceInputException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}
public sealed class FinanceNotFoundException(string message) : Exception(message);
public sealed class FinanceConflictException(string message) : Exception(message);
public sealed class FinanceDependencyException(string message) : Exception(message);

public sealed record InvoiceDto(
    Guid Id, string InvoiceNo, Guid StudentId, string StudentNo, string StudentName,
    int ClassLevel, Guid? BatchId, string? BatchName, string Title, decimal Amount,
    decimal PaidAmount, decimal Balance, DateOnly DueDate, string Status,
    DateTimeOffset CreatedAt, bool IsCancelled, string? CancelReason);
public sealed record PaymentDto(
    Guid Id, Guid RequestId, string ReceiptNo, decimal Amount, DateOnly PaidOn,
    string Method, string? Reference, string? Notes, DateTimeOffset CreatedAt);
public sealed record InvoiceDetail(InvoiceDto Invoice, IReadOnlyList<PaymentDto> Payments);
public sealed record InvoiceSummary(
    int InvoiceCount, decimal TotalAmount, decimal PaidAmount, decimal OutstandingAmount, decimal OverdueAmount);
public sealed record InvoicePage(
    IReadOnlyList<InvoiceDto> Items, int TotalCount, int Page, int PageSize, int TotalPages, InvoiceSummary Summary);

public sealed record ListFeeInvoicesQuery(string? Search = null, string? Status = null, int Page = 1, int PageSize = 10)
    : IRequest<InvoicePage>;
public sealed class ListFeeInvoicesHandler(IFinanceStore store, TimeProvider clock)
    : IRequestHandler<ListFeeInvoicesQuery, InvoicePage>
{
    public async Task<InvoicePage> Handle(ListFeeInvoicesQuery query, CancellationToken ct)
    {
        if (query.Page < 1 || query.Page > 1_000_000)
            throw new FinanceInputException("page", "Page must be between 1 and 1000000.");
        if (query.PageSize is < 1 or > 100)
            throw new FinanceInputException("pageSize", "Page size must be between 1 and 100.");
        var search = FinanceInput.OptionalText(query.Search, 100, "search");
        var status = FinanceInput.Status(query.Status);
        var today = FinanceReports.Today(clock);
        var page = await store.ListAsync(new(search, status, query.Page, query.PageSize), today, ct);
        return new(page.Items.Select(invoice => FinanceReports.Invoice(invoice, today)).ToArray(),
            page.TotalCount, query.Page, query.PageSize, (int)Math.Ceiling(page.TotalCount / (double)query.PageSize),
            new(page.TotalCount, page.TotalAmount, page.PaidAmount, page.OutstandingAmount, page.OverdueAmount));
    }
}

public sealed record SearchFinanceStudentsQuery(string? Search) : IRequest<IReadOnlyList<FinanceStudent>>;
public sealed class SearchFinanceStudentsHandler(IFinanceStudentDirectory directory)
    : IRequestHandler<SearchFinanceStudentsQuery, IReadOnlyList<FinanceStudent>>
{
    public async Task<IReadOnlyList<FinanceStudent>> Handle(SearchFinanceStudentsQuery query, CancellationToken ct)
    {
        var search = FinanceInput.RequiredText(query.Search, 2, 100, "search");
        var students = await directory.SearchAsync(search, ct);
        if (students is null || students.Any(student => !FinanceInput.ValidStudent(student)))
            throw new FinanceDependencyException("Student details could not be verified. Try searching again.");
        return students.DistinctBy(student => student.Id).Take(20).ToArray();
    }
}

public sealed record CreateFeeInvoiceCommand(Guid StudentId, string? Title, decimal Amount, DateOnly DueDate)
    : IRequest<InvoiceDetail>;
public sealed class CreateFeeInvoiceHandler(IFinanceStore store, IFinanceStudentDirectory directory, TimeProvider clock)
    : IRequestHandler<CreateFeeInvoiceCommand, InvoiceDetail>
{
    public async Task<InvoiceDetail> Handle(CreateFeeInvoiceCommand command, CancellationToken ct)
    {
        if (command.StudentId == Guid.Empty)
            throw new FinanceInputException("studentId", "Select a student.");
        var title = FinanceInput.RequiredText(command.Title, 2, 200, "title");
        FinanceInput.Money(command.Amount, "amount");
        FinanceInput.Date(command.DueDate, "dueDate");
        var student = await directory.GetAsync(command.StudentId, ct)
            ?? throw new FinanceInputException("studentId", "Select an existing active student.");
        if (student.Id != command.StudentId || !FinanceInput.ValidStudent(student))
            throw new FinanceDependencyException("Student details could not be verified. Try searching again.");
        var invoice = new FeeInvoice
        {
            StudentId = student.Id, StudentNo = student.StudentNo, StudentName = student.FullName,
            ClassLevel = student.ClassLevel, BatchId = student.BatchId, BatchName = student.BatchName,
            Title = title, Amount = command.Amount, DueDate = command.DueDate,
        };
        invoice.InvoiceNo = $"INV-{FinanceReports.Today(clock):yyyyMMdd}-{invoice.Id:N}";
        await store.AddInvoiceAsync(invoice, ct);
        await store.SaveChangesAsync(ct);
        return FinanceReports.Detail(invoice, [], FinanceReports.Today(clock));
    }
}

public sealed record GetFeeInvoiceQuery(Guid InvoiceId) : IRequest<InvoiceDetail>;
public sealed class GetFeeInvoiceHandler(IFinanceStore store, TimeProvider clock)
    : IRequestHandler<GetFeeInvoiceQuery, InvoiceDetail>
{
    public async Task<InvoiceDetail> Handle(GetFeeInvoiceQuery query, CancellationToken ct)
    {
        FinanceInput.InvoiceId(query.InvoiceId);
        var detail = await store.ReadDetailAsync(query.InvoiceId, ct)
            ?? throw new FinanceNotFoundException("Invoice was not found.");
        return FinanceReports.Detail(detail.Invoice, detail.Payments, FinanceReports.Today(clock));
    }
}

public sealed record RecordFeePaymentCommand(
    Guid InvoiceId, Guid RequestId, decimal Amount, DateOnly PaidOn,
    string? Method, string? Reference = null, string? Notes = null) : IRequest<InvoiceDetail>;
public sealed class RecordFeePaymentHandler(IFinanceStore store, TimeProvider clock)
    : IRequestHandler<RecordFeePaymentCommand, InvoiceDetail>
{
    public async Task<InvoiceDetail> Handle(RecordFeePaymentCommand command, CancellationToken ct)
    {
        FinanceInput.InvoiceId(command.InvoiceId);
        if (command.RequestId == Guid.Empty)
            throw new FinanceInputException("requestId", "A payment request ID is required.");
        FinanceInput.Money(command.Amount, "amount");
        FinanceInput.Date(command.PaidOn, "paidOn");
        if (command.PaidOn > FinanceReports.Today(clock))
            throw new FinanceInputException("paidOn", "Payment date cannot be in the future.");
        var method = FinanceInput.Method(command.Method);
        var reference = FinanceInput.OptionalText(command.Reference, 100, "reference");
        var notes = FinanceInput.OptionalText(command.Notes, 500, "notes");
        var existing = await store.PaymentByRequestIdAsync(command.RequestId, ct);
        if (existing is not null) return await ReplayAsync(existing, command, method, reference, notes, ct);

        var invoice = await store.GetForUpdateAsync(command.InvoiceId, ct)
            ?? throw new FinanceNotFoundException("Invoice was not found.");
        // A matching request can commit between the first lookup and the
        // invoice read. Resolve it before rejecting a now-paid balance.
        existing = await store.PaymentByRequestIdAsync(command.RequestId, ct);
        if (existing is not null) return await ReplayAsync(existing, command, method, reference, notes, ct);
        if (invoice.IsCancelled)
            throw new FinanceConflictException("Cancelled invoices cannot receive payments.");
        if (command.Amount > invoice.Amount - invoice.PaidAmount)
            throw new FinanceConflictException("Payment exceeds this invoice's outstanding balance. Reload and check the balance.");
        var payment = new FeePayment
        {
            InvoiceId = invoice.Id, RequestId = command.RequestId, Amount = command.Amount,
            PaidOn = command.PaidOn, Method = method, Reference = reference, Notes = notes,
        };
        payment.ReceiptNo = $"RCPT-{FinanceReports.Today(clock):yyyyMMdd}-{payment.Id:N}";
        await store.AddPaymentAsync(payment, ct);
        invoice.PaidAmount += payment.Amount;
        invoice.Revision++;
        try { await store.SaveChangesAsync(ct); }
        catch (FinanceConflictException)
        {
            // A concurrent retry may already have committed this very request.
            store.ClearChanges();
            var concurrent = await store.PaymentByRequestIdAsync(command.RequestId, ct);
            if (concurrent is null) throw;
            return await ReplayAsync(concurrent, command, method, reference, notes, ct);
        }
        var savedDetail = await store.ReadDetailAsync(invoice.Id, ct)
            ?? throw new FinanceNotFoundException("Invoice was not found.");
        return FinanceReports.Detail(savedDetail.Invoice, savedDetail.Payments, FinanceReports.Today(clock));
    }

    private async Task<InvoiceDetail> ReplayAsync(FeePayment existing, RecordFeePaymentCommand command,
        string method, string? reference, string? notes, CancellationToken ct)
    {
        if (existing.InvoiceId != command.InvoiceId || existing.Amount != command.Amount || existing.PaidOn != command.PaidOn
            || existing.Method != method || existing.Reference != reference || existing.Notes != notes)
            throw new FinanceConflictException("This payment request ID was already used for a different payment.");
        var detail = await store.ReadDetailAsync(command.InvoiceId, ct)
            ?? throw new FinanceNotFoundException("Invoice was not found.");
        return FinanceReports.Detail(detail.Invoice, detail.Payments, FinanceReports.Today(clock));
    }
}

public sealed record CancelFeeInvoiceCommand(Guid InvoiceId, string? Reason) : IRequest<InvoiceDetail>;
public sealed class CancelFeeInvoiceHandler(IFinanceStore store, TimeProvider clock)
    : IRequestHandler<CancelFeeInvoiceCommand, InvoiceDetail>
{
    public async Task<InvoiceDetail> Handle(CancelFeeInvoiceCommand command, CancellationToken ct)
    {
        FinanceInput.InvoiceId(command.InvoiceId);
        var reason = FinanceInput.RequiredText(command.Reason, 2, 500, "reason");
        var invoice = await store.GetForUpdateAsync(command.InvoiceId, ct)
            ?? throw new FinanceNotFoundException("Invoice was not found.");
        if (invoice.PaidAmount > 0)
            throw new FinanceConflictException("An invoice with payments cannot be cancelled.");
        if (!invoice.IsCancelled)
        {
            invoice.IsCancelled = true;
            invoice.CancelReason = reason;
            invoice.CancelledAt = clock.GetUtcNow();
            invoice.Revision++;
            await store.SaveChangesAsync(ct);
        }
        var detail = await store.ReadDetailAsync(invoice.Id, ct)
            ?? throw new FinanceNotFoundException("Invoice was not found.");
        return FinanceReports.Detail(detail.Invoice, detail.Payments, FinanceReports.Today(clock));
    }
}

public static class FinanceReports
{
    private static readonly TimeZoneInfo BusinessZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Dhaka");
    public static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), BusinessZone).DateTime);
    public static string Status(FeeInvoice invoice, DateOnly today) => invoice.IsCancelled ? "Cancelled"
        : invoice.PaidAmount >= invoice.Amount ? "Paid"
        : invoice.DueDate < today ? "Overdue"
        : invoice.PaidAmount > 0 ? "Partial" : "Unpaid";
    public static InvoiceDto Invoice(FeeInvoice invoice, DateOnly today) => new(
        invoice.Id, string.IsNullOrWhiteSpace(invoice.InvoiceNo) ? $"INV-{invoice.Id:N}" : invoice.InvoiceNo,
        invoice.StudentId, string.IsNullOrWhiteSpace(invoice.StudentNo) ? invoice.StudentId.ToString() : invoice.StudentNo,
        string.IsNullOrWhiteSpace(invoice.StudentName) ? "Student" : invoice.StudentName,
        invoice.ClassLevel, invoice.BatchId, invoice.BatchName,
        string.IsNullOrWhiteSpace(invoice.Title) ? "Fee invoice" : invoice.Title,
        invoice.Amount, invoice.PaidAmount, invoice.IsCancelled ? 0 : Math.Max(0, invoice.Amount - invoice.PaidAmount),
        invoice.DueDate, Status(invoice, today), invoice.CreatedAt, invoice.IsCancelled, invoice.CancelReason);
    public static InvoiceDetail Detail(FeeInvoice invoice, IReadOnlyList<FeePayment> payments, DateOnly today) => new(
        Invoice(invoice, today), payments.OrderByDescending(payment => payment.PaidOn)
            .ThenByDescending(payment => payment.CreatedAt).ThenBy(payment => payment.Id)
            .Select(payment => new PaymentDto(payment.Id, payment.RequestId, payment.ReceiptNo,
                payment.Amount, payment.PaidOn, payment.Method, payment.Reference, payment.Notes, payment.CreatedAt)).ToArray());
}

internal static class FinanceInput
{
    public static void InvoiceId(Guid id)
    {
        if (id == Guid.Empty) throw new FinanceInputException("invoiceId", "Select an invoice.");
    }
    public static string RequiredText(string? value, int minimum, int maximum, string field)
    {
        var result = OptionalText(value, maximum, field);
        if (result is null || result.Length < minimum)
            throw new FinanceInputException(field, $"{field} must contain between {minimum} and {maximum} characters.");
        return result;
    }
    public static string? OptionalText(string? value, int maximum, string field)
    {
        var result = string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (result.Length > maximum)
            throw new FinanceInputException(field, $"{field} must contain at most {maximum} characters.");
        return result.Length == 0 ? null : result;
    }
    public static void Money(decimal value, string field)
    {
        if (value <= 0 || value > 10_000_000 || decimal.Round(value, 2) != value)
            throw new FinanceInputException(field, "Amount must be greater than zero and at most 10000000, with at most two decimal places.");
    }
    public static void Date(DateOnly date, string field)
    {
        if (date.Year is < 2000 or > 2100)
            throw new FinanceInputException(field, "Date must be between 2000 and 2100.");
    }
    public static bool ValidStudent(FinanceStudent? student) => student is not null && student.Id != Guid.Empty
        && !string.IsNullOrWhiteSpace(student.StudentNo) && student.StudentNo.Length <= 64
        && !string.IsNullOrWhiteSpace(student.FullName) && student.FullName.Length <= 256
        && student.ClassLevel > 0 && student.BatchId != Guid.Empty && (student.BatchName?.Length ?? 0) <= 100;
    public static string? Status(string? input)
    {
        var value = OptionalText(input, 20, "status");
        if (value is null || value.Equals("All", StringComparison.OrdinalIgnoreCase)) return null;
        return new[] { "Unpaid", "Partial", "Paid", "Overdue", "Cancelled" }
            .FirstOrDefault(status => status.Equals(value, StringComparison.OrdinalIgnoreCase))
            ?? throw new FinanceInputException("status", "Select a valid invoice status.");
    }
    public static string Method(string? input) => new[] { "Cash", "bKash", "Nagad", "Bank" }
        .FirstOrDefault(method => method.Equals(input?.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw new FinanceInputException("method", "Select Cash, bKash, Nagad, or Bank.");
}
