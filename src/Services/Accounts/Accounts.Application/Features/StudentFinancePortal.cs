using MediatR;

namespace Coaching.Accounts.Application.Features;

public interface IStudentFinanceStore
{
    Task<FinanceInvoicePageData> ListAsync(Guid studentId, string? status, int page, int pageSize, DateOnly today, CancellationToken ct);
    Task<FinanceInvoiceDetailData?> DetailAsync(Guid studentId, Guid invoiceId, CancellationToken ct);
}

public sealed record ListOwnFeeInvoicesQuery(Guid StudentId, string? Status = null, int Page = 1, int PageSize = 10) : IRequest<InvoicePage>;
public sealed class ListOwnFeeInvoicesHandler(IStudentFinanceStore store, TimeProvider clock)
    : IRequestHandler<ListOwnFeeInvoicesQuery, InvoicePage>
{
    public async Task<InvoicePage> Handle(ListOwnFeeInvoicesQuery query, CancellationToken ct)
    {
        if (query.StudentId == Guid.Empty) throw new FinanceInputException("studentId", "A linked student account is required.");
        if (query.Page is < 1 or > 1_000_000 || query.PageSize is < 1 or > 100)
            throw new FinanceInputException("page", "Use a valid page and a page size between 1 and 100.");
        var status = FinanceInput.Status(query.Status); var today = FinanceReports.Today(clock);
        var data = await store.ListAsync(query.StudentId, status, query.Page, query.PageSize, today, ct);
        if (data.Items.Any(invoice => invoice.StudentId != query.StudentId))
            throw new FinanceNotFoundException("Invoices were not found.");
        return new(data.Items.Select(invoice => FinanceReports.Invoice(invoice, today)).ToArray(), data.TotalCount,
            query.Page, query.PageSize, (int)Math.Ceiling(data.TotalCount / (double)query.PageSize),
            new(data.TotalCount, data.TotalAmount, data.PaidAmount, data.OutstandingAmount, data.OverdueAmount));
    }
}

public sealed record GetOwnFeeInvoiceQuery(Guid StudentId, Guid InvoiceId) : IRequest<InvoiceDetail>;
public sealed class GetOwnFeeInvoiceHandler(IStudentFinanceStore store, TimeProvider clock)
    : IRequestHandler<GetOwnFeeInvoiceQuery, InvoiceDetail>
{
    public async Task<InvoiceDetail> Handle(GetOwnFeeInvoiceQuery query, CancellationToken ct)
    {
        if (query.StudentId == Guid.Empty) throw new FinanceInputException("studentId", "A linked student account is required.");
        FinanceInput.InvoiceId(query.InvoiceId);
        var data = await store.DetailAsync(query.StudentId, query.InvoiceId, ct)
            ?? throw new FinanceNotFoundException("Invoice was not found.");
        // Defence in depth: a store cannot accidentally return another student's invoice.
        if (data.Invoice.StudentId != query.StudentId || data.Invoice.Id != query.InvoiceId
            || data.Payments.Any(payment => payment.InvoiceId != query.InvoiceId))
            throw new FinanceNotFoundException("Invoice was not found.");
        return FinanceReports.Detail(data.Invoice, data.Payments, FinanceReports.Today(clock));
    }
}
