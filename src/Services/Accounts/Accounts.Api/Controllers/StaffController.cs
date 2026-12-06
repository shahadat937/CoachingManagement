using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Application;
using Coaching.BuildingBlocks.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coaching.Accounts.Api.Controllers;

[ApiController]
[Route("api/staff")]
[Authorize]
public sealed class StaffController(ISender sender) : ControllerBase
{
    [HttpGet("teaching-options")]
    [RequirePermission("employees", "view")]
    public Task<IActionResult> TeachingOptions(CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new GetTeachingOptionsQuery(), ct)));

    [HttpGet("{id:guid}/teaching-assignments")]
    [RequirePermission("employees", "view")]
    public Task<IActionResult> TeachingAssignments(Guid id, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new GetTeacherAssignmentsQuery(id), ct)));

    [HttpPut("{id:guid}/teaching-assignments")]
    [RequirePermission("employees", "edit")]
    public Task<IActionResult> SaveTeachingAssignments(Guid id, SaveTeacherAssignmentsRequest request, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new SaveTeacherAssignmentsCommand(id, request.Revision, request.Assignments), ct)));

    [HttpGet]
    [RequireAnyPermission("employees.view", "payroll.view")]
    public Task<IActionResult> List([FromQuery] string? search, [FromQuery] string? staffType,
        [FromQuery] string? employmentType, [FromQuery] string? paymentType, [FromQuery] bool isActive = true,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) => Execute(async () =>
            Ok(FilterStaff(await sender.Send(new ListStaffQuery(search, staffType, employmentType, paymentType, isActive, page, pageSize), ct))));

    [HttpPost]
    [RequirePermission("employees", "create")]
    public Task<IActionResult> Create(StaffProfileRequest request, CancellationToken ct) => Execute(async () =>
    {
        var staff = await sender.Send(new CreateStaffCommand(request.Profile()), ct);
        return Created($"/api/staff/{staff.Id}", staff);
    });

    [HttpPut("{id:guid}")]
    [RequirePermission("employees", "edit")]
    public Task<IActionResult> Update(Guid id, UpdateStaffRequest request, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new UpdateStaffCommand(id, request.Revision, request.Profile()), ct)));

    [HttpGet("{id:guid}")]
    [RequireAnyPermission("employees.view", "payroll.view")]
    public Task<IActionResult> Detail(Guid id, [FromQuery] int? year, CancellationToken ct) => Execute(async () =>
    {
        var detail = await sender.Send(new GetStaffDetailQuery(id, year), ct);
        return Ok(detail with
        {
            Staff = FilterStaff(detail.Staff),
            Payrolls = User.HasPermission("payroll", "view") ? detail.Payrolls : [],
        });
    });

    [HttpPost("{id:guid}/activate")]
    [RequirePermission("employees", "status")]
    public Task<IActionResult> Activate(Guid id, StaffRevisionRequest request, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new SetStaffActiveCommand(id, request.Revision, true), ct)));

    [HttpPost("{id:guid}/deactivate")]
    [RequirePermission("employees", "status")]
    public Task<IActionResult> Deactivate(Guid id, StaffRevisionRequest request, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new SetStaffActiveCommand(id, request.Revision, false), ct)));

    [HttpPost("{id:guid}/payrolls")]
    [RequirePermission("payroll", "create")]
    public Task<IActionResult> Prepare(Guid id, PrepareStaffPayrollRequest request, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new PrepareStaffPayrollCommand(id, request.RequestId, request.Month, request.Units), ct)));

    [HttpGet("{id:guid}/payroll-preview")]
    [RequirePermission("payroll", "view")]
    public Task<IActionResult> PayrollPreview(Guid id, [FromQuery] string? month, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new GetTeacherPayrollPreviewQuery(id, month), ct)));

    [HttpGet("payrolls/{id:guid}")]
    [RequirePermission("payroll", "view")]
    public Task<IActionResult> Payroll(Guid id, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new GetStaffPayrollQuery(id), ct)));

    [HttpPut("payrolls/{id:guid}")]
    [RequirePermission("payroll", "edit")]
    public Task<IActionResult> CorrectPayroll(Guid id, UpdateStaffPayrollRequest request, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new UpdateStaffPayrollCommand(id, request.Revision, request.Rate, request.Units, request.Reason), ct)));

    [HttpPost("payrolls/{id:guid}/payments")]
    [RequirePermission("payroll", "create")]
    public Task<IActionResult> RecordPayment(Guid id, RecordStaffPayrollPaymentRequest request, CancellationToken ct) => Execute(async () =>
        Ok(await sender.Send(new RecordStaffPayrollPaymentCommand(id, request.RequestId, request.Amount,
            request.PaidOn, request.Method, request.Reference, request.Notes), ct)));

    private StaffPage FilterStaff(StaffPage page) => page with { Items = page.Items.Select(FilterStaff).ToArray() };
    private StaffDto FilterStaff(StaffDto staff) => User.HasPermission("employees", "view")
        ? staff : staff with { Phone = null, Designation = null };

    private async Task<IActionResult> Execute(Func<Task<IActionResult>> action)
    {
        try { return await action(); }
        catch (FinanceInputException exception)
        {
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { [exception.Field] = [exception.Message] }));
        }
        catch (FinanceNotFoundException exception) { return Problem(exception.Message, statusCode: 404, title: "Record was not found"); }
        catch (FinanceConflictException exception) { return Problem(exception.Message, statusCode: 409, title: "Staff or payroll cannot be changed"); }
        catch (FinanceDependencyException exception) { return Problem(exception.Message, statusCode: 503, title: "Academic setup is unavailable"); }
    }
}

public sealed record StaffProfileRequest(string? StaffNo, string? FullName, string? StaffType,
    string? EmploymentType, string? PaymentType, decimal Rate, string? Phone, string? Designation, DateOnly JoinedOn)
{
    public StaffProfileInput Profile() => new(StaffNo, FullName, StaffType, EmploymentType, PaymentType, Rate, Phone, Designation, JoinedOn);
}
public sealed record UpdateStaffRequest(string? StaffNo, string? FullName, string? StaffType,
    string? EmploymentType, string? PaymentType, decimal Rate, string? Phone, string? Designation, DateOnly JoinedOn, int Revision)
{
    public StaffProfileInput Profile() => new(StaffNo, FullName, StaffType, EmploymentType, PaymentType, Rate, Phone, Designation, JoinedOn);
}
public sealed record StaffRevisionRequest(int Revision);
public sealed record SaveTeacherAssignmentsRequest(int Revision, IReadOnlyList<TeacherAssignmentInput>? Assignments);
public sealed record PrepareStaffPayrollRequest(Guid RequestId, string? Month, int Units);
public sealed record UpdateStaffPayrollRequest(int Revision, decimal Rate, int Units, string? Reason);
public sealed record RecordStaffPayrollPaymentRequest(Guid RequestId, decimal Amount, DateOnly PaidOn,
    string? Method, string? Reference = null, string? Notes = null);
