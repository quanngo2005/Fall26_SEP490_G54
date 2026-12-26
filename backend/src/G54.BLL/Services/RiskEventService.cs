using System.Globalization;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.RiskEvent;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace G54.BLL.Services;

public sealed class RiskEventService(
    AppDbContext db,
    ILogger<RiskEventService> logger,
    TimeProvider time,
    IOptions<SystemParametersOptions>? parameters = null,
    INotifier? notifier = null) : IRiskEventService
{
    private const int MaxEventTypeLength = 50;
    private const int MaxWorkCodeLength = 50;
    private const int MaxDescriptionLength = 2000;

    private static readonly Action<ILogger, string, Guid, Guid, Guid, Exception?> LogAction =
        LoggerMessage.Define<string, Guid, Guid, Guid>(
            LogLevel.Information,
            new EventId(1, nameof(LogAction)),
            "Risk event audit: Action={Action}, RiskEventId={RiskEventId}, EmployeeId={EmployeeId}, By={ActorId}");

    public async Task<RiskEventDto> CreateAsync(CreateRiskEventRequestDto request, Guid userId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        // The violation and its recording live on the business clock; only the audit stamp keeps the machine time.
        var now = time.GetBusinessNow().ToUniversalTime();
        var (employeeId, eventType, description, severity, occurredAt, workCode) = Validate(request, now);
        var caller = await ResolveCallerAsync(userId, cancellationToken);
        if (employeeId == caller.Id)
        {
            throw new ForbiddenException("Bạn không thể ghi nhận sự kiện rủi ro cho chính mình.");
        }

        var subject = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId, cancellationToken)
            ?? throw new NotFoundException("Nhân viên", employeeId);
        var workId = await ResolveWorkAsync(workCode, cancellationToken);

        // One occurrence is penalised once: a live (not dismissed, not reversed) event of the same type at the same
        // moment for the same employee is a duplicate, e.g. a double click or the same mismatch recorded twice.
        var duplicate = await db.RiskEvents.AsNoTracking().AnyAsync(
            r => r.EmployeeId == employeeId
                && r.EventType == eventType
                && r.OccurredAt == occurredAt
                && r.Status != RiskEventStatus.Dismissed
                && r.ReversedAt == null,
            cancellationToken);
        if (duplicate)
        {
            throw new ConflictException("Sự kiện rủi ro cùng nhân viên, loại và thời điểm đã được ghi nhận.");
        }

        var riskEvent = new RiskEvent
        {
            Id = Guid.NewGuid(),
            EmployeeId = employeeId,
            RecordedBy = caller.Id,
            Code = $"RISK-{now:yyyyMMdd}-{Guid.NewGuid():N}"[..22].ToUpperInvariant(),
            EventType = eventType,
            Description = description,
            Severity = severity,
            Status = RiskEventStatus.Open,
            OccurredAt = occurredAt,
            PenaltyPoints = request.PenaltyPoints,
            WorkId = workId,
            RecordedAt = now,
            UpdatedAt = time.GetUtcNow(),
        };
        db.RiskEvents.Add(riskEvent);
        PerformanceContribution? contribution = null;
        if (request.Record)
        {
            // Recording writes the event and its penalty in one save, so a locked period leaves nothing behind.
            contribution = await ConfirmCoreAsync(riskEvent, caller.Id, cancellationToken);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (PostgresConflict.IsUniqueViolation(ex))
        {
            throw new ConflictException("Không tạo được mã sự kiện rủi ro duy nhất, vui lòng thử lại.");
        }

        LogAction(logger, request.Record ? "RECORD" : "CREATE", riskEvent.Id, riskEvent.EmployeeId, caller.Id, null);
        if (request.Record && notifier is not null)
        {
            var penalty = contribution?.ComponentScore is { } s ? Math.Abs(s) : (decimal?)null;
            await notifier.TryPublishAsync(
                AutomaticNotifications.RiskEventRecorded(riskEvent, subject, caller, penalty),
                cancellationToken);
        }

        return ToDto(riskEvent, contribution?.Id);
    }

    public async Task<RiskEventDto> GetByIdAsync(Guid riskEventId, CancellationToken cancellationToken = default)
    {
        var riskEvent = await db.RiskEvents.AsNoTracking().SingleOrDefaultAsync(r => r.Id == riskEventId, cancellationToken)
            ?? throw new NotFoundException("Sự kiện rủi ro", riskEventId);
        return ToDto(riskEvent, await ContributionIdAsync(riskEventId, cancellationToken));
    }

    public async Task<RiskEventConfirmationDto> ConfirmAsync(Guid riskEventId, Guid userId, CancellationToken cancellationToken = default)
    {
        var caller = await ResolveCallerAsync(userId, cancellationToken);
        var riskEvent = await LoadForActionAsync(riskEventId, caller, cancellationToken);
        if (riskEvent.Status != RiskEventStatus.Open || await db.PerformanceContributions.AnyAsync(c => c.RiskEventId == riskEventId, cancellationToken))
        {
            throw InvalidState();
        }

        var contribution = await ConfirmCoreAsync(riskEvent, caller.Id, cancellationToken);
        var period = contribution.EvaluationPeriodId;
        var evaluationId = contribution.PerformanceEvaluationId;
        await SaveTransitionAsync(cancellationToken);

        LogAction(logger, "CONFIRM", riskEvent.Id, riskEvent.EmployeeId, caller.Id, null);
        if (notifier is not null)
        {
            var subject = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == riskEvent.EmployeeId, cancellationToken);
            if (subject is not null)
            {
                await notifier.TryPublishAsync(
                    AutomaticNotifications.RiskEventRecorded(riskEvent, subject, caller, Math.Abs(contribution.ComponentScore!.Value)),
                    cancellationToken);
            }
        }

        return new RiskEventConfirmationDto(
            riskEvent.Id,
            riskEvent.Code,
            riskEvent.EmployeeId,
            riskEvent.Severity.ToEnumString(),
            riskEvent.Status.ToEnumString(),
            contribution.Id,
            period,
            evaluationId,
            contribution.ComponentScore!.Value,
            riskEvent.UpdatedAt);
    }

    public async Task<RiskEventDto> DismissAsync(Guid riskEventId, Guid userId, CancellationToken cancellationToken = default)
    {
        var caller = await ResolveCallerAsync(userId, cancellationToken);
        var riskEvent = await LoadForActionAsync(riskEventId, caller, cancellationToken);
        if (riskEvent.Status != RiskEventStatus.Open)
        {
            throw InvalidState();
        }

        riskEvent.Status = RiskEventStatus.Dismissed;
        riskEvent.UpdatedAt = time.GetUtcNow();
        await SaveTransitionAsync(cancellationToken);

        LogAction(logger, "DISMISS", riskEvent.Id, riskEvent.EmployeeId, caller.Id, null);
        return ToDto(riskEvent, null);
    }

    public async Task<RiskEventDto> ResolveAsync(Guid riskEventId, Guid userId, CancellationToken cancellationToken = default)
    {
        var caller = await ResolveCallerAsync(userId, cancellationToken);
        var riskEvent = await LoadForActionAsync(riskEventId, caller, cancellationToken);
        if (riskEvent.Status != RiskEventStatus.Confirmed)
        {
            throw InvalidState();
        }

        var now = time.GetUtcNow();
        riskEvent.Status = RiskEventStatus.Resolved;
        riskEvent.ResolvedAt = now;
        riskEvent.UpdatedAt = now;
        await SaveTransitionAsync(cancellationToken);

        LogAction(logger, "RESOLVE", riskEvent.Id, riskEvent.EmployeeId, caller.Id, null);
        return ToDto(riskEvent, await ContributionIdAsync(riskEventId, cancellationToken));
    }

    /// <summary>
    /// Marks the event <c>CONFIRMED</c> and adds its negative contribution (not saved here). The period of the violation date must be
    /// open: a locked or missing period throws <c>RISK_EVENT_PERIOD_UNAVAILABLE</c>. The penalty is fixed here with who, when and
    /// where the figure came from, so a later configuration change never rewrites it (P5Y-03).
    /// </summary>
    private async Task<PerformanceContribution> ConfirmCoreAsync(RiskEvent riskEvent, Guid confirmedBy, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var period = await FindPeriodAsync(db, riskEvent.OccurredAt, time.GetBusinessNow(), cancellationToken);
        var evaluationId = await db.PerformanceEvaluations.AsNoTracking()
            .Where(e => e.EmployeeId == riskEvent.EmployeeId && e.EvaluationPeriodId == period.Id)
            .OrderBy(e => e.Id)
            .Select(e => (Guid?)e.Id)
            .FirstOrDefaultAsync(cancellationToken);

        var (penalty, source) = await ResolvePenaltyAsync(riskEvent, cancellationToken);
        var contribution = new PerformanceContribution
        {
            Id = Guid.NewGuid(),
            RiskEventId = riskEvent.Id,
            EmployeeId = riskEvent.EmployeeId,
            EvaluationPeriodId = period.Id,
            PerformanceEvaluationId = evaluationId,
            ComponentScore = -penalty,
            UpdatedAt = now,
        };
        db.PerformanceContributions.Add(contribution);
        riskEvent.Status = RiskEventStatus.Confirmed;
        riskEvent.ConfirmedAt = time.GetBusinessNow().ToUniversalTime();
        riskEvent.ConfirmedBy = confirmedBy;
        riskEvent.ConfirmedPenalty = penalty;
        riskEvent.PenaltySource = source;
        riskEvent.UpdatedAt = now;
        return contribution;
    }

    /// <summary>
    /// The points entered on the event, else the configured amount of its severity, else the service default. The configured
    /// row is read from the database, not from the cached options, so the amount and the version recorded with it always match.
    /// </summary>
    private async Task<(decimal Penalty, string Source)> ResolvePenaltyAsync(RiskEvent riskEvent, CancellationToken cancellationToken)
    {
        if (riskEvent.PenaltyPoints is { } own)
        {
            return (own, "EVENT");
        }

        var key = riskEvent.Severity switch
        {
            RiskEventSeverity.Low => "riskPenaltyLow",
            RiskEventSeverity.Medium => "riskPenaltyMedium",
            RiskEventSeverity.High => "riskPenaltyHigh",
            _ => "riskPenaltyCritical",
        };
        var row = await db.SystemParameters.AsNoTracking().SingleOrDefaultAsync(p => p.Key == key && !p.IsDeleted, cancellationToken);
        return row is not null && SystemParameterCatalog.Find(key)!.TryValidateStoredText(row.Value, out var text)
            ? (decimal.Parse(text, CultureInfo.InvariantCulture), $"PARAM:{key}@{(row.UpdatedAt ?? row.CreatedAt).ToUniversalTime():yyyy-MM-ddTHH:mm:ss.ffffffZ}")
            : (EvaluationService.MapRiskPenalty(riskEvent.Severity, parameters?.Value), $"DEFAULT:{key}");
    }

    private async Task<Guid> ResolveWorkAsync(string workCode, CancellationToken cancellationToken)
    {
        return await db.Works.AsNoTracking().Where(w => w.Code == workCode).Select(w => (Guid?)w.Id).FirstOrDefaultAsync(cancellationToken)
            ?? throw new ValidationException($"Không tìm thấy công việc có mã '{workCode}'.");
    }

    private static (Guid EmployeeId, string EventType, string Description, RiskEventSeverity Severity, DateTimeOffset OccurredAt, string WorkCode) Validate(
        CreateRiskEventRequestDto request,
        DateTimeOffset now)
    {
        var errors = new List<string>();
        var eventType = request.EventType?.Trim();
        var description = request.Description?.Trim();
        var workCode = request.WorkCode?.Trim();
        if (request.EmployeeId is null || request.EmployeeId == Guid.Empty)
        {
            errors.Add("Nhân viên bị ghi nhận (employeeId) là bắt buộc.");
        }

        if (string.IsNullOrEmpty(workCode) || workCode.Length > MaxWorkCodeLength)
        {
            errors.Add($"Mã công việc (workCode) là bắt buộc, tối đa {MaxWorkCodeLength} ký tự.");
        }

        if (string.IsNullOrEmpty(eventType) || eventType.Length > MaxEventTypeLength)
        {
            errors.Add($"Loại sự kiện (eventType) là bắt buộc, tối đa {MaxEventTypeLength} ký tự.");
        }

        if (string.IsNullOrEmpty(description) || description.Length > MaxDescriptionLength)
        {
            errors.Add($"Mô tả (description) là bắt buộc, tối đa {MaxDescriptionLength} ký tự.");
        }

        if (request.OccurredAt is null)
        {
            errors.Add("Thời điểm xảy ra (occurredAt) là bắt buộc.");
        }
        else if (request.OccurredAt > now)
        {
            errors.Add("Thời điểm xảy ra (occurredAt) không được ở tương lai.");
        }

        if (request.PenaltyPoints is { } points && (points <= 0 || points > 100 || decimal.Round(points, 2) != points))
        {
            errors.Add("Điểm phạt (penaltyPoints) phải lớn hơn 0, tối đa 100 và có tối đa 2 chữ số thập phân.");
        }

        var severity = EnumApiFormat.ParseEnum<RiskEventSeverity>(request.Severity, "severity");
        if (severity is null)
        {
            errors.Add("Mức độ (severity) là bắt buộc: LOW, MEDIUM, HIGH hoặc CRITICAL.");
        }

        if (errors.Count > 0)
        {
            throw new ValidationException(errors);
        }

        // Npgsql only writes timestamptz values with offset 0; the client sends its own offset (the screens send +07:00).
        return (request.EmployeeId!.Value, eventType!, description!, severity!.Value, request.OccurredAt!.Value.ToUniversalTime(), workCode!);
    }

    private async Task<Employee> ResolveCallerAsync(Guid userId, CancellationToken cancellationToken)
    {
        var caller = await db.Employees.AsNoTracking()
            .Include(e => e.Account)
            .FirstOrDefaultAsync(e => e.Id == userId || (e.Account != null && e.Account.Id == userId), cancellationToken);
        if (caller is null || caller.Status != EmployeeStatus.Active || caller.Account is { IsLocked: true })
        {
            throw new UnauthorizedException("Không tìm thấy thông tin nhân viên hợp lệ hoặc tài khoản đã bị khóa.");
        }

        return caller;
    }

    /// <summary>Loads the tracked event for a state change; a reviewer may not act on an event about themselves.</summary>
    private async Task<RiskEvent> LoadForActionAsync(Guid riskEventId, Employee caller, CancellationToken cancellationToken)
    {
        var riskEvent = await db.RiskEvents.SingleOrDefaultAsync(r => r.Id == riskEventId, cancellationToken)
            ?? throw new NotFoundException("Sự kiện rủi ro", riskEventId);
        if (riskEvent.EmployeeId == caller.Id)
        {
            throw new ForbiddenException("Bạn không thể xử lý sự kiện rủi ro của chính mình.");
        }

        return riskEvent;
    }

    /// <summary>Saves a status change; the unique contribution index turns a concurrent duplicate into a conflict.</summary>
    private async Task SaveTransitionAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (PostgresConflict.IsUniqueViolation(ex))
        {
            throw InvalidState();
        }
    }

    private Task<Guid?> ContributionIdAsync(Guid riskEventId, CancellationToken cancellationToken) =>
        db.PerformanceContributions.AsNoTracking()
            .Where(c => c.RiskEventId == riskEventId)
            .Select(c => (Guid?)c.Id)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// The period containing the event date (UTC+7 calendar day); the latest start wins on overlap. An event counts in every period
    /// containing its date (P5Y-04), so one locked or overdue period (month, quarter, year) refuses it even while the day period is open.
    /// </summary>
    internal static async Task<EvaluationPeriod> FindPeriodAsync(AppDbContext db, DateTimeOffset occurredAt, DateTimeOffset businessNow,
        CancellationToken cancellationToken)
    {
        var date = DateOnly.FromDateTime(occurredAt.ToOffset(TimeProviderExtensions.BusinessUtcOffset).DateTime);
        var periods = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => p.StartDate <= date && p.EndDate >= date)
            .OrderByDescending(p => p.StartDate).ThenByDescending(p => p.EndDate).ThenBy(p => p.Id)
            .ToListAsync(cancellationToken);
        // Review 5D-BE-3: a period past its autoLockAt takes no penalty either, even if the lock sweep has not run (N21);
        // the risk contract keeps its own code.
        if (periods.Count == 0
            || await G54.BLL.Common.Validation.PeriodLockGuard.AnyLockedAsync(db, periods, businessNow, cancellationToken))
        {
            throw new ConflictException(
                ErrorCodes.GetDefaultMessage(ErrorCodes.RiskEventPeriodUnavailable),
                ErrorCodes.RiskEventPeriodUnavailable);
        }

        return periods[0];
    }

    private static RiskEventDto ToDto(RiskEvent e, Guid? contributionId) => new(
        e.Id,
        e.Code,
        e.EmployeeId,
        e.RecordedBy,
        e.EventType,
        e.Description,
        e.Severity.ToEnumString(),
        e.Status.ToEnumString(),
        e.OccurredAt,
        e.ResolvedAt,
        e.UpdatedAt,
        contributionId,
        e.ConfirmedAt,
        e.ConfirmedBy,
        e.ConfirmedPenalty,
        e.PenaltySource);

    private static ConflictException InvalidState() =>
        new(ErrorCodes.GetDefaultMessage(ErrorCodes.RiskEventInvalidState), ErrorCodes.RiskEventInvalidState);
}
