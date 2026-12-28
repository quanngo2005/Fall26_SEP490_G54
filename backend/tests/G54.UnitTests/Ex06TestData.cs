using G54.DAL;
using G54.DAL.Entities;

namespace G54.UnitTests;

/// <summary>KPI-CALC Phase 4 EX06: in-memory chain progress -> item -> verified result -> verification -> submission -> work (CIF).</summary>
internal static class Ex06TestData
{
    public static ActualProgress Record(AppDbContext db, Guid targetAssignmentId, Guid employeeId, string? cif, DateOnly date, decimal value = 1m)
    {
        var now = DateTimeOffset.UtcNow;
        var work = new Work
        {
            Id = Guid.NewGuid(),
            AssigneeEmployeeId = employeeId,
            CreatedBy = employeeId,
            Code = $"EX06-{Guid.NewGuid():N}"[..20],
            Title = "EX06",
            CustomerCif = cif,
            Priority = WorkPriority.Medium,
            Status = WorkStatus.Done,
            AssignedAt = now,
            UpdatedAt = now,
        };
        var submission = new ResultSubmission
        {
            Id = Guid.NewGuid(),
            WorkId = work.Id,
            SubmitterEmployeeId = employeeId,
            SubmissionNo = 1,
            SubmittedAt = now,
            Status = SubmissionStatus.Approved,
            UpdatedAt = now,
        };
        var verification = new Verification
        {
            Id = Guid.NewGuid(),
            ResultSubmissionId = submission.Id,
            VerifierEmployeeId = employeeId,
            RoundNo = 1,
            Decision = VerificationDecision.Approved,
            VerifiedAt = now,
            UpdatedAt = now,
        };
        var verified = new VerifiedWorkResult { Id = Guid.NewGuid(), VerificationId = verification.Id, VerifiedAt = now, Status = VerifiedResultStatus.Valid, UpdatedAt = now };
        var progress = new ActualProgress
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = targetAssignmentId,
            ProgressDate = date,
            Value = value,
            Status = ActualProgressStatus.Valid,
            UpdatedAt = now,
        };
        db.AddRange(work, submission, verification, verified, progress, new WorkResultItem
        {
            Id = Guid.NewGuid(),
            VerifiedWorkResultId = verified.Id,
            ActualProgressId = progress.Id,
            EmployeeId = employeeId,
            Value = value,
            RawValue = value,
            UpdatedAt = now,
        });
        return progress;
    }
}
