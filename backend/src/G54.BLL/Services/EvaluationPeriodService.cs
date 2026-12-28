using System.Text.Json;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Models;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.EvaluationPeriod;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed class EvaluationPeriodService(AppDbContext db, TimeProvider time) : IEvaluationPeriodService
{
    private const int MaxCodeLength = 50;
    private const int MaxNameLength = 150;

    /// <summary>
    /// The type a period must sit directly under (mirrors <c>validate_evaluation_period</c>); YEAR has no parent.
    /// HALF_YEAR is no longer used (YEAR -> QUARTER -> MONTH -> DAY).
    /// </summary>
    private static readonly Dictionary<PeriodType, PeriodType> ParentTypes = new()
    {
        [PeriodType.Quarter] = PeriodType.Year,
        [PeriodType.Month] = PeriodType.Quarter,
        [PeriodType.Day] = PeriodType.Month,
    };

    public async Task<PagedResult<EvaluationPeriodItemDto>> GetPeriodsAsync(
        EvaluationPeriodFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var page = Math.Max(filter.Page, 1);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);

        var periodType = EnumApiFormat.ParseEnum<PeriodType>(filter.PeriodType, "periodType");
        var status = EnumApiFormat.ParseEnum<PeriodStatus>(filter.Status, "status");

        if (filter.Year is < 1900 or > 2100)
        {
            throw new ValidationException("Năm tìm kiếm không hợp lệ (hỗ trợ từ 1900 đến 2100).");
        }

        var query = db.EvaluationPeriods
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            var keyword = filter.Keyword.Trim();
            query = query.Where(p =>
                p.Code.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || p.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        if (periodType.HasValue)
        {
            var typeVal = periodType.Value;
            query = query.Where(p => p.PeriodType == typeVal);
        }

        if (status.HasValue)
        {
            var statusVal = status.Value;
            query = query.Where(p => p.Status == statusVal);
        }

        if (filter.ParentPeriodId.HasValue)
        {
            var parentId = filter.ParentPeriodId.Value;
            query = query.Where(p => p.ParentPeriodId == parentId);
        }

        if (filter.Year.HasValue)
        {
            var year = filter.Year.Value;
            query = query.Where(p => p.StartDate.Year == year || p.EndDate.Year == year);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var rows = await query
            .OrderByDescending(p => p.StartDate)
            .ThenBy(p => p.Code)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new
            {
                p.Id,
                p.Code,
                p.Name,
                p.PeriodType,
                p.ParentPeriodId,
                ParentPeriodCode = p.ParentPeriod != null ? p.ParentPeriod.Code : null,
                ParentPeriodName = p.ParentPeriod != null ? p.ParentPeriod.Name : null,
                p.StartDate,
                p.EndDate,
                p.Status,
                p.UpdatedAt,
            })
            .ToListAsync(cancellationToken);

        var items = rows.Select(p => new EvaluationPeriodItemDto(
            p.Id,
            p.Code,
            p.Name,
            p.PeriodType.ToEnumString(),
            p.ParentPeriodId,
            p.ParentPeriodCode,
            p.ParentPeriodName,
            p.StartDate,
            p.EndDate,
            p.Status.ToEnumString(),
            p.UpdatedAt)).ToList();

        return new PagedResult<EvaluationPeriodItemDto>(items, totalCount, page, pageSize);
    }

    public async Task<EvaluationPeriodItemDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var period = await db.EvaluationPeriods
            .AsNoTracking()
            .Include(p => p.ParentPeriod)
            .SingleOrDefaultAsync(p => p.Id == id, cancellationToken);

        if (period is null)
        {
            return null;
        }

        return new EvaluationPeriodItemDto(
            period.Id,
            period.Code,
            period.Name,
            period.PeriodType.ToEnumString(),
            period.ParentPeriodId,
            period.ParentPeriod?.Code,
            period.ParentPeriod?.Name,
            period.StartDate,
            period.EndDate,
            period.Status.ToEnumString(),
            period.UpdatedAt);
    }

    public async Task<EvaluationPeriodStatusDto> CreateAsync(CreateEvaluationPeriodRequestDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (code, name, type, start, end) = Validate(request);

        var parent = request.ParentPeriodId is { } parentId
            ? await db.EvaluationPeriods.AsNoTracking().SingleOrDefaultAsync(p => p.Id == parentId, cancellationToken)
                ?? throw new NotFoundException("Kỳ đánh giá cha", parentId)
            : null;
        ValidateHierarchy(type, parent, start, end);

        var period = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = name,
            PeriodType = type,
            ParentPeriodId = request.ParentPeriodId,
            StartDate = start,
            EndDate = end,
            Status = PeriodStatus.Open,
            UpdatedAt = time.GetUtcNow(),
        };
        db.EvaluationPeriods.Add(period);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (PostgresConflict.IsUniqueViolation(ex))
        {
            throw new ConflictException($"Mã kỳ đánh giá '{code}' đã tồn tại.");
        }

        return new EvaluationPeriodStatusDto(
            period.Id, period.Code, period.Name, type.ToEnumString(), period.ParentPeriodId, start, end, period.Status.ToEnumString());
    }

    public async Task<CreateYearPeriodsResultDto> CreateYearAsync(CreateYearPeriodsRequestDto request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Year is not { } year || year < 2000 || year > 2100)
        {
            throw new ValidationException("Năm (year) là bắt buộc, trong khoảng 2000 - 2100.");
        }

        var yearCode = $"{year}";
        if (await db.EvaluationPeriods.AnyAsync(p => p.Code == yearCode, cancellationToken))
        {
            throw new ConflictException($"Kỳ năm {year} đã tồn tại.");
        }

        var now = time.GetUtcNow();
        EvaluationPeriod Make(string code, string name, PeriodType type, Guid? parentId, DateOnly start, DateOnly end) => new()
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = name,
            PeriodType = type,
            ParentPeriodId = parentId,
            StartDate = start,
            EndDate = end,
            Status = PeriodStatus.Open,
            UpdatedAt = now,
        };

        var yearPeriod = Make(yearCode, $"Năm {year}", PeriodType.Year, null, new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        var quarters = Enumerable.Range(1, 4).Select(q => Make(
            $"{year}-Q{q}",
            $"Quý {q}/{year}",
            PeriodType.Quarter,
            yearPeriod.Id,
            new DateOnly(year, ((q - 1) * 3) + 1, 1),
            new DateOnly(year, q * 3, 1).AddMonths(1).AddDays(-1))).ToList();
        var months = Enumerable.Range(1, 12).Select(m => Make(
            $"{year}-{m:00}",
            $"Tháng {m}/{year}",
            PeriodType.Month,
            quarters[(m - 1) / 3].Id,
            new DateOnly(year, m, 1),
            new DateOnly(year, m, 1).AddMonths(1).AddDays(-1))).ToList();

        db.EvaluationPeriods.Add(yearPeriod);
        db.EvaluationPeriods.AddRange(quarters);
        db.EvaluationPeriods.AddRange(months);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (PostgresConflict.IsUniqueViolation(ex))
        {
            throw new ConflictException($"Kỳ năm {year} đã tồn tại.");
        }

        return new CreateYearPeriodsResultDto(yearPeriod.Id, year, 1 + quarters.Count + months.Count);
    }

    public async Task<ClosePeriodResultDto> CloseAsync(Guid periodId, CancellationToken cancellationToken = default)
    {
        // Suspicion 7: hold the period row and read its status again, so a period the system just locked is never
        // written back to IN_REVIEW.
        await using var transaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        if (transaction is not null)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM evaluation_period WHERE id = {periodId} FOR UPDATE", cancellationToken);
        }

        var period = await db.EvaluationPeriods.SingleOrDefaultAsync(p => p.Id == periodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", periodId);
        if (period.Status != PeriodStatus.Open)
        {
            throw new ConflictException(
                ErrorCodes.GetDefaultMessage(ErrorCodes.EvaluationPeriodInvalidState),
                ErrorCodes.EvaluationPeriodInvalidState);
        }

        var inPeriod = ResultSubmissionPeriodScope.InPeriod(periodId, period.StartDate, period.EndDate);
        var pendingResults = await db.ResultSubmissions
            .Where(r => r.Status == SubmissionStatus.Submitted || r.Status == SubmissionStatus.UnderReview)
            .Where(inPeriod)
            .CountAsync(cancellationToken);
        var openDisputes = await db.Appeals.CountAsync(
            a => (a.Status == AppealStatus.Open
                    || a.Status == AppealStatus.UnderReview
                    || a.Status == AppealStatus.ForwardedToBm
                    || a.Status == AppealStatus.ForwardedToQa)
                && a.PerformanceEvaluation.EvaluationPeriodId == periodId,
            cancellationToken);

        period.Status = PeriodStatus.InReview;
        period.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return new ClosePeriodResultDto(period.Id, period.Status.ToEnumString(), pendingResults, openDisputes);
    }

    public async Task<PeriodFocusKpisDto> GetFocusKpisAsync(Guid periodId, CancellationToken cancellationToken = default)
    {
        var period = await db.EvaluationPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", periodId);

        var focusKpis = await ResolveFocusKpiSummariesAsync(db, period.FocusKpiIds, cancellationToken);
        return new PeriodFocusKpisDto(period.Id, focusKpis);
    }

    public async Task<PeriodFocusKpisDto> UpdateFocusKpisAsync(
        Guid periodId,
        UpdatePeriodFocusKpisRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var period = await db.EvaluationPeriods
            .FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken)
            ?? throw new NotFoundException("Kỳ đánh giá", periodId);

        if (period.Status is PeriodStatus.Locked or PeriodStatus.Closed)
        {
            throw new BusinessRuleException(
                ErrorCodes.PeriodLocked,
                "Kỳ đánh giá đã khóa hoặc đóng, không thể thay đổi KPI trọng tâm.",
                409);
        }

        var distinctIds = (request.KpiIds ?? [])
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

        if (distinctIds.Count > 5)
        {
            throw new ValidationException("Chỉ được chọn tối đa 5 KPI trọng tâm cho mỗi kỳ đánh giá.");
        }

        if (distinctIds.Count > 0)
        {
            var validKpis = await db.KpiDefinitions
                .AsNoTracking()
                .Where(k => distinctIds.Contains(k.Id) && k.Status == KpiStatus.Active)
                .Select(k => k.Id)
                .ToListAsync(cancellationToken);

            var missingOrInactive = distinctIds.Except(validKpis).ToList();
            if (missingOrInactive.Count > 0)
            {
                throw new ValidationException("Một hoặc nhiều KPI được chọn không tồn tại hoặc chưa ở trạng thái hoạt động (Active).");
            }
        }

        period.FocusKpiIds = distinctIds.Count > 0 ? JsonSerializer.Serialize(distinctIds) : null;
        period.UpdatedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);

        var focusKpis = await ResolveFocusKpiSummariesAsync(db, period.FocusKpiIds, cancellationToken);
        return new PeriodFocusKpisDto(period.Id, focusKpis);
    }

    internal static IReadOnlyList<Guid> ParseFocusKpiIds(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<List<Guid>>(json);
            return parsed?.Where(id => id != Guid.Empty).Distinct().ToList() ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    internal static async Task<IReadOnlyList<FocusKpiSummaryDto>> ResolveFocusKpiSummariesAsync(
        AppDbContext db,
        string? focusKpiIdsJson,
        CancellationToken cancellationToken)
    {
        var ids = ParseFocusKpiIds(focusKpiIdsJson);
        if (ids.Count == 0)
        {
            return [];
        }

        var kpis = await db.KpiDefinitions
            .AsNoTracking()
            .Where(k => ids.Contains(k.Id))
            .Select(k => new FocusKpiSummaryDto(k.Id, k.Code, k.Name, k.Unit))
            .ToDictionaryAsync(k => k.Id, cancellationToken);

        return ids
            .Where(kpis.ContainsKey)
            .Select(id => kpis[id])
            .ToList();
    }

    private static void ValidateHierarchy(PeriodType type, EvaluationPeriod? parent, DateOnly start, DateOnly end)
    {
        var error = (type, parent) switch
        {
            (PeriodType.HalfYear, _) => "Kỳ HALF_YEAR không còn được dùng; quý nằm trực tiếp dưới năm.",
            (PeriodType.Year, not null) => "Kỳ YEAR không được có kỳ cha.",
            (PeriodType.Year, null) => null,
            (_, null) => "Kỳ không phải YEAR phải có kỳ cha (parentPeriodId).",
            _ when ParentTypes.TryGetValue(type, out var expected) && parent.PeriodType != expected =>
                $"Kỳ {type.ToEnumString()} phải nằm trực tiếp dưới kỳ {expected.ToEnumString()}.",
            _ when start < parent.StartDate || end > parent.EndDate => "Ngày của kỳ phải nằm trong khoảng ngày của kỳ cha.",
            _ => null,
        };
        if (error is not null)
        {
            throw new ValidationException(error);
        }
    }

    private static (string Code, string Name, PeriodType Type, DateOnly Start, DateOnly End) Validate(CreateEvaluationPeriodRequestDto request)
    {
        var errors = new List<string>();
        var code = request.Code?.Trim();
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(code) || code.Length > MaxCodeLength)
        {
            errors.Add($"Mã kỳ (code) là bắt buộc, tối đa {MaxCodeLength} ký tự.");
        }

        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength)
        {
            errors.Add($"Tên kỳ (name) là bắt buộc, tối đa {MaxNameLength} ký tự.");
        }

        var type = EnumApiFormat.ParseEnum<PeriodType>(request.PeriodType, "periodType");
        if (type is null)
        {
            errors.Add("Loại kỳ (periodType) là bắt buộc: YEAR, QUARTER, MONTH, WEEK hoặc DAY.");
        }

        if (request.StartDate is null || request.EndDate is null)
        {
            errors.Add("Ngày bắt đầu (startDate) và ngày kết thúc (endDate) là bắt buộc.");
        }
        else if (request.EndDate < request.StartDate)
        {
            errors.Add("Ngày kết thúc (endDate) phải không sớm hơn ngày bắt đầu (startDate).");
        }

        if (errors.Count > 0)
        {
            throw new ValidationException(errors);
        }

        return (code!, name!, type!.Value, request.StartDate!.Value, request.EndDate!.Value);
    }
}
