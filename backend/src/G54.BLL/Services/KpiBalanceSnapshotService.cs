using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed class KpiBalanceSnapshotService(AppDbContext db, TimeProvider time) : IKpiBalanceSnapshotService
{
    public async Task<int> RecordAsync(Guid employeeId, Guid kpiId, DateOnly businessDate, decimal value,
        string sourceReference, string? changeReason = null, Guid? actorEmployeeId = null,
        CancellationToken cancellationToken = default)
    {
        if (businessDate > time.GetBusinessToday())
        {
            throw new ValidationException("Ngày ghi nhận số dư không được sau ngày nghiệp vụ hiện tại.");
        }

        if (string.IsNullOrWhiteSpace(sourceReference) || sourceReference.Length > 200 || changeReason?.Length > 500)
        {
            throw new ValidationException("Nguồn số dư là bắt buộc và tối đa 200 ký tự. Lý do thay đổi tối đa 500 ký tự.");
        }

        var kpi = await db.KpiDefinitions.AsNoTracking().FirstOrDefaultAsync(k => k.Id == kpiId, cancellationToken)
            ?? throw new NotFoundException("KPI", kpiId);
        if (kpi.AggregationType != KpiAggregationType.Balance || (value < 0m && !kpi.AllowsNegativeActual)
            || Math.Abs(value) > 99999999999999.9999m)
        {
            throw new ValidationException("KPI hoặc giá trị ghi nhận số dư không hợp lệ.");
        }

        await VerifiedResultRecorder.EnsureProgressDateWritableAsync(db, businessDate, time.GetBusinessNow(), cancellationToken);
        var revision = 1 + (await db.KpiBalanceSnapshots
            .Where(s => s.EmployeeId == employeeId && s.KpiDefinitionId == kpiId && s.BusinessDate == businessDate)
            .MaxAsync(s => (int?)s.Revision, cancellationToken) ?? 0);
        if (revision > 1 && string.IsNullOrWhiteSpace(changeReason))
        {
            throw new ValidationException("Lý do điều chỉnh số dư là bắt buộc.");
        }

        var entry = db.KpiBalanceSnapshots.Add(new KpiBalanceSnapshot
        {
            EmployeeId = employeeId,
            KpiDefinitionId = kpiId,
            BusinessDate = businessDate,
            Revision = revision,
            BalanceValue = value,
            SourceReference = sourceReference,
            ChangeReason = changeReason,
            CreatedAt = time.GetUtcNow(),
            CreatedByEmployeeId = actorEmployeeId,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (PostgresConflict.IsUniqueViolation(ex))
        {
            entry.State = EntityState.Detached;
            throw new ConflictException("Phiên bản số dư đã được ghi nhận đồng thời.", ErrorCodes.VersionConflict);
        }

        return revision;
    }
}
