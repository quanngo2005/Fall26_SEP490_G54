using System;
using System.Collections.Generic;
using System.Reflection;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using NpgsqlTypes;

namespace G54.DAL;

public partial class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<Account> Accounts { get; set; }

    public virtual DbSet<ActualProgress> ActualProgresses { get; set; }

    public virtual DbSet<Appeal> Appeals { get; set; }

    public virtual DbSet<AuditLog> AuditLogs { get; set; }

    public virtual DbSet<TargetPlanDraft> TargetPlanDrafts { get; set; }

    public virtual DbSet<TargetPlanVersion> TargetPlanVersions { get; set; }

    public virtual DbSet<TargetPlanVersionLine> TargetPlanVersionLines { get; set; }

    public virtual DbSet<TargetPlanVersionDepartment> TargetPlanVersionDepartments { get; set; }

    public virtual DbSet<TargetPlanVersionEmployeeLine> TargetPlanVersionEmployeeLines { get; set; }

    public virtual DbSet<TargetChangeRequest> TargetChangeRequests { get; set; }

    public virtual DbSet<TargetChangeRequestLine> TargetChangeRequestLines { get; set; }

    public virtual DbSet<EmployeePlanDraft> EmployeePlanDrafts { get; set; }

    public virtual DbSet<AuthAuditLog> AuthAuditLogs { get; set; }

    public virtual DbSet<BusinessCampaign> BusinessCampaigns { get; set; }

    public virtual DbSet<BusinessObjective> BusinessObjectives { get; set; }

    public virtual DbSet<CampaignCustomer> CampaignCustomers { get; set; }

    public virtual DbSet<CampaignWorkType> CampaignWorkTypes { get; set; }

    public virtual DbSet<Department> Departments { get; set; }

    public virtual DbSet<Employee> Employees { get; set; }

    public virtual DbSet<EvaluationPeriod> EvaluationPeriods { get; set; }

    public virtual DbSet<EvaluationProfile> EvaluationProfiles { get; set; }

    public virtual DbSet<EvaluationProfileItem> EvaluationProfileItems { get; set; }

    public virtual DbSet<Evidence> Evidences { get; set; }

    public virtual DbSet<ImportBatch> ImportBatches { get; set; }

    public virtual DbSet<WorkTransaction> WorkTransactions { get; set; }

    public virtual DbSet<ImportedTransaction> ImportedTransactions { get; set; }

    public virtual DbSet<JobPosition> JobPositions { get; set; }

    public virtual DbSet<JobPositionWorkType> JobPositionWorkTypes { get; set; }

    public virtual DbSet<KpiDefinition> KpiDefinitions { get; set; }

    public virtual DbSet<KpiGroup> KpiGroups { get; set; }

    public virtual DbSet<ObjectiveKpi> ObjectiveKpis { get; set; }

    public virtual DbSet<Participant> Participants { get; set; }

    public virtual DbSet<PerformanceContribution> PerformanceContributions { get; set; }

    public virtual DbSet<PerformanceEvaluation> PerformanceEvaluations { get; set; }

    public virtual DbSet<PerformanceEvaluationHistory> PerformanceEvaluationHistories { get; set; }

    public virtual DbSet<PermissionRecord> Permissions { get; set; }

    public virtual DbSet<ResultSubmission> ResultSubmissions { get; set; }

    public virtual DbSet<RiskEvent> RiskEvents { get; set; }

    public virtual DbSet<RankingTierThreshold> RankingTierThresholds { get; set; }

    public virtual DbSet<SystemParameter> SystemParameters { get; set; }

    public virtual DbSet<EvaluationComparisonSetting> EvaluationComparisonSettings { get; set; }

    public virtual DbSet<TierCriterion> TierCriteria { get; set; }

    public virtual DbSet<TierCriterionRequirement> TierCriterionRequirements { get; set; }

    public virtual DbSet<Downgrade> Downgrades { get; set; }

    public virtual DbSet<RankingPolicy> RankingPolicies { get; set; }

    public virtual DbSet<Role> Roles { get; set; }

    public virtual DbSet<RolePermissionAssignment> RolePermissions { get; set; }

    public virtual DbSet<TargetAssignment> TargetAssignments { get; set; }

    public virtual DbSet<TargetAssignmentFeedback> TargetAssignmentFeedbacks { get; set; }

    public virtual DbSet<EmployeeTargetAck> EmployeeTargetAcks { get; set; }

    public virtual DbSet<TargetChangeLog> TargetChangeLogs { get; set; }

    public virtual DbSet<TaskHandover> TaskHandovers { get; set; }

    public virtual DbSet<UserRole> UserRoles { get; set; }

    public virtual DbSet<Verification> Verifications { get; set; }

    public virtual DbSet<VerifiedWorkResult> VerifiedWorkResults { get; set; }

    public virtual DbSet<Work> Works { get; set; }

    public virtual DbSet<WorkResultItem> WorkResultItems { get; set; }

    public virtual DbSet<WorkType> WorkTypes { get; set; }

    public virtual DbSet<WorkTypeKpi> WorkTypeKpis { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder
            .HasPostgresEnum<DepartmentLevelType>("public", "department_level_type")
            .HasPostgresEnum<EmployeeStatus>("public", "employee_status")
            .HasPostgresEnum<RecordStatus>("public", "record_status")
            .HasPostgresEnum<BusinessObjectiveStatus>("public", "business_objective_status")
            .HasPostgresEnum<BusinessCampaignStatus>("public", "business_campaign_status")
            .HasPostgresEnum<CampaignContactStatus>("public", "campaign_contact_status")
            .HasPostgresEnum<KpiStatus>("public", "kpi_status")
            .HasPostgresEnum<KpiAggregationType>("public", "kpi_aggregation_type")
            .HasPostgresEnum<KpiDirection>("public", "kpi_direction")
            .HasPostgresEnum<WorkPriority>("public", "work_priority")
            .HasPostgresEnum<WorkStatus>("public", "work_status")
            .HasPostgresEnum<HandoverStatus>("public", "handover_status")
            .HasPostgresEnum<SubmissionStatus>("public", "submission_status")
            .HasPostgresEnum<VerificationDecision>("public", "verification_decision")
            .HasPostgresEnum<VerifiedResultStatus>("public", "verified_result_status")
            .HasPostgresEnum<ActualProgressStatus>("public", "actual_progress_status")
            .HasPostgresEnum<RiskEventSeverity>("public", "risk_event_severity")
            .HasPostgresEnum<RiskEventStatus>("public", "risk_event_status")
            .HasPostgresEnum<AppealStatus>("public", "appeal_status")
            .HasPostgresEnum<PeriodType>("public", "period_type")
            .HasPostgresEnum<PeriodStatus>("public", "period_status")
            .HasPostgresEnum<EvaluationProfileStatus>("public", "evaluation_profile_status")
            .HasPostgresEnum<PerformanceEvaluationStatus>("public", "performance_evaluation_status")
            .HasPostgresEnum<PerformanceEvaluationHistoryAction>("public", "performance_evaluation_history_action")
            .HasPostgresEnum<TargetAssignmentStatus>("public", "target_assignment_status")
            .HasPostgresEnum<TargetSplitDimension>("public", "target_split_dimension")
            .HasPostgresEnum<TargetAssignmentFeedbackType>("public", "target_assignment_feedback_type")
            .HasPostgresExtension("pgcrypto")
            .HasPostgresExtension("btree_gist");

        modelBuilder.Entity<Account>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("account_pkey");

            entity.ToTable("account");

            entity.HasIndex(e => e.EmployeeId, "uq_account_employee").IsUnique();

            entity.HasIndex(e => e.Username, "uq_account_username").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.FailedLoginAttempts)
                .HasDefaultValue(0)
                .HasColumnName("failed_login_attempts");
            entity.Property(e => e.IsLocked)
                .HasDefaultValue(false)
                .HasColumnName("is_locked");
            entity.Property(e => e.LastSyncAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("last_sync_at");
            entity.Property(e => e.LockedUntil).HasColumnName("locked_until");
            entity.Property(e => e.MustChangePassword)
                .HasDefaultValue(false)
                .HasColumnName("must_change_password");
            entity.Property(e => e.PasswordHash)
                .HasMaxLength(255)
                .HasColumnName("password_hash");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.Username)
                .HasMaxLength(100)
                .HasColumnName("username");

            entity.HasOne(d => d.Employee).WithOne(p => p.Account)
                .HasForeignKey<Account>(d => d.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_account_employee");
        });

        modelBuilder.Entity<ActualProgress>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("actual_progress_pkey");

            entity.ToTable("actual_progress", table =>
            {
                table.HasCheckConstraint("ck_actual_progress_denominator", "denominator IS NULL OR denominator > 0");
            });

            entity.HasIndex(e => new { e.TargetAssignmentId, e.ProgressDate }, "uq_actual_progress_target_date").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.Denominator)
                .HasPrecision(18, 4)
                .HasColumnName("denominator");
            entity.Property(e => e.ProgressDate).HasColumnName("progress_date");
            entity.Property(e => e.TargetAssignmentId).HasColumnName("target_assignment_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.Value)
                .HasPrecision(18, 4)
                .HasColumnName("value");

            entity.HasOne(d => d.TargetAssignment).WithMany(p => p.ActualProgresses)
                .HasForeignKey(d => d.TargetAssignmentId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_actual_progress_target");

            entity.Property(e => e.Status)
                .HasColumnType("actual_progress_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<Appeal>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("appeal_pkey");

            entity.ToTable("appeal", table =>
            {
                table.HasCheckConstraint("ck_appeal_decided_at", "decided_at IS NULL OR decided_at >= filed_at");
                table.HasCheckConstraint(
                    "ck_appeal_target_type",
                    "(appeal_type = 'WORK' AND work_id IS NOT NULL AND risk_event_id IS NULL) OR (appeal_type = 'RISK_EVENT' AND risk_event_id IS NOT NULL AND work_id IS NULL)");
            });

            entity.HasIndex(e => e.PerformanceEvaluationId, "ix_appeal_evaluation");

            entity.HasIndex(e => e.WorkId, "ix_appeal_work");

            entity.HasIndex(e => e.RiskEventId, "ix_appeal_risk_event");

            entity.HasIndex(e => e.ForwardedBy, "ix_appeal_forwarded_by");

            entity.HasIndex(e => e.ResolvedBy, "ix_appeal_resolved_by");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.DecidedAt).HasColumnName("decided_at");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.FiledAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("filed_at");
            entity.Property(e => e.Note).HasColumnName("note");
            entity.Property(e => e.Reason).HasColumnName("reason");
            entity.Property(e => e.AppealType)
                .HasMaxLength(20)
                .HasColumnName("appeal_type");
            entity.Property(e => e.WorkId).HasColumnName("work_id");
            entity.Property(e => e.RiskEventId).HasColumnName("risk_event_id");
            entity.Property(e => e.ForwardedBy).HasColumnName("forwarded_by");
            entity.Property(e => e.ForwardedAt).HasColumnName("forwarded_at");
            entity.Property(e => e.DmNote).HasColumnName("dm_note");
            entity.Property(e => e.SubmittedToHoAt).HasColumnName("submitted_to_ho_at");
            entity.Property(e => e.ResolvedBy).HasColumnName("resolved_by");
            entity.Property(e => e.PerformanceEvaluationId).HasColumnName("performance_evaluation_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Employee).WithMany(p => p.Appeals)
                .HasForeignKey(d => d.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_appeal_employee");

            entity.HasOne(d => d.ForwardedByNavigation).WithMany(p => p.AppealForwardedByNavigations)
                .HasForeignKey(d => d.ForwardedBy)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_appeal_forwarded_by");

            entity.HasOne(d => d.ResolvedByNavigation).WithMany(p => p.AppealResolvedByNavigations)
                .HasForeignKey(d => d.ResolvedBy)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_appeal_resolved_by");

            entity.HasOne(d => d.PerformanceEvaluation).WithMany(p => p.Appeals)
                .HasForeignKey(d => d.PerformanceEvaluationId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_appeal_evaluation");

            entity.HasOne(d => d.Work).WithMany()
                .HasForeignKey(d => d.WorkId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_appeal_work");

            entity.HasOne(d => d.RiskEvent).WithMany()
                .HasForeignKey(d => d.RiskEventId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_appeal_risk_event");

            entity.Property(e => e.Status)
                .HasColumnType("appeal_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("audit_logs_pkey");

            entity.ToTable("audit_logs");

            entity.HasIndex(e => new { e.EntityName, e.EntityId }, "ix_audit_logs_entity");

            entity.HasIndex(e => e.OccurredAt, "ix_audit_logs_occurred_at");

            entity.HasIndex(e => e.ActorId, "ix_audit_logs_actor_id");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.EntityName).HasMaxLength(100).HasColumnName("entity_name");
            entity.Property(e => e.EntityId).HasMaxLength(100).HasColumnName("entity_id");
            entity.Property(e => e.Action).HasMaxLength(20).HasColumnName("action");
            entity.Property(e => e.OldValues).HasColumnType("jsonb").HasColumnName("old_values");
            entity.Property(e => e.NewValues).HasColumnType("jsonb").HasColumnName("new_values");
            entity.Property(e => e.ChangedColumns).HasColumnType("jsonb").HasColumnName("changed_columns");
            entity.Property(e => e.ActorId).HasColumnName("actor_id");
            entity.Property(e => e.ActorName).HasMaxLength(200).HasColumnName("actor_name");
            entity.Property(e => e.IpAddress).HasMaxLength(64).HasColumnName("ip_address");
            entity.Property(e => e.UserAgent).HasMaxLength(512).HasColumnName("user_agent");
            entity.Property(e => e.HttpMethod).HasMaxLength(10).HasColumnName("http_method");
            entity.Property(e => e.RequestPath).HasMaxLength(512).HasColumnName("request_path");
            entity.Property(e => e.TraceId).HasMaxLength(64).HasColumnName("trace_id");
            entity.Property(e => e.OccurredAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("occurred_at");
            // No FK to account: an audit entry must survive deletion of the actor's account.
        });

        modelBuilder.Entity<AuthAuditLog>(entity =>
        {
            entity.ToTable("auth_audit_log");

            entity.HasIndex(e => new { e.ActorId, e.OccurredAt }, "IX_auth_audit_log_actor_id_occurred_at");

            entity.Property(e => e.Id)
                .ValueGeneratedNever()
                .HasColumnName("id");
            entity.Property(e => e.Action)
                .HasMaxLength(50)
                .HasColumnName("action");
            entity.Property(e => e.ActorId).HasColumnName("actor_id");
            entity.Property(e => e.IpAddress)
                .HasMaxLength(64)
                .HasColumnName("ip_address");
            entity.Property(e => e.OccurredAt).HasColumnName("occurred_at");

            entity.HasOne(d => d.Actor).WithMany(p => p.AuthAuditLogs)
                .HasForeignKey(d => d.ActorId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<BusinessCampaign>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("business_campaign_pkey");

            entity.ToTable("business_campaign", table =>
            {
                table.HasCheckConstraint("ck_business_campaign_dates", "end_date >= start_date");
                table.HasCheckConstraint("ck_business_campaign_no_self_parent", "parent_campaign_id IS NULL OR parent_campaign_id <> id");
                table.HasCheckConstraint("ck_business_campaign_target_value", "target_value IS NULL OR target_value > 0");
            });

            entity.HasIndex(e => e.Code, "uq_business_campaign_code").IsUnique();

            entity.HasIndex(e => e.ParentCampaignId, "ix_business_campaign_parent");
            entity.HasIndex(e => e.OwnerDepartmentId, "ix_business_campaign_owner_department");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.BusinessObjectiveId).HasColumnName("business_objective_id");
            entity.Property(e => e.ParentCampaignId).HasColumnName("parent_campaign_id");
            entity.Property(e => e.Code)
                .HasMaxLength(50)
                .HasColumnName("code");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.EndDate).HasColumnName("end_date");
            entity.Property(e => e.Name)
                .HasMaxLength(255)
                .HasColumnName("name");
            entity.Property(e => e.StartDate).HasColumnName("start_date");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.TargetValue)
                .HasPrecision(18, 4)
                .HasColumnName("target_value");

            entity.HasOne(d => d.BusinessObjective).WithMany(p => p.BusinessCampaigns)
                .HasForeignKey(d => d.BusinessObjectiveId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_business_campaign_objective");

            entity.HasOne(d => d.ParentCampaign).WithMany(p => p.InverseParentCampaign)
                .HasForeignKey(d => d.ParentCampaignId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_business_campaign_parent");

            entity.Property(e => e.OwnerDepartmentId).HasColumnName("owner_department_id");

            entity.HasOne(d => d.OwnerDepartment).WithMany()
                .HasForeignKey(d => d.OwnerDepartmentId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_business_campaign_owner_department");

            entity.HasOne(d => d.CreatedByEmployee).WithMany(p => p.BusinessCampaignCreatedByNavigations)
                .HasForeignKey(d => d.CreatedBy)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_business_campaign_created_by");

            entity.Property(e => e.Status)
                .HasColumnType("business_campaign_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<BusinessObjective>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("business_objective_pkey");

            entity.ToTable("business_objective", table =>
            {
                table.HasCheckConstraint("ck_business_objective_dates", "end_date >= start_date");
                table.HasCheckConstraint("ck_business_objective_no_self_parent", "parent_objective_id IS NULL OR parent_objective_id <> id");
            });

            entity.HasIndex(e => e.Code, "uq_business_objective_code").IsUnique();

            entity.HasIndex(e => e.ParentObjectiveId, "ix_business_objective_parent");

            entity.HasIndex(e => e.BranchId, "ix_business_objective_branch");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.Code)
                .HasMaxLength(50)
                .HasColumnName("code");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.EndDate).HasColumnName("end_date");
            entity.Property(e => e.Name)
                .HasMaxLength(255)
                .HasColumnName("name");
            entity.Property(e => e.ParentObjectiveId).HasColumnName("parent_objective_id");
            entity.Property(e => e.BranchId).HasColumnName("branch_id");
            entity.Property(e => e.StartDate).HasColumnName("start_date");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.ParentObjective).WithMany(p => p.InverseParentObjective)
                .HasForeignKey(d => d.ParentObjectiveId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_business_objective_parent");

            entity.HasOne(d => d.Branch).WithMany()
                .HasForeignKey(d => d.BranchId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_business_objective_branch");

            entity.Property(e => e.Status)
                .HasColumnType("business_objective_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<CampaignWorkType>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("campaign_work_type_pkey");

            entity.ToTable("campaign_work_type");

            entity.HasIndex(e => new { e.BusinessCampaignId, e.WorkTypeId }, "uq_campaign_work_type").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.BusinessCampaignId).HasColumnName("business_campaign_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.WorkTypeId).HasColumnName("work_type_id");

            entity.HasOne(d => d.BusinessCampaign).WithMany(p => p.CampaignWorkTypes)
                .HasForeignKey(d => d.BusinessCampaignId)
                .HasConstraintName("fk_campaign_work_type_campaign");

            entity.HasOne(d => d.WorkType).WithMany(p => p.CampaignWorkTypes)
                .HasForeignKey(d => d.WorkTypeId)
                .HasConstraintName("fk_campaign_work_type_work_type");
        });

        modelBuilder.Entity<Department>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("department_pkey");

            entity.ToTable("department", table =>
            {
                table.HasCheckConstraint("ck_department_no_self_parent", "parent_department_id IS NULL OR parent_department_id <> id");
            });

            entity.HasIndex(e => e.ParentDepartmentId, "ix_department_parent");

            entity.HasIndex(e => e.Code, "uq_department_code").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.Code)
                .HasMaxLength(50)
                .HasColumnName("code");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.LastSyncAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("last_sync_at");
            entity.Property(e => e.Name)
                .HasMaxLength(200)
                .HasColumnName("name");
            entity.Property(e => e.ParentDepartmentId).HasColumnName("parent_department_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.ParentDepartment).WithMany(p => p.InverseParentDepartment)
                .HasForeignKey(d => d.ParentDepartmentId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_department_parent");

            entity.Property(e => e.LevelType)
                .HasColumnType("department_level_type")
                .HasColumnName("level_type");

            entity.Property(e => e.Status)
                .HasColumnType("record_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<Employee>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("employee_pkey");

            entity.ToTable("employee", table =>
            {
                table.HasCheckConstraint("ck_employee_no_self_manager", "manager_id IS NULL OR manager_id <> id");
            });

            entity.HasIndex(e => e.DepartmentId, "ix_employee_department");

            entity.HasIndex(e => e.JobPositionId, "ix_employee_job_position");

            entity.HasIndex(e => e.ManagerId, "ix_employee_manager");

            entity.HasIndex(e => e.EmployeeCode, "uq_employee_code").IsUnique();

            entity.HasIndex(e => e.Email, "uq_employee_email").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.DepartmentId).HasColumnName("department_id");
            entity.Property(e => e.Email)
                .HasMaxLength(255)
                .HasColumnName("email");
            entity.Property(e => e.EmployeeCode)
                .HasMaxLength(50)
                .HasColumnName("employee_code");
            entity.Property(e => e.FullName)
                .HasMaxLength(200)
                .HasColumnName("full_name");
            entity.Property(e => e.HireDate).HasColumnName("hire_date");
            entity.Property(e => e.IsOnPip)
                .HasDefaultValue(false)
                .HasColumnName("is_on_pip");
            entity.Property(e => e.JobPositionId).HasColumnName("job_position_id");
            entity.Property(e => e.LastSyncAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("last_sync_at");
            entity.Property(e => e.ManagerId).HasColumnName("manager_id");
            entity.Property(e => e.Phone)
                .HasMaxLength(30)
                .HasColumnName("phone");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Department).WithMany(p => p.Employees)
                .HasForeignKey(d => d.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_employee_department");

            entity.HasOne(d => d.JobPosition).WithMany(p => p.Employees)
                .HasForeignKey(d => d.JobPositionId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_employee_job_position");

            entity.HasOne(d => d.Manager).WithMany(p => p.InverseManager)
                .HasForeignKey(d => d.ManagerId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_employee_manager");

            entity.Property(e => e.Status)
                .HasColumnType("employee_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<EvaluationPeriod>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("evaluation_period_pkey");

            entity.ToTable("evaluation_period", table =>
            {
                table.HasCheckConstraint("ck_evaluation_period_dates", "end_date >= start_date");
                table.HasCheckConstraint("ck_evaluation_period_no_self_parent", "parent_period_id IS NULL OR parent_period_id <> id");
            });

            entity.HasIndex(e => e.ParentPeriodId, "ix_evaluation_period_parent");

            entity.HasIndex(e => e.Code, "uq_evaluation_period_code").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.Code)
                .HasMaxLength(50)
                .HasColumnName("code");
            entity.Property(e => e.EndDate).HasColumnName("end_date");
            entity.Property(e => e.Name)
                .HasMaxLength(150)
                .HasColumnName("name");
            entity.Property(e => e.ParentPeriodId).HasColumnName("parent_period_id");
            entity.Property(e => e.StartDate).HasColumnName("start_date");
            entity.Property(e => e.HardLockedThrough).HasColumnName("hard_locked_through");
            entity.Property(e => e.RankingPolicySnapshotJson)
                .HasColumnType("jsonb")
                .HasColumnName("ranking_policy_snapshot_json");
            entity.Property(e => e.FocusKpiIds)
                .HasColumnType("jsonb")
                .HasColumnName("focus_kpi_ids");
            entity.Property(e => e.RankingRatioConfigJson)
                .HasColumnType("jsonb")
                .HasColumnName("ranking_ratio_config_json");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.ParentPeriod).WithMany(p => p.InverseParentPeriod)
                .HasForeignKey(d => d.ParentPeriodId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_evaluation_period_parent");

            entity.Property(e => e.PeriodType)
                .HasColumnType("period_type")
                .HasColumnName("period_type");

            entity.Property(e => e.Status)
                .HasColumnType("period_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<EvaluationProfile>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("evaluation_profile_pkey");

            entity.ToTable("evaluation_profile", table =>
            {
                table.HasCheckConstraint("ck_evaluation_profile_version", "version > 0");
                table.HasCheckConstraint("ck_evaluation_profile_dates", "effective_to IS NULL OR effective_to >= effective_from");
            });

            entity.HasIndex(e => e.Code, "uq_evaluation_profile_active_code")
                .IsUnique()
                .HasFilter("(status = 'ACTIVE'::evaluation_profile_status)");

            entity.HasIndex(e => new { e.Code, e.Version }, "uq_evaluation_profile_code_version").IsUnique();

            entity.HasIndex(e => new { e.JobPositionId, e.EffectiveFrom }, "uq_evaluation_profile_position_effective").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.Code)
                .HasMaxLength(50)
                .HasColumnName("code");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.EffectiveFrom)
                .HasDefaultValueSql("CURRENT_DATE")
                .HasColumnName("effective_from");
            entity.Property(e => e.EffectiveTo).HasColumnName("effective_to");
            entity.Property(e => e.JobPositionId).HasColumnName("job_position_id");
            entity.Property(e => e.Name)
                .HasMaxLength(200)
                .HasColumnName("name");
            entity.Property(e => e.RejectReason)
                .HasMaxLength(500)
                .HasColumnName("reject_reason");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.Version)
                .HasDefaultValue(1)
                .HasColumnName("version");

            entity.HasOne(d => d.JobPosition).WithMany(p => p.EvaluationProfiles)
                .HasForeignKey(d => d.JobPositionId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_evaluation_profile_job_position");

            entity.Property(e => e.Status)
                .HasColumnType("evaluation_profile_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<EvaluationProfileItem>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("evaluation_profile_item_pkey");

            entity.ToTable("evaluation_profile_item", table =>
            {
                table.HasCheckConstraint("ck_evaluation_profile_item_weight", "weight_percent > 0 AND weight_percent <= 100");
                table.HasCheckConstraint("ck_evaluation_profile_item_display_order", "display_order > 0");
                table.HasCheckConstraint("ck_evaluation_profile_item_node", "num_nonnulls(name, kpi_definition_id) = 1");
            });

            entity.HasIndex(e => new { e.EvaluationProfileId, e.KpiDefinitionId }, "uq_evaluation_profile_item_kpi")
                .IsUnique()
                .HasFilter("kpi_definition_id IS NOT NULL");
            entity.HasIndex(e => e.ParentItemId, "ix_evaluation_profile_item_parent");
            entity.HasIndex(e => e.KpiDefinitionId, "ix_evaluation_profile_item_kpi_definition");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.DisplayOrder)
                .HasDefaultValue(1)
                .HasColumnName("display_order");
            entity.Property(e => e.EvaluationProfileId).HasColumnName("evaluation_profile_id");
            entity.Property(e => e.ParentItemId).HasColumnName("parent_item_id");
            entity.Property(e => e.KpiDefinitionId).HasColumnName("kpi_definition_id");
            entity.Property(e => e.Name)
                .HasMaxLength(200)
                .HasColumnName("name");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.WeightPercent)
                .HasPrecision(7, 4)
                .HasColumnName("weight_percent");

            entity.HasOne(d => d.EvaluationProfile).WithMany(p => p.EvaluationProfileItems)
                .HasForeignKey(d => d.EvaluationProfileId)
                .HasConstraintName("fk_evaluation_profile_item_profile");

            entity.HasOne(d => d.ParentItem).WithMany(p => p.ChildItems)
                .HasForeignKey(d => d.ParentItemId)
                .OnDelete(DeleteBehavior.ClientCascade)
                .HasConstraintName("fk_evaluation_profile_item_parent");

            entity.HasOne(d => d.KpiDefinition).WithMany(p => p.EvaluationProfileItems)
                .HasForeignKey(d => d.KpiDefinitionId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_evaluation_profile_item_kpi_definition");
        });

        modelBuilder.Entity<Evidence>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("evidence_pkey");

            entity.ToTable("evidence", table =>
            {
                table.HasCheckConstraint("ck_evidence_single_owner", "(CASE WHEN result_submission_id IS NOT NULL THEN 1 ELSE 0 END +\r\n             CASE WHEN risk_event_id IS NOT NULL THEN 1 ELSE 0 END +\r\n             CASE WHEN appeal_id IS NOT NULL THEN 1 ELSE 0 END) = 1");
                table.HasCheckConstraint("ck_evidence_size", "file_size IS NULL OR file_size > 0");
            });

            entity.HasIndex(e => e.AppealId, "ix_evidence_appeal");

            entity.HasIndex(e => e.RiskEventId, "ix_evidence_risk_event");

            entity.HasIndex(e => e.ResultSubmissionId, "ix_evidence_submission");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.AppealId).HasColumnName("appeal_id");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.IsResponseEvidence)
                .HasDefaultValue(false)
                .HasColumnName("is_response_evidence");
            entity.Property(e => e.FileName)
                .HasMaxLength(255)
                .HasColumnName("file_name");
            entity.Property(e => e.FilePath)
                .HasMaxLength(1000)
                .HasColumnName("file_path");
            entity.Property(e => e.FileSize).HasColumnName("file_size");
            entity.Property(e => e.MimeType)
                .HasMaxLength(100)
                .HasColumnName("mime_type");
            entity.Property(e => e.ResultSubmissionId).HasColumnName("result_submission_id");
            entity.Property(e => e.RiskEventId).HasColumnName("risk_event_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.UploadedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("uploaded_at");

            entity.HasOne(d => d.Appeal).WithMany(p => p.Evidences)
                .HasForeignKey(d => d.AppealId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_evidence_appeal");

            entity.HasOne(d => d.ResultSubmission).WithMany(p => p.Evidences)
                .HasForeignKey(d => d.ResultSubmissionId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_evidence_submission");

            entity.HasOne(d => d.RiskEvent).WithMany(p => p.Evidences)
                .HasForeignKey(d => d.RiskEventId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_evidence_risk_event");
        });

        modelBuilder.Entity<JobPosition>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("job_position_pkey");

            entity.ToTable("job_position");

            entity.HasIndex(e => e.Code, "uq_job_position_code").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.Code)
                .HasMaxLength(50)
                .HasColumnName("code");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.LastSyncAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("last_sync_at");
            entity.Property(e => e.Title)
                .HasMaxLength(200)
                .HasColumnName("title");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.Property(e => e.Status)
                .HasColumnType("record_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<JobPositionWorkType>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("job_position_work_type_pkey");

            entity.ToTable("job_position_work_type");

            entity.HasIndex(e => new { e.JobPositionId, e.WorkTypeId }, "uq_job_position_work_type").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.JobPositionId).HasColumnName("job_position_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.WorkTypeId).HasColumnName("work_type_id");

            entity.HasOne(d => d.JobPosition).WithMany(p => p.JobPositionWorkTypes)
                .HasForeignKey(d => d.JobPositionId)
                .HasConstraintName("fk_job_position_work_type_position");

            entity.HasOne(d => d.WorkType).WithMany(p => p.JobPositionWorkTypes)
                .HasForeignKey(d => d.WorkTypeId)
                .HasConstraintName("fk_job_position_work_type_work_type");
        });

        modelBuilder.Entity<KpiDefinition>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("kpi_definition_pkey");

            entity.ToTable("kpi_definition", table =>
            {
                table.HasCheckConstraint("ck_kpi_max_achievement", "max_achievement_percent IS NULL OR max_achievement_percent > 0");
                table.HasCheckConstraint("ck_kpi_standard_points", "standard_points IS NULL OR standard_points > 0");
                table.HasCheckConstraint("ck_kpi_points_per_unit", "points_per_unit > 0");
                table.HasCheckConstraint("ck_kpi_unit_size", "unit_size > 0");
                table.HasCheckConstraint("ck_kpi_conversion_basis", "conversion_basis IN ('COUNT', 'AMOUNT')");
            });

            entity.HasIndex(e => e.Code, "uq_kpi_definition_code").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.Code)
                .HasMaxLength(50)
                .HasColumnName("code");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.Formula).HasColumnName("formula");
            entity.Property(e => e.KpiGroupId).HasColumnName("kpi_group_id");
            entity.Property(e => e.MaxAchievementPercent)
                .HasPrecision(8, 4)
                .HasColumnName("max_achievement_percent");
            entity.Property(e => e.AllowIncentive)
                .HasDefaultValue(false)
                .HasColumnName("allow_incentive");
            entity.Property(e => e.PointsPerUnit)
                .HasPrecision(18, 4)
                .HasDefaultValue(1m)
                .HasColumnName("points_per_unit");
            entity.Property(e => e.ConversionBasis)
                .HasMaxLength(10)
                .HasDefaultValue(KpiValueSource.Count)
                .HasColumnName("conversion_basis");
            entity.Property(e => e.UnitSize)
                .HasPrecision(18, 4)
                .HasDefaultValue(1m)
                .HasColumnName("unit_size");
            entity.Property(e => e.StandardPoints)
                .HasPrecision(10, 4)
                .HasColumnName("standard_points");
            entity.Property(e => e.Name)
                .HasMaxLength(255)
                .HasColumnName("name");
            entity.Property(e => e.RejectReason)
                .HasMaxLength(500)
                .HasColumnName("reject_reason");
            entity.Property(e => e.RequestNote)
                .HasMaxLength(500)
                .HasColumnName("request_note");
            entity.Property(e => e.RequestedBy).HasColumnName("requested_by");
            entity.Property(e => e.SubmittedBy).HasColumnName("submitted_by");
            entity.Property(e => e.Unit)
                .HasMaxLength(50)
                .HasColumnName("unit");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.KpiGroup).WithMany(p => p.KpiDefinitions)
                .HasForeignKey(d => d.KpiGroupId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_kpi_definition_group");

            entity.HasOne<Employee>().WithMany()
                .HasForeignKey(d => d.RequestedBy)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_kpi_definition_requested_by");

            entity.HasOne<Employee>().WithMany()
                .HasForeignKey(d => d.SubmittedBy)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_kpi_definition_submitted_by");

            entity.Property(e => e.AggregationType)
                .HasColumnType("kpi_aggregation_type")
                .HasColumnName("aggregation_type");

            entity.Property(e => e.Direction)
                .HasColumnType("kpi_direction")
                .HasColumnName("direction");

            entity.Property(e => e.Status)
                .HasColumnType("kpi_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<KpiGroup>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("kpi_group_pkey");

            entity.ToTable("kpi_group", table =>
            {
                table.HasCheckConstraint("ck_kpi_group_no_self_parent", "parent_kpi_group_id IS NULL OR parent_kpi_group_id <> id");
            });

            entity.HasIndex(e => e.Code, "uq_kpi_group_code").IsUnique();

            entity.HasIndex(e => e.ParentKpiGroupId, "ix_kpi_group_parent");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.Code)
                .HasMaxLength(50)
                .HasColumnName("code");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.Name)
                .HasMaxLength(200)
                .HasColumnName("name");
            entity.Property(e => e.ParentKpiGroupId).HasColumnName("parent_kpi_group_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.ParentKpiGroup).WithMany(p => p.InverseParentKpiGroup)
                .HasForeignKey(d => d.ParentKpiGroupId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_kpi_group_parent");

            entity.Property(e => e.Status)
                .HasColumnType("kpi_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<ObjectiveKpi>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("objective_kpi_pkey");

            entity.ToTable("objective_kpi");

            entity.HasIndex(e => new { e.BusinessObjectiveId, e.KpiDefinitionId }, "uq_objective_kpi").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.BusinessObjectiveId).HasColumnName("business_objective_id");
            entity.Property(e => e.KpiDefinitionId).HasColumnName("kpi_definition_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.BusinessObjective).WithMany(p => p.ObjectiveKpis)
                .HasForeignKey(d => d.BusinessObjectiveId)
                .HasConstraintName("fk_objective_kpi_objective");

            entity.HasOne(d => d.KpiDefinition).WithMany(p => p.ObjectiveKpis)
                .HasForeignKey(d => d.KpiDefinitionId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_objective_kpi_kpi");
        });

        modelBuilder.Entity<Participant>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("participant_pkey");

            entity.ToTable("participant");

            entity.HasIndex(e => new { e.BusinessCampaignId, e.EmployeeId }, "uq_participant").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.BusinessCampaignId).HasColumnName("business_campaign_id");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.BusinessCampaign).WithMany(p => p.Participants)
                .HasForeignKey(d => d.BusinessCampaignId)
                .HasConstraintName("fk_participant_campaign");

            entity.HasOne(d => d.Employee).WithMany(p => p.Participants)
                .HasForeignKey(d => d.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_participant_employee");
        });

        modelBuilder.Entity<CampaignCustomer>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("campaign_customer_pkey");

            entity.ToTable("campaign_customer", table =>
            {
                table.HasCheckConstraint(
                    "ck_campaign_customer_lost_reason",
                    "lost_reason IS NULL OR lost_reason IN ('REFUSED', 'UNREACHABLE', 'NOT_ELIGIBLE', 'ALREADY_HAS_PRODUCT', 'OTHER')");
                table.HasCheckConstraint("ck_campaign_customer_cif_or_phone", "customer_cif IS NOT NULL OR phone IS NOT NULL");
            });

            entity.HasIndex(e => new { e.BusinessCampaignId, e.CustomerCif }, "uq_campaign_customer_cif").IsUnique();

            entity.HasIndex(e => new { e.BusinessCampaignId, e.Phone }, "uq_campaign_customer_phone_without_cif")
                .IsUnique()
                .HasFilter("customer_cif IS NULL");

            entity.HasIndex(e => new { e.BusinessCampaignId, e.AssigneeEmployeeId }, "ix_campaign_customer_assignee");

            entity.HasIndex(e => e.WorkId, "uq_campaign_customer_work")
                .IsUnique()
                .HasFilter("work_id IS NOT NULL");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.BusinessCampaignId).HasColumnName("business_campaign_id");
            entity.Property(e => e.CustomerCif)
                .HasMaxLength(50)
                .HasColumnName("customer_cif");
            entity.Property(e => e.CustomerName)
                .HasMaxLength(200)
                .HasColumnName("customer_name");
            entity.Property(e => e.Phone)
                .HasMaxLength(20)
                .HasColumnName("phone");
            entity.Property(e => e.Note)
                .HasMaxLength(1000)
                .HasColumnName("note");
            entity.Property(e => e.AssigneeEmployeeId).HasColumnName("assignee_employee_id");
            entity.Property(e => e.AssignedAt).HasColumnName("assigned_at");
            entity.Property(e => e.ContactStatus)
                .HasColumnType("campaign_contact_status")
                .HasDefaultValueSql("'NOT_CONTACTED'::campaign_contact_status")
                .HasSentinel(CampaignContactStatus.NotContacted)
                .HasColumnName("contact_status");
            entity.Property(e => e.CallAnswered).HasColumnName("call_answered");
            entity.Property(e => e.MissedCallCount)
                .HasDefaultValue(0)
                .HasColumnName("missed_call_count");
            entity.Property(e => e.AppointmentAt).HasColumnName("appointment_at");
            entity.Property(e => e.MetAt).HasColumnName("met_at");
            entity.Property(e => e.ClosedWorkTypeId).HasColumnName("closed_work_type_id");
            entity.Property(e => e.LostReason)
                .HasMaxLength(30)
                .HasColumnName("lost_reason");
            entity.Property(e => e.LostNote)
                .HasMaxLength(1000)
                .HasColumnName("lost_note");
            entity.Property(e => e.WorkId).HasColumnName("work_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");

            entity.HasOne(d => d.BusinessCampaign).WithMany(p => p.CampaignCustomers)
                .HasForeignKey(d => d.BusinessCampaignId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_campaign_customer_campaign");

            entity.HasOne(d => d.AssigneeEmployee).WithMany()
                .HasForeignKey(d => d.AssigneeEmployeeId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_campaign_customer_assignee");

            entity.HasOne(d => d.ClosedWorkType).WithMany()
                .HasForeignKey(d => d.ClosedWorkTypeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_campaign_customer_closed_work_type");

            entity.HasOne(d => d.Work).WithMany()
                .HasForeignKey(d => d.WorkId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_campaign_customer_work");
        });

        modelBuilder.Entity<PerformanceContribution>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("performance_contribution_pkey");

            entity.ToTable("performance_contribution", table =>
            {
                table.HasCheckConstraint("ck_performance_contribution_target_version", "target_version_snapshot IS NULL OR target_version_snapshot > 0");
                table.HasCheckConstraint("ck_performance_contribution_denominator", "actual_denominator IS NULL OR actual_denominator > 0");
                table.HasCheckConstraint("ck_performance_contribution_achievement_capped", "achievement_percent_capped IS NULL OR achievement_percent_capped >= 0");
                table.HasCheckConstraint("ck_performance_contribution_weight_snapshot", "weight_snapshot IS NULL OR (weight_snapshot > 0 AND weight_snapshot <= 100)");
                table.HasCheckConstraint("ck_performance_contribution_capped_not_above_raw", "achievement_percent_raw IS NULL OR achievement_percent_capped IS NULL OR achievement_percent_capped <= GREATEST(achievement_percent_raw, 0)");
                table.HasCheckConstraint("ck_performance_contribution_cap_points", "cap_points IS NULL OR cap_points >= 0");
            });

            entity.HasIndex(e => e.ActualProgressId, "ix_performance_contribution_progress");

            entity.HasIndex(e => new { e.EmployeeId, e.EvaluationPeriodId }, "ix_performance_contribution_employee_period");

            entity.HasIndex(e => e.PerformanceEvaluationId, "ix_performance_contribution_evaluation");

            entity.HasIndex(e => e.RiskEventId, "uq_performance_contribution_risk_event").IsUnique();

            // One KPI row per anchoring progress row within an evaluation: two requests saving the same evaluation
            // at once cannot both insert the KPI row (the KPI is identified through its progress).
            entity.HasIndex(e => new { e.PerformanceEvaluationId, e.ActualProgressId }, "uq_performance_contribution_kpi_progress")
                .IsUnique()
                .HasFilter("risk_event_id IS NULL AND actual_progress_id IS NOT NULL");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.AchievementPercentCapped)
                .HasPrecision(10, 4)
                .HasColumnName("achievement_percent_capped");
            entity.Property(e => e.AchievementPercentRaw)
                .HasPrecision(10, 4)
                .HasColumnName("achievement_percent_raw");
            entity.Property(e => e.ActualDenominator)
                .HasPrecision(18, 4)
                .HasColumnName("actual_denominator");
            entity.Property(e => e.ActualProgressId).HasColumnName("actual_progress_id");
            entity.Property(e => e.ActualValue)
                .HasPrecision(18, 4)
                .HasColumnName("actual_value");
            entity.Property(e => e.WeightedActualValue)
                .HasPrecision(18, 4)
                .HasColumnName("weighted_actual_value");
            entity.Property(e => e.ComponentScore)
                .HasPrecision(18, 4)
                .HasColumnName("component_score");
            entity.Property(e => e.IsBaselineMet)
                .HasDefaultValue(false)
                .HasColumnName("is_baseline_met");
            entity.Property(e => e.IsIncentiveEligible)
                .HasDefaultValue(false)
                .HasColumnName("is_incentive_eligible");
            entity.Property(e => e.CapPoints)
                .HasPrecision(18, 4)
                .HasColumnName("cap_points");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.EvaluationPeriodId).HasColumnName("evaluation_period_id");
            entity.Property(e => e.PerformanceEvaluationId).HasColumnName("performance_evaluation_id");
            entity.Property(e => e.RiskEventId).HasColumnName("risk_event_id");
            entity.Property(e => e.TargetValueSnapshot)
                .HasPrecision(18, 4)
                .HasColumnName("target_value_snapshot");
            entity.Property(e => e.TargetVersionSnapshot).HasColumnName("target_version_snapshot");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.WeightSnapshot)
                .HasPrecision(7, 4)
                .HasColumnName("weight_snapshot");

            entity.HasOne(d => d.ActualProgress).WithMany(p => p.PerformanceContributions)
                .HasForeignKey(d => d.ActualProgressId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_performance_contribution_progress");

            entity.HasOne(d => d.Employee).WithMany(p => p.PerformanceContributions)
                .HasForeignKey(d => d.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_performance_contribution_employee");

            entity.HasOne(d => d.EvaluationPeriod).WithMany(p => p.PerformanceContributions)
                .HasForeignKey(d => d.EvaluationPeriodId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_performance_contribution_period");

            entity.HasOne(d => d.PerformanceEvaluation).WithMany(p => p.PerformanceContributions)
                .HasForeignKey(d => d.PerformanceEvaluationId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_performance_contribution_evaluation");

            entity.HasOne(d => d.RiskEvent).WithOne(p => p.PerformanceContribution)
                .HasForeignKey<PerformanceContribution>(d => d.RiskEventId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_performance_contribution_risk_event");
        });

        modelBuilder.Entity<PerformanceEvaluation>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("performance_evaluation_pkey");

            entity.ToTable("performance_evaluation", table =>
            {
                table.HasCheckConstraint("ck_performance_evaluation_no_self_parent", "parent_evaluation_id IS NULL OR parent_evaluation_id <> id");
                table.HasCheckConstraint("ck_performance_evaluation_pre_dispute", "pre_dispute_status IS NULL OR status = 'DISPUTED'::performance_evaluation_status");
            });

            entity.HasIndex(e => e.EvaluationPeriodId, "ix_performance_evaluation_period");

            entity.HasIndex(e => e.EvaluationProfileId, "ix_performance_evaluation_profile");

            entity.HasIndex(e => e.ParentEvaluationId, "ix_performance_evaluation_parent");

            entity.HasIndex(e => new { e.EmployeeId, e.EvaluationPeriodId }, "uq_performance_evaluation").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.ApprovedAt).HasColumnName("approved_at");
            entity.Property(e => e.CalculatedAt).HasColumnName("calculated_at");
            entity.Property(e => e.Comment).HasColumnName("comment");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.EvaluationPeriodId).HasColumnName("evaluation_period_id");
            entity.Property(e => e.EvaluationProfileId).HasColumnName("evaluation_profile_id");
            entity.Property(e => e.ParentEvaluationId).HasColumnName("parent_evaluation_id");
            entity.Property(e => e.TotalScore)
                .HasPrecision(18, 4)
                .HasColumnName("total_score");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Employee).WithMany(p => p.PerformanceEvaluationEmployees)
                .HasForeignKey(d => d.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_performance_evaluation_employee");

            entity.HasOne(d => d.EvaluationPeriod).WithMany(p => p.PerformanceEvaluations)
                .HasForeignKey(d => d.EvaluationPeriodId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_performance_evaluation_period");

            entity.HasOne(d => d.EvaluationProfile).WithMany(p => p.PerformanceEvaluations)
                .HasForeignKey(d => d.EvaluationProfileId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_performance_evaluation_profile");

            entity.HasOne(d => d.ParentEvaluation).WithMany(p => p.InverseParentEvaluation)
                .HasForeignKey(d => d.ParentEvaluationId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_performance_evaluation_parent");

            entity.Property(e => e.Status)
                .HasColumnType("performance_evaluation_status")
                .HasColumnName("status");
            entity.Property(e => e.PreDisputeStatus)
                .HasColumnType("performance_evaluation_status")
                .HasColumnName("pre_dispute_status");
            entity.Property(e => e.DisputedAt).HasColumnName("disputed_at");
            entity.Property(e => e.NumbersPublishedAt).HasColumnName("numbers_published_at");
            entity.Property(e => e.FinalTier)
                .HasMaxLength(10)
                .HasColumnName("final_tier");
            entity.Property(e => e.DepartmentId).HasColumnName("department_id");
            entity.Property(e => e.SnapshotJson)
                .HasColumnType("jsonb")
                .HasColumnName("snapshot_json");
            entity.Property(e => e.DepartmentDeviationReason)
                .HasMaxLength(1000)
                .HasColumnName("department_deviation_reason");

            entity.HasIndex(e => e.DepartmentId, "ix_performance_evaluation_department");

            entity.HasOne(d => d.Department).WithMany()
                .HasForeignKey(d => d.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_performance_evaluation_department");
        });

        modelBuilder.Entity<PerformanceEvaluationHistory>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("performance_evaluation_history_pkey");

            entity.ToTable("performance_evaluation_history");

            entity.HasIndex(e => new { e.PerformanceEvaluationId, e.CreatedAt }, "ix_performance_evaluation_history_evaluation");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.PerformanceEvaluationId).HasColumnName("performance_evaluation_id");
            entity.Property(e => e.Action)
                .HasColumnType("performance_evaluation_history_action")
                .HasColumnName("action");
            entity.Property(e => e.FromStatus)
                .HasColumnType("performance_evaluation_status")
                .HasColumnName("from_status");
            entity.Property(e => e.ToStatus)
                .HasColumnType("performance_evaluation_status")
                .HasColumnName("to_status");
            entity.Property(e => e.OldTotalScore)
                .HasPrecision(18, 4)
                .HasColumnName("old_total_score");
            entity.Property(e => e.NewTotalScore)
                .HasPrecision(18, 4)
                .HasColumnName("new_total_score");
            entity.Property(e => e.ChangedBy).HasColumnName("changed_by");
            entity.Property(e => e.Comment).HasColumnName("comment");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");

            entity.HasOne(d => d.PerformanceEvaluation).WithMany(p => p.Histories)
                .HasForeignKey(d => d.PerformanceEvaluationId)
                .HasConstraintName("fk_performance_evaluation_history_evaluation");
        });

        modelBuilder.Entity<PermissionRecord>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("permission_pkey");

            entity.ToTable("permission");

            entity.HasIndex(e => e.Code, "uq_permission_code").IsUnique();

            entity.HasIndex(e => new { e.Resource, e.Action }, "uq_permission_resource_action").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.Action)
                .HasMaxLength(50)
                .HasColumnName("action");
            entity.Property(e => e.Code)
                .HasMaxLength(100)
                .HasColumnName("code");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.Name)
                .HasMaxLength(150)
                .HasColumnName("name");
            entity.Property(e => e.Resource)
                .HasMaxLength(100)
                .HasColumnName("resource");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
        });

        modelBuilder.Entity<ResultSubmission>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("result_submission_pkey");

            entity.ToTable("result_submission", table =>
            {
                table.HasCheckConstraint("ck_result_submission_no", "submission_no > 0");
            });

            entity.HasIndex(e => e.WorkId, "ix_result_submission_work");

            entity.HasIndex(e => e.CarriedOverToPeriodId, "ix_result_submission_carried_over_period");

            entity.HasIndex(e => new { e.WorkId, e.SubmissionNo }, "uq_result_submission_attempt").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.CarriedOverToPeriodId).HasColumnName("carried_over_to_period_id");
            entity.Property(e => e.Comment).HasColumnName("comment");
            entity.Property(e => e.SubmissionNo)
                .HasDefaultValue(1)
                .HasColumnName("submission_no");
            entity.Property(e => e.SubmittedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("submitted_at");
            entity.Property(e => e.SubmitterEmployeeId).HasColumnName("submitter_employee_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.WorkId).HasColumnName("work_id");

            entity.HasOne(d => d.SubmitterEmployee).WithMany(p => p.ResultSubmissions)
                .HasForeignKey(d => d.SubmitterEmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_result_submission_submitter");

            entity.HasOne(d => d.Work).WithMany(p => p.ResultSubmissions)
                .HasForeignKey(d => d.WorkId)
                .HasConstraintName("fk_result_submission_work");

            entity.HasOne(d => d.CarriedOverToPeriod).WithMany(p => p.CarriedOverResultSubmissions)
                .HasForeignKey(d => d.CarriedOverToPeriodId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_result_submission_carried_over_period");

            entity.Property(e => e.Status)
                .HasColumnType("submission_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<RiskEvent>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("risk_event_pkey");

            entity.ToTable("risk_event", table =>
            {
                table.HasCheckConstraint("ck_risk_event_resolved_at", "resolved_at IS NULL OR resolved_at >= occurred_at");
            });

            entity.HasIndex(e => e.EmployeeId, "ix_risk_event_employee");

            entity.HasIndex(e => e.RecordedBy, "ix_risk_event_recorded_by");

            entity.HasIndex(e => e.Code, "uq_risk_event_code").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.Code)
                .HasMaxLength(50)
                .HasColumnName("code");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.EventType)
                .HasMaxLength(50)
                .HasColumnName("event_type");
            entity.Property(e => e.OccurredAt).HasColumnName("occurred_at");
            entity.Property(e => e.RecordedBy).HasColumnName("recorded_by");
            entity.Property(e => e.ResolvedAt).HasColumnName("resolved_at");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Employee).WithMany(p => p.RiskEvents)
                .HasForeignKey(d => d.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_risk_event_employee");

            entity.HasOne(d => d.RecordedByNavigation).WithMany(p => p.RiskEventRecordedByNavigations)
                .HasForeignKey(d => d.RecordedBy)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_risk_event_recorded_by");

            entity.Property(e => e.Severity)
                .HasColumnType("risk_event_severity")
                .HasColumnName("severity");

            entity.Property(e => e.Status)
                .HasColumnType("risk_event_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<SystemParameter>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("system_parameters_pkey");

            entity.ToTable("system_parameters");

            entity.HasIndex(e => e.Key, "uq_system_parameters_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Key).HasMaxLength(100).HasColumnName("key");
            entity.Property(e => e.Value).HasMaxLength(200).HasColumnName("value");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
            entity.Property(e => e.IsDeleted).HasDefaultValue(false).HasColumnName("is_deleted");
        });

        modelBuilder.Entity<EvaluationComparisonSetting>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("evaluation_comparison_setting_pkey");

            entity.ToTable("evaluation_comparison_setting", table =>
            {
                table.HasCheckConstraint("ck_evaluation_comparison_setting_baseline", "baseline IN ('PREVIOUS_PERIOD', 'SAME_PERIOD_LAST_YEAR', 'AVERAGE_LAST_N')");
                table.HasCheckConstraint("ck_evaluation_comparison_setting_lookback", "lookback_periods BETWEEN 2 AND 12");
            });

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Baseline).HasMaxLength(30).HasColumnName("baseline");
            entity.Property(e => e.LookbackPeriods).HasColumnName("lookback_periods");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
            entity.Property(e => e.IsDeleted).HasDefaultValue(false).HasColumnName("is_deleted");
        });

        modelBuilder.Entity<TierCriterion>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("tier_criterion_pkey");

            entity.ToTable("tier_criterion");

            entity.HasIndex(e => e.Code, "uq_tier_criterion_code").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Code).HasMaxLength(50).HasColumnName("code");
            entity.Property(e => e.Name).HasMaxLength(200).HasColumnName("name");
            entity.Property(e => e.Metric).HasMaxLength(30).HasColumnName("metric");
            entity.Property(e => e.Threshold).HasPrecision(10, 2).HasColumnName("threshold");
            entity.Property(e => e.SortOrder).HasColumnName("sort_order");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
            entity.Property(e => e.IsDeleted).HasDefaultValue(false).HasColumnName("is_deleted");
        });

        modelBuilder.Entity<TierCriterionRequirement>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("tier_criterion_requirement_pkey");

            entity.ToTable("tier_criterion_requirement");

            entity.HasIndex(e => new { e.TierCriterionId, e.TierCode }, "uq_tier_criterion_requirement").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TierCriterionId).HasColumnName("tier_criterion_id");
            entity.Property(e => e.TierCode).HasMaxLength(20).HasColumnName("tier_code");
            entity.Property(e => e.Required).HasColumnName("required");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
            entity.Property(e => e.IsDeleted).HasDefaultValue(false).HasColumnName("is_deleted");

            entity.HasOne(e => e.TierCriterion).WithMany(c => c.Requirements)
                .HasForeignKey(e => e.TierCriterionId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_tier_criterion_requirement_criterion");
        });

        modelBuilder.Entity<RankingTierThreshold>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("ranking_tier_threshold_pkey");

            entity.ToTable("ranking_tier_threshold", table =>
            {
                table.HasCheckConstraint("ck_ranking_tier_threshold_min_score", "min_score >= 0");
                table.HasCheckConstraint("ck_ranking_tier_threshold_rank_order", "rank_order >= 1");
            });

            entity.HasIndex(e => e.TierCode, "uq_ranking_tier_threshold_code").IsUnique();

            entity.HasIndex(e => e.RankOrder, "uq_ranking_tier_threshold_order").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.TierCode)
                .HasMaxLength(10)
                .HasColumnName("tier_code");
            entity.Property(e => e.RankOrder).HasColumnName("rank_order");
            entity.Property(e => e.MinScore)
                .HasPrecision(18, 4)
                .HasColumnName("min_score");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
        });

        modelBuilder.Entity<Downgrade>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("downgrade_pkey");

            entity.ToTable("downgrade");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.TriggerSeverity)
                .HasColumnType("risk_event_severity")
                .HasColumnName("trigger_severity");
            entity.Property(e => e.CapTierCode)
                .HasMaxLength(10)
                .HasColumnName("cap_tier_code");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
        });

        modelBuilder.Entity<RankingPolicy>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("ranking_policy_pkey");

            entity.ToTable("ranking_policy", table =>
            {
                table.HasCheckConstraint("ck_ranking_policy_version", "version >= 1");
            });

            entity.HasIndex(e => e.Code, "uq_ranking_policy_code").IsUnique();
            entity.HasIndex(e => e.EvaluationPeriodId, "uq_ranking_policy_period").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Code).HasMaxLength(50).HasColumnName("code");
            entity.Property(e => e.Name).HasMaxLength(200).HasColumnName("name");
            entity.Property(e => e.Description).HasMaxLength(1000).HasColumnName("description");
            entity.Property(e => e.Version).HasDefaultValue(1).IsConcurrencyToken().HasColumnName("version");
            entity.Property(e => e.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(e => e.EvaluationPeriodId).HasColumnName("evaluation_period_id");
            entity.Property(e => e.PolicyJson).HasColumnType("jsonb").HasDefaultValue("{}").HasColumnName("policy_json");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
            entity.Property(e => e.IsDeleted).HasDefaultValue(false).HasColumnName("is_deleted");

            entity.HasOne(e => e.EvaluationPeriod)
                .WithMany()
                .HasForeignKey(e => e.EvaluationPeriodId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_ranking_policy_period");
        });

        modelBuilder.Entity<Role>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("role_pkey");

            entity.ToTable("role");

            entity.HasIndex(e => e.Code, "uq_role_code").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.Code)
                .HasMaxLength(50)
                .HasColumnName("code");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.Name)
                .HasMaxLength(150)
                .HasColumnName("name");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.Property(e => e.Status)
                .HasColumnType("record_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<RolePermissionAssignment>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("role_permission_pkey");

            entity.ToTable("role_permission");

            entity.HasIndex(e => e.PermissionId, "ix_role_permission_permission");

            entity.HasIndex(e => new { e.RoleId, e.PermissionId }, "uq_role_permission").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.PermissionId).HasColumnName("permission_id");
            entity.Property(e => e.RoleId).HasColumnName("role_id");
            entity.Property(e => e.Scope)
                .HasMaxLength(50)
                .HasDefaultValue("Own")
                .HasColumnName("scope");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Permission).WithMany(p => p.RolePermissions)
                .HasForeignKey(d => d.PermissionId)
                .HasConstraintName("fk_role_permission_permission");

            entity.HasOne(d => d.Role).WithMany(p => p.RolePermissions)
                .HasForeignKey(d => d.RoleId)
                .HasConstraintName("fk_role_permission_role");
        });

        modelBuilder.Entity<TargetPlanDraft>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("target_plan_draft_pkey");

            entity.ToTable("target_plan_draft", table =>
            {
                table.HasCheckConstraint("ck_target_plan_draft_year", "year >= 2000");
            });

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.BranchId).HasColumnName("branch_id");
            entity.Property(e => e.Year).HasColumnName("year");
            entity.Property(e => e.Name).HasMaxLength(120).IsRequired().HasColumnName("name");
            entity.Property(e => e.Payload).HasColumnType("jsonb").HasDefaultValueSql("'{}'::jsonb").HasColumnName("payload");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
            entity.Property(e => e.IsDeleted).HasDefaultValue(false).HasColumnName("is_deleted");

            entity.HasIndex(e => new { e.BranchId, e.Year }, "ix_target_plan_draft_branch_year");

            entity.HasOne(d => d.Branch).WithMany()
                .HasForeignKey(d => d.BranchId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_plan_draft_branch");
        });

        modelBuilder.Entity<TargetPlanVersion>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("target_plan_version_pkey");

            entity.ToTable("target_plan_version", table =>
            {
                table.HasCheckConstraint("ck_target_plan_version_year", "year >= 2000");
                table.HasCheckConstraint("ck_target_plan_version_number", "number >= 1");
                table.HasCheckConstraint(
                    "ck_target_plan_version_status",
                    "status IN ('DRAFT', 'PENDING_DM', 'APPLIED', 'SUPERSEDED')");
                table.HasCheckConstraint(
                    "ck_target_plan_version_reason_type",
                    "reason_type IN ('DOCUMENT', 'STAFFING', 'MARKET', 'CORRECTION', 'OTHER')");
            });

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.BranchId).HasColumnName("branch_id");
            entity.Property(e => e.Year).HasColumnName("year");
            entity.Property(e => e.Number).HasColumnName("number");
            entity.Property(e => e.Name).HasMaxLength(120).IsRequired().HasColumnName("name");
            entity.Property(e => e.Reason).HasMaxLength(500).HasColumnName("reason");
            entity.Property(e => e.ReasonType).HasMaxLength(20).HasColumnName("reason_type");
            entity.Property(e => e.DocumentNumber).HasMaxLength(50).HasColumnName("document_number");
            entity.Property(e => e.DocumentDate).HasColumnName("document_date");
            entity.Property(e => e.DocumentFileName).HasMaxLength(255).HasColumnName("document_file_name");
            entity.Property(e => e.DocumentFilePath).HasMaxLength(255).HasColumnName("document_file_path");
            entity.Property(e => e.DocumentFileSize).HasColumnName("document_file_size");
            entity.Property(e => e.Status).HasMaxLength(20).IsRequired().HasColumnName("status");
            entity.Property(e => e.AppliedAt).HasColumnName("applied_at");
            entity.Property(e => e.AppliedBy).HasColumnName("applied_by");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
            entity.Property(e => e.IsDeleted).HasDefaultValue(false).HasColumnName("is_deleted");

            entity.HasIndex(e => new { e.BranchId, e.Year, e.Number }, "uq_target_plan_version_branch_year_number").IsUnique();

            entity.HasOne(d => d.Branch).WithMany()
                .HasForeignKey(d => d.BranchId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_plan_version_branch");
        });

        modelBuilder.Entity<TargetChangeRequest>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("target_change_request_pkey");

            entity.ToTable("target_change_request", table =>
            {
                table.HasCheckConstraint("ck_target_change_request_kind", "kind IN ('MONTH', 'RATIO', 'SECONDARY')");
                table.HasCheckConstraint(
                    "ck_target_change_request_status",
                    "status IN ('PENDING', 'APPROVED', 'REJECTED', 'WITHDRAWN')");
                table.HasCheckConstraint(
                    "ck_target_change_request_rejected_note", "status <> 'REJECTED' OR decision_note IS NOT NULL");
            });

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.BranchId).HasColumnName("branch_id");
            entity.Property(e => e.DepartmentId).HasColumnName("department_id");
            entity.Property(e => e.Year).HasColumnName("year");
            entity.Property(e => e.Kind).HasMaxLength(20).IsRequired().HasColumnName("kind");
            entity.Property(e => e.KpiDefinitionId).HasColumnName("kpi_definition_id");
            entity.Property(e => e.EvaluationPeriodId).HasColumnName("evaluation_period_id");
            entity.Property(e => e.ReasonType).HasMaxLength(20).IsRequired().HasColumnName("reason_type");
            entity.Property(e => e.Reason).HasMaxLength(500).IsRequired().HasColumnName("reason");
            // two answers at once: the second finds the status changed
            entity.Property(e => e.Status).HasMaxLength(20).IsRequired().IsConcurrencyToken().HasColumnName("status");
            entity.Property(e => e.DecidedBy).HasColumnName("decided_by");
            entity.Property(e => e.DecidedAt).HasColumnName("decided_at");
            entity.Property(e => e.DecisionNote).HasMaxLength(500).HasColumnName("decision_note");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
            entity.Property(e => e.IsDeleted).HasDefaultValue(false).HasColumnName("is_deleted");

            entity.HasIndex(e => new { e.DepartmentId, e.KpiDefinitionId, e.EvaluationPeriodId }, "uq_target_change_request_pending")
                .IsUnique()
                .HasFilter("status = 'PENDING'");
            entity.HasIndex(e => new { e.BranchId, e.CreatedAt }, "ix_target_change_request_branch");

            entity.HasOne<Department>().WithMany()
                .HasForeignKey(d => d.BranchId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_change_request_branch");
            entity.HasOne(d => d.Department).WithMany()
                .HasForeignKey(d => d.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_change_request_department");
            entity.HasOne(d => d.KpiDefinition).WithMany()
                .HasForeignKey(d => d.KpiDefinitionId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_change_request_kpi");
            entity.HasOne(d => d.EvaluationPeriod).WithMany()
                .HasForeignKey(d => d.EvaluationPeriodId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_change_request_period");
        });

        modelBuilder.Entity<TargetChangeRequestLine>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("target_change_request_line_pkey");

            entity.ToTable("target_change_request_line");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.RequestId).HasColumnName("request_id");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.OldValue).HasPrecision(18, 4).HasColumnName("old_value");
            entity.Property(e => e.NewValue).HasPrecision(18, 4).HasColumnName("new_value");

            entity.HasIndex(e => new { e.RequestId, e.EmployeeId }, "uq_target_change_request_line").IsUnique();

            entity.HasOne(d => d.Request).WithMany(p => p.Lines)
                .HasForeignKey(d => d.RequestId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_target_change_request_line_request");
            entity.HasOne(d => d.Employee).WithMany()
                .HasForeignKey(d => d.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_change_request_line_employee");
        });

        modelBuilder.Entity<TargetPlanVersionLine>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("target_plan_version_line_pkey");

            entity.ToTable("target_plan_version_line");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.VersionId).HasColumnName("version_id");
            entity.Property(e => e.KpiDefinitionId).HasColumnName("kpi_definition_id");
            entity.Property(e => e.DepartmentId).HasColumnName("department_id");
            entity.Property(e => e.EvaluationPeriodId).HasColumnName("evaluation_period_id");
            entity.Property(e => e.TargetValue).HasPrecision(18, 4).HasColumnName("target_value");

            entity.HasIndex(
                    e => new { e.VersionId, e.KpiDefinitionId, e.DepartmentId, e.EvaluationPeriodId },
                    "uq_target_plan_version_line")
                .IsUnique()
                .AreNullsDistinct(false);

            entity.HasOne(d => d.Version).WithMany(p => p.Lines)
                .HasForeignKey(d => d.VersionId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_target_plan_version_line_version");
            entity.HasOne<KpiDefinition>().WithMany()
                .HasForeignKey(d => d.KpiDefinitionId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_plan_version_line_kpi");
            entity.HasOne<Department>().WithMany()
                .HasForeignKey(d => d.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_plan_version_line_department");
            entity.HasOne<EvaluationPeriod>().WithMany()
                .HasForeignKey(d => d.EvaluationPeriodId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_plan_version_line_period");
        });

        modelBuilder.Entity<TargetPlanVersionDepartment>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("target_plan_version_department_pkey");

            entity.ToTable("target_plan_version_department", table =>
                table.HasCheckConstraint("ck_target_plan_version_department_status", "status IN ('WAITING', 'CONFIRMED')"));

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.VersionId).HasColumnName("version_id");
            entity.Property(e => e.DepartmentId).HasColumnName("department_id");
            entity.Property(e => e.Status).HasMaxLength(20).IsRequired().HasColumnName("status");
            entity.Property(e => e.ConfirmedAt).HasColumnName("confirmed_at");
            entity.Property(e => e.ConfirmedBy).HasColumnName("confirmed_by");

            entity.HasIndex(e => new { e.VersionId, e.DepartmentId }, "uq_target_plan_version_department").IsUnique();

            entity.HasOne(d => d.Version).WithMany(p => p.Departments)
                .HasForeignKey(d => d.VersionId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_target_plan_version_department_version");
            entity.HasOne<Department>().WithMany()
                .HasForeignKey(d => d.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_plan_version_department_department");
        });

        modelBuilder.Entity<TargetPlanVersionEmployeeLine>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("target_plan_version_employee_line_pkey");

            entity.ToTable("target_plan_version_employee_line");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.VersionId).HasColumnName("version_id");
            entity.Property(e => e.DepartmentId).HasColumnName("department_id");
            entity.Property(e => e.KpiDefinitionId).HasColumnName("kpi_definition_id");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.EvaluationPeriodId).HasColumnName("evaluation_period_id");
            entity.Property(e => e.TargetValue).HasPrecision(18, 4).HasColumnName("target_value");
            entity.Property(e => e.CurrentValue).HasPrecision(18, 4).HasColumnName("current_value");

            entity.HasIndex(
                    e => new { e.VersionId, e.KpiDefinitionId, e.EmployeeId, e.EvaluationPeriodId },
                    "uq_target_plan_version_employee_line")
                .IsUnique();
            entity.HasIndex(e => new { e.VersionId, e.DepartmentId }, "ix_target_plan_version_employee_line_department");

            entity.HasOne(d => d.Version).WithMany(p => p.EmployeeLines)
                .HasForeignKey(d => d.VersionId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_target_plan_version_employee_line_version");
            entity.HasOne<Department>().WithMany()
                .HasForeignKey(d => d.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_plan_version_employee_line_department");
            entity.HasOne<KpiDefinition>().WithMany()
                .HasForeignKey(d => d.KpiDefinitionId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_plan_version_employee_line_kpi");
            entity.HasOne<Employee>().WithMany()
                .HasForeignKey(d => d.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_plan_version_employee_line_employee");
            entity.HasOne<EvaluationPeriod>().WithMany()
                .HasForeignKey(d => d.EvaluationPeriodId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_plan_version_employee_line_period");
        });

        modelBuilder.Entity<EmployeePlanDraft>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("employee_plan_draft_pkey");

            entity.ToTable("employee_plan_draft", table =>
            {
                table.HasCheckConstraint("ck_employee_plan_draft_year", "year >= 2000");
            });

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.DepartmentId).HasColumnName("department_id");
            entity.Property(e => e.Year).HasColumnName("year");
            entity.Property(e => e.Name).HasMaxLength(120).IsRequired().HasColumnName("name");
            entity.Property(e => e.Payload).HasColumnType("jsonb").HasDefaultValueSql("'{}'::jsonb").HasColumnName("payload");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
            entity.Property(e => e.IsDeleted).HasDefaultValue(false).HasColumnName("is_deleted");

            entity.HasIndex(e => new { e.DepartmentId, e.Year }, "ix_employee_plan_draft_department_year");

            entity.HasOne(d => d.Department).WithMany()
                .HasForeignKey(d => d.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_employee_plan_draft_department");
        });

        modelBuilder.Entity<TargetAssignment>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("target_assignment_pkey");

            entity.ToTable("target_assignment", table =>
            {
                table.HasCheckConstraint("ck_target_assignment_owner_xor", "(department_id IS NOT NULL) <> (employee_id IS NOT NULL)");
                table.HasCheckConstraint("ck_target_assignment_version", "version > 0");
                table.HasCheckConstraint("ck_target_assignment_value", "target_value >= 0");
                table.HasCheckConstraint("ck_target_assignment_approval", "(status IN ('ACTIVE', 'SUPERSEDED', 'CLOSED') AND approved_at IS NOT NULL)\r\n            OR status = 'DRAFT'");
                table.HasCheckConstraint("ck_target_assignment_approved_by_time", "approved_at IS NULL OR approved_at >= created_at");
                table.HasCheckConstraint("ck_target_assignment_assigned_time", "assigned_at IS NULL OR assigned_at >= created_at");
                table.HasCheckConstraint("ck_target_assignment_effective_range", "effective_to IS NULL OR effective_to >= effective_from");
                table.HasCheckConstraint("ck_target_assignment_kind", "target_kind IN ('PRIMARY', 'SECONDARY')");
            });

            // Existing queries keep seeing the primary targets only; secondary ones are read with IgnoreQueryFilters.
            entity.HasQueryFilter(e => e.TargetKind == TargetKinds.Primary);

            entity.HasIndex(e => e.BusinessObjectiveId, "ix_target_assignment_objective");

            entity.HasIndex(e => e.KpiDefinitionId, "ix_target_assignment_kpi");

            entity.HasIndex(e => e.ParentAssignmentId, "ix_target_assignment_parent");

            entity.HasIndex(e => e.EvaluationPeriodId, "ix_target_assignment_period");

            entity.HasIndex(e => new { e.KpiDefinitionId, e.DepartmentId, e.EvaluationPeriodId, e.TargetKind }, "uq_target_assignment_active_department")
                .IsUnique()
                .HasFilter("((department_id IS NOT NULL) AND (status = 'ACTIVE'::target_assignment_status))");

            // one target per KPI and period under each department: who changes departments keeps the old one
            entity.HasIndex(e => new { e.KpiDefinitionId, e.EmployeeId, e.EvaluationPeriodId, e.TargetKind, e.ParentAssignmentId }, "uq_target_assignment_active_employee")
                .IsUnique()
                .AreNullsDistinct(false)
                .HasFilter("((employee_id IS NOT NULL) AND (status = 'ACTIVE'::target_assignment_status))");

            entity.HasIndex(e => new { e.KpiDefinitionId, e.DepartmentId, e.EvaluationPeriodId, e.Version, e.TargetKind }, "uq_target_assignment_version_department")
                .IsUnique()
                .HasFilter("(department_id IS NOT NULL)");

            entity.HasIndex(e => new { e.KpiDefinitionId, e.EmployeeId, e.EvaluationPeriodId, e.Version, e.TargetKind, e.ParentAssignmentId }, "uq_target_assignment_version_employee")
                .IsUnique()
                .AreNullsDistinct(false)
                .HasFilter("(employee_id IS NOT NULL)");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.ApprovedAt).HasColumnName("approved_at");
            entity.Property(e => e.AssignedAt).HasColumnName("assigned_at");
            entity.Property(e => e.BusinessObjectiveId).HasColumnName("business_objective_id");
            entity.Property(e => e.ChangeReason).HasColumnName("change_reason");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.DepartmentId).HasColumnName("department_id");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.EvaluationPeriodId).HasColumnName("evaluation_period_id");
            entity.Property(e => e.KpiDefinitionId).HasColumnName("kpi_definition_id");
            entity.Property(e => e.ParentAssignmentId).HasColumnName("parent_assignment_id");
            entity.Property(e => e.TargetValue)
                .HasPrecision(18, 4)
                .HasColumnName("target_value");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.Version)
                .HasDefaultValue(1)
                .HasColumnName("version");

            entity.HasOne(d => d.BusinessObjective).WithMany(p => p.TargetAssignments)
                .HasForeignKey(d => d.BusinessObjectiveId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_assignment_objective");

            entity.HasOne(d => d.Department).WithMany(p => p.TargetAssignments)
                .HasForeignKey(d => d.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_assignment_department");

            entity.HasOne(d => d.Employee).WithMany(p => p.TargetAssignmentEmployees)
                .HasForeignKey(d => d.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_assignment_employee");

            entity.HasOne(d => d.EvaluationPeriod).WithMany(p => p.TargetAssignments)
                .HasForeignKey(d => d.EvaluationPeriodId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_assignment_period");

            entity.HasOne(d => d.KpiDefinition).WithMany(p => p.TargetAssignments)
                .HasForeignKey(d => d.KpiDefinitionId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_assignment_kpi");

            entity.HasOne(d => d.ParentAssignment).WithMany(p => p.InverseParentAssignment)
                .HasForeignKey(d => d.ParentAssignmentId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_assignment_parent");

            entity.Property(e => e.EffectiveFrom).HasColumnName("effective_from");
            entity.Property(e => e.EffectiveTo).HasColumnName("effective_to");
            entity.Property(e => e.PreviousVersionId).HasColumnName("previous_version_id");
            entity.Property(e => e.ChangedByEmployeeId).HasColumnName("changed_by_employee_id");
            entity.Property(e => e.ValueSource)
                .HasMaxLength(16)
                .HasColumnName("value_source");
            entity.Property(e => e.TargetKind)
                .HasMaxLength(10)
                .HasDefaultValue(TargetKinds.Primary)
                .HasColumnName("target_kind");

            // No database FK for PreviousVersionId (self-referencing): see the doc comment on the property.
            entity.HasIndex(e => e.PreviousVersionId, "ix_target_assignment_previous_version");

            entity.HasOne(d => d.ChangedByEmployee).WithMany()
                .HasForeignKey(d => d.ChangedByEmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_assignment_changed_by");

            entity.Property(e => e.Status)
                .HasColumnType("target_assignment_status")
                .HasColumnName("status");

            entity.Property(e => e.SplitDimension)
                .HasColumnType("target_split_dimension")
                .HasColumnName("split_dimension");
        });

        modelBuilder.Entity<TargetAssignmentFeedback>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("target_assignment_feedback_pkey");

            entity.ToTable("target_assignment_feedback", table =>
            {
                table.HasCheckConstraint("ck_target_assignment_feedback_comment_len", "comment IS NULL OR char_length(comment) <= 500");
                table.HasCheckConstraint("ck_target_assignment_feedback_reply_len", "reply IS NULL OR char_length(reply) <= 500");
                table.HasCheckConstraint("ck_target_assignment_feedback_replied_by_time", "(replied_by IS NULL) = (replied_at IS NULL)");
            });

            entity.HasIndex(e => e.TargetAssignmentId, "ix_target_assignment_feedback_target");
            entity.HasIndex(e => e.EmployeeId, "ix_target_assignment_feedback_employee");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.TargetAssignmentId).HasColumnName("target_assignment_id");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.Comment)
                .HasMaxLength(500)
                .HasColumnName("comment");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.Type)
                .HasColumnType("target_assignment_feedback_type")
                .HasColumnName("type");
            entity.Property(e => e.ProposedYear).HasPrecision(18, 4).HasColumnName("proposed_year");
            entity.Property(e => e.ProposedQ1).HasPrecision(18, 4).HasColumnName("proposed_q1");
            entity.Property(e => e.ProposedQ2).HasPrecision(18, 4).HasColumnName("proposed_q2");
            entity.Property(e => e.ProposedQ3).HasPrecision(18, 4).HasColumnName("proposed_q3");
            entity.Property(e => e.ProposedQ4).HasPrecision(18, 4).HasColumnName("proposed_q4");
            entity.Property(e => e.Reply).HasMaxLength(500).HasColumnName("reply");
            entity.Property(e => e.RepliedBy).HasColumnName("replied_by");
            entity.Property(e => e.RepliedAt).HasColumnName("replied_at");

            entity.HasOne(d => d.TargetAssignment)
                .WithMany()
                .HasForeignKey(d => d.TargetAssignmentId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_target_assignment_feedback_target");

            entity.HasOne(d => d.Employee)
                .WithMany()
                .HasForeignKey(d => d.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_assignment_feedback_employee");

            entity.HasOne<Employee>()
                .WithMany()
                .HasForeignKey(d => d.RepliedBy)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_assignment_feedback_replied_by");
        });

        modelBuilder.Entity<EmployeeTargetAck>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("employee_target_ack_pkey");

            entity.ToTable("employee_target_ack", table =>
            {
                table.HasCheckConstraint("ck_employee_target_ack_status", "status IN ('PENDING', 'CONFIRMED', 'RECONFIRM')");
            });

            entity.HasIndex(e => new { e.EmployeeId, e.Year }, "uq_employee_target_ack_employee_year").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.Year).HasColumnName("year");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasColumnName("status");
            entity.Property(e => e.ConfirmedAt).HasColumnName("confirmed_at");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Employee)
                .WithMany()
                .HasForeignKey(d => d.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_employee_target_ack_employee");
        });

        modelBuilder.Entity<TargetChangeLog>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("target_change_log_pkey");

            entity.ToTable("target_change_log", table =>
            {
                table.HasCheckConstraint("ck_target_change_log_action",
                    "action IN ('SUGGEST', 'MANUAL', 'PUBLISH', 'ADJUST', 'FEEDBACK', 'REPLY')");
                table.HasCheckConstraint("ck_target_change_log_tier", "tier IN (1, 2, 3)");
            });

            entity.HasIndex(e => e.KpiDefinitionId, "ix_target_change_log_kpi");
            entity.HasIndex(e => new { e.EmployeeId, e.Year }, "ix_target_change_log_employee_year");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.ActorId).HasColumnName("actor_id");
            entity.Property(e => e.OccurredAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("occurred_at");
            entity.Property(e => e.Action).HasMaxLength(20).HasColumnName("action");
            entity.Property(e => e.Tier).HasColumnName("tier");
            entity.Property(e => e.KpiDefinitionId).HasColumnName("kpi_definition_id");
            entity.Property(e => e.Unit).HasMaxLength(50).HasColumnName("unit");
            entity.Property(e => e.Period).HasMaxLength(10).HasColumnName("period");
            entity.Property(e => e.OldValue).HasPrecision(18, 4).HasColumnName("old_value");
            entity.Property(e => e.NewValue).HasPrecision(18, 4).HasColumnName("new_value");
            entity.Property(e => e.Basis).HasMaxLength(50).HasColumnName("basis");
            entity.Property(e => e.RoundingStep).HasPrecision(18, 4).HasColumnName("rounding_step");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.DepartmentId).HasColumnName("department_id");
            entity.Property(e => e.Year).HasColumnName("year");
            entity.Property(e => e.ScopeJson).HasColumnType("jsonb").HasColumnName("scope_json");

            entity.HasOne(d => d.KpiDefinition)
                .WithMany()
                .HasForeignKey(d => d.KpiDefinitionId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_change_log_kpi");

            entity.HasOne(d => d.Employee)
                .WithMany()
                .HasForeignKey(d => d.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_change_log_employee");

            entity.HasOne(d => d.Department)
                .WithMany()
                .HasForeignKey(d => d.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_target_change_log_department");
        });

        modelBuilder.Entity<TaskHandover>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("task_handover_pkey");

            entity.ToTable("task_handover", table =>
            {
                table.HasCheckConstraint("ck_task_handover_distinct", "from_employee_id <> to_employee_id");
                table.HasCheckConstraint("ck_task_handover_accepted_at", "accepted_at IS NULL OR accepted_at >= handover_at");
                table.HasCheckConstraint("ck_task_handover_referrer_share", "referrer_share_percent >= 0 AND referrer_share_percent <= 100");
                table.HasCheckConstraint("ck_task_handover_escalation", "(escalated_at IS NULL) = (escalated_to_employee_id IS NULL)");
            });

            // Optimistic concurrency: stops two decisions (accept/reject) on the same pending handover both succeeding.
            entity.Property<uint>("xmin").IsRowVersion();

            entity.HasIndex(e => e.WorkId, "ix_task_handover_work");

            entity.HasIndex(e => e.WorkId, "ux_task_handover_pending_work")
                .IsUnique()
                .HasFilter("(status = 'PENDING'::handover_status)");

            entity.HasIndex(e => e.ApprovedBy, "ix_task_handover_approved_by");

            entity.HasIndex(e => e.EscalatedToEmployeeId, "ix_task_handover_escalated_to");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.AcceptedAt).HasColumnName("accepted_at");
            entity.Property(e => e.ApprovedBy).HasColumnName("approved_by");
            entity.Property(e => e.EscalatedAt).HasColumnName("escalated_at");
            entity.Property(e => e.EscalatedToEmployeeId).HasColumnName("escalated_to_employee_id");
            entity.Property(e => e.FromEmployeeId).HasColumnName("from_employee_id");
            entity.Property(e => e.HandoverAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("handover_at");
            entity.Property(e => e.Reason).HasColumnName("reason");
            entity.Property(e => e.ReferrerSharePercent)
                .HasPrecision(7, 4)
                .HasDefaultValue(TaskHandover.DefaultReferrerSharePercent)
                // 0 is a valid share (recipient gets 100%): without a sentinel EF treats the CLR default 0 as "unset"
                // and lets the column default (30) apply instead.
                .HasSentinel(-1m)
                .HasColumnName("referrer_share_percent");
            entity.Property(e => e.ToEmployeeId).HasColumnName("to_employee_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.WorkId).HasColumnName("work_id");

            entity.HasOne(d => d.ApprovedByNavigation).WithMany(p => p.TaskHandoverApprovedByNavigations)
                .HasForeignKey(d => d.ApprovedBy)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_task_handover_approved_by");

            entity.HasOne<Employee>().WithMany()
                .HasForeignKey(d => d.EscalatedToEmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_task_handover_escalated_to");

            entity.HasOne(d => d.FromEmployee).WithMany(p => p.TaskHandoverFromEmployees)
                .HasForeignKey(d => d.FromEmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_task_handover_from_employee");

            entity.HasOne(d => d.ToEmployee).WithMany(p => p.TaskHandoverToEmployees)
                .HasForeignKey(d => d.ToEmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_task_handover_to_employee");

            entity.HasOne(d => d.Work).WithMany(p => p.TaskHandovers)
                .HasForeignKey(d => d.WorkId)
                .HasConstraintName("fk_task_handover_work");

            entity.Property(e => e.Status)
                .HasColumnType("handover_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<UserRole>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("user_role_pkey");

            entity.ToTable("user_role");

            entity.HasIndex(e => e.RoleId, "ix_user_role_role");

            entity.HasIndex(e => new { e.AccountId, e.RoleId }, "uq_user_role").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.AccountId).HasColumnName("account_id");
            entity.Property(e => e.RoleId).HasColumnName("role_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Account).WithMany(p => p.UserRoles)
                .HasForeignKey(d => d.AccountId)
                .HasConstraintName("fk_user_role_account");

            entity.HasOne(d => d.Role).WithMany(p => p.UserRoles)
                .HasForeignKey(d => d.RoleId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_user_role_role");
        });

        modelBuilder.Entity<Verification>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("verification_pkey");

            entity.ToTable("verification", table =>
            {
                table.HasCheckConstraint("ck_verification_round", "round_no > 0");
                table.HasCheckConstraint("ck_verification_time", "(decision = 'PENDING' AND verified_at IS NULL)\r\n            OR\r\n            (decision <> 'PENDING' AND verified_at IS NOT NULL)");
            });

            entity.HasIndex(e => e.ResultSubmissionId, "ix_verification_submission");

            entity.HasIndex(e => new { e.ResultSubmissionId, e.RoundNo }, "uq_verification_round").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.Comment).HasColumnName("comment");
            entity.Property(e => e.ResultSubmissionId).HasColumnName("result_submission_id");
            entity.Property(e => e.RoundNo)
                .HasDefaultValue(1)
                .HasColumnName("round_no");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.VerifiedAt).HasColumnName("verified_at");
            entity.Property(e => e.VerifierEmployeeId).HasColumnName("verifier_employee_id");

            entity.HasOne(d => d.ResultSubmission).WithMany(p => p.Verifications)
                .HasForeignKey(d => d.ResultSubmissionId)
                .HasConstraintName("fk_verification_submission");

            entity.HasOne(d => d.VerifierEmployee).WithMany(p => p.Verifications)
                .HasForeignKey(d => d.VerifierEmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_verification_verifier");

            entity.Property(e => e.Decision)
                .HasColumnType("verification_decision")
                .HasColumnName("decision");
        });

        modelBuilder.Entity<VerifiedWorkResult>(entity =>
        {
            entity.HasIndex(e => e.Status, "ix_verified_work_result_status");

            entity.HasKey(e => e.Id).HasName("verified_work_result_pkey");

            entity.ToTable("verified_work_result", table =>
            {
                table.HasCheckConstraint("ck_verified_work_result_invalidated_at", "(status = 'VALID' AND invalidated_at IS NULL)\r\n            OR\r\n            (status = 'INVALID' AND invalidated_at IS NOT NULL)");
            });

            entity.HasIndex(e => e.VerificationId, "uq_verified_work_result_verification").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.InvalidatedAt).HasColumnName("invalidated_at");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.VerificationId).HasColumnName("verification_id");
            entity.Property(e => e.WorkTransactionId).HasColumnName("work_transaction_id");
            entity.HasIndex(e => e.WorkTransactionId, "uq_verified_work_result_work_transaction").IsUnique();
            entity.HasOne(d => d.WorkTransaction).WithMany().HasForeignKey(d => d.WorkTransactionId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_verified_work_result_work_transaction");
            entity.Property(e => e.VerifiedAt).HasColumnName("verified_at");

            entity.HasOne(d => d.Verification).WithOne(p => p.VerifiedWorkResult)
                .HasForeignKey<VerifiedWorkResult>(d => d.VerificationId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_verified_work_result_verification");

            entity.Property(e => e.Status)
                .HasColumnType("verified_result_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<Work>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("work_pkey");

            entity.ToTable("work", table =>
            {
                table.HasCheckConstraint("ck_work_estimated_hours", "estimated_hours IS NULL OR estimated_hours >= 0");
                table.HasCheckConstraint("ck_work_planned_dates", "planned_end_date IS NULL OR planned_start_date IS NULL OR planned_end_date >= planned_start_date");
                table.HasCheckConstraint("ck_work_no_self_parent", "parent_work_id IS NULL OR parent_work_id <> id");
                table.HasCheckConstraint("ck_work_target_value", "target_value IS NULL OR target_value >= 0");
            });

            entity.HasIndex(e => e.AssigneeEmployeeId, "ix_work_assignee");

            entity.HasIndex(e => e.BusinessCampaignId, "ix_work_campaign");

            entity.HasIndex(e => e.CreatedBy, "ix_work_created_by");

            entity.HasIndex(e => e.ParentWorkId, "ix_work_parent");

            entity.HasIndex(e => e.WorkTypeId, "ix_work_work_type");

            entity.HasIndex(e => e.Code, "uq_work_code").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.AssigneeEmployeeId).HasColumnName("assignee_employee_id");
            entity.Property(e => e.AssignedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("assigned_at");
            entity.Property(e => e.BusinessCampaignId).HasColumnName("business_campaign_id");
            entity.Property(e => e.Code)
                .HasMaxLength(50)
                .HasColumnName("code");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.CustomerCif)
                .HasMaxLength(50)
                .HasColumnName("customer_cif");
            entity.Property(e => e.CustomerName)
                .HasMaxLength(200)
                .HasColumnName("customer_name");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.EstimatedHours)
                .HasPrecision(10, 2)
                .HasColumnName("estimated_hours");
            entity.Property(e => e.ParentWorkId).HasColumnName("parent_work_id");
            entity.Property(e => e.PlannedEndDate).HasColumnName("planned_end_date");
            entity.Property(e => e.PlannedStartDate).HasColumnName("planned_start_date");
            entity.Property(e => e.TargetValue)
                .HasPrecision(18, 4)
                .HasColumnName("target_value");
            entity.Property(e => e.Title)
                .HasMaxLength(255)
                .HasColumnName("title");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.WorkTypeId).HasColumnName("work_type_id");

            entity.HasOne(d => d.AssigneeEmployee).WithMany(p => p.Works)
                .HasForeignKey(d => d.AssigneeEmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_work_assignee");

            entity.HasOne(d => d.BusinessCampaign).WithMany(p => p.Works)
                .HasForeignKey(d => d.BusinessCampaignId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_work_campaign");

            entity.HasOne(d => d.CreatedByNavigation).WithMany(p => p.WorkCreatedByNavigations)
                .HasForeignKey(d => d.CreatedBy)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_work_created_by");

            entity.HasOne(d => d.ParentWork).WithMany(p => p.InverseParentWork)
                .HasForeignKey(d => d.ParentWorkId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_work_parent");

            entity.HasOne(d => d.WorkType).WithMany(p => p.Works)
                .HasForeignKey(d => d.WorkTypeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_work_work_type");

            entity.Property(e => e.Priority)
                .HasColumnType("work_priority")
                .HasColumnName("priority");

            entity.Property(e => e.Status)
                .HasColumnType("work_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<WorkResultItem>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("work_result_item_pkey");

            entity.ToTable("work_result_item", table =>
            {
                table.HasCheckConstraint("ck_work_result_item_denominator", "denominator IS NULL OR denominator > 0");
                table.HasCheckConstraint("ck_work_result_item_multiplier_applied", "multiplier_applied > 0");
            });

            entity.HasIndex(e => e.ActualProgressId, "ix_work_result_item_progress");

            entity.HasIndex(e => e.EmployeeId, "ix_work_result_item_employee");

            entity.HasIndex(e => e.VerifiedWorkResultId, "ix_work_result_item_result");

            entity.HasIndex(e => new { e.VerifiedWorkResultId, e.ActualProgressId, e.EmployeeId }, "uq_work_result_item_progress_employee").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.ActualProgressId).HasColumnName("actual_progress_id");
            entity.Property(e => e.Denominator)
                .HasPrecision(18, 4)
                .HasColumnName("denominator");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.Value)
                .HasPrecision(18, 4)
                .HasColumnName("value");
            entity.Property(e => e.RawValue)
                .HasPrecision(18, 4)
                .HasColumnName("raw_value");
            entity.Property(e => e.MultiplierApplied)
                .HasPrecision(18, 10)
                .HasDefaultValue(1.0m)
                .HasColumnName("multiplier_applied");
            entity.Property(e => e.VerifiedWorkResultId).HasColumnName("verified_work_result_id");

            entity.HasOne(d => d.ActualProgress).WithMany(p => p.WorkResultItems)
                .HasForeignKey(d => d.ActualProgressId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_work_result_item_progress");

            entity.HasOne(d => d.Employee).WithMany(p => p.WorkResultItems)
                .HasForeignKey(d => d.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_work_result_item_employee");

            entity.HasOne(d => d.VerifiedWorkResult).WithMany(p => p.WorkResultItems)
                .HasForeignKey(d => d.VerifiedWorkResultId)
                .HasConstraintName("fk_work_result_item_verified_result");
        });

        modelBuilder.Entity<WorkType>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("work_type_pkey");

            entity.ToTable("work_type");

            entity.HasIndex(e => e.Code, "uq_work_type_code").IsUnique();

            entity.HasIndex(e => e.ProductCode, "uq_work_type_product_code")
                .IsUnique()
                .HasFilter("product_code IS NOT NULL");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.Code)
                .HasMaxLength(50)
                .HasColumnName("code");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.ProductCode)
                .HasMaxLength(50)
                .HasColumnName("product_code");
            entity.Property(e => e.Name)
                .HasMaxLength(200)
                .HasColumnName("name");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.Property(e => e.Status)
                .HasColumnType("record_status")
                .HasColumnName("status");
        });

        modelBuilder.Entity<WorkTypeKpi>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("work_type_kpi_pkey");

            entity.ToTable("work_type_kpi", table =>
            {
                table.HasCheckConstraint("ck_work_type_kpi_dates", "effective_to IS NULL OR effective_to >= effective_from");
                table.HasCheckConstraint("ck_work_type_kpi_multiplier", "multiplier > 0 AND multiplier <= 10");
            });

            entity.HasIndex(e => new { e.WorkTypeId, e.KpiDefinitionId, e.EffectiveFrom }, "uq_work_type_kpi_effective").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.EffectiveFrom)
                .HasDefaultValueSql("CURRENT_DATE")
                .HasColumnName("effective_from");
            entity.Property(e => e.EffectiveTo).HasColumnName("effective_to");
            entity.Property(e => e.IsRequired)
                .HasDefaultValue(false)
                .HasColumnName("is_required");
            entity.Property(e => e.Multiplier)
                .HasPrecision(6, 4)
                .HasDefaultValue(1.0m)
                .HasColumnName("multiplier");
            entity.Property(e => e.KpiDefinitionId).HasColumnName("kpi_definition_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.WorkTypeId).HasColumnName("work_type_id");

            entity.HasOne(d => d.KpiDefinition).WithMany(p => p.WorkTypeKpis)
                .HasForeignKey(d => d.KpiDefinitionId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_work_type_kpi_kpi");

            entity.HasOne(d => d.WorkType).WithMany(p => p.WorkTypeKpis)
                .HasForeignKey(d => d.WorkTypeId)
                .HasConstraintName("fk_work_type_kpi_work_type");
        });

        ConfigureNotifications(modelBuilder);
        ConfigureWorkDetail(modelBuilder);
        ConfigureKpiCatalog(modelBuilder);
        ConfigureKpiCalculationHistory(modelBuilder);
        ConfigureKpiCalculationPhase3(modelBuilder);
        ConfigureWorkTypeMultiplierRequests(modelBuilder);
        ConfigureQualityAssurance(modelBuilder);
        ConfigureRiskEventScreens(modelBuilder);
        ConfigureServiceRatings(modelBuilder);
        modelBuilder.Entity<ImportBatch>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("import_batch_pkey");
            entity.ToTable("import_batch", t => t.HasCheckConstraint("ck_import_batch_coverage",
                "(data_complete_through IS NULL) = (covered_department_id IS NULL)"));
            entity.HasIndex(e => new { e.FileType, e.ImportedAt }, "ix_import_batch_file_type");
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.FileType)
                .HasConversion(PgNameConverter<ImportFileType>())
                .HasMaxLength(20)
                .HasDefaultValue(ImportFileType.Transaction)
                .HasColumnName("file_type");
            entity.Property(e => e.FileName).HasMaxLength(255).HasColumnName("file_name");
            entity.Property(e => e.TotalRows).HasColumnName("total_rows");
            entity.Property(e => e.ImportedRows).HasColumnName("imported_rows");
            entity.Property(e => e.DuplicateRows).HasColumnName("duplicate_rows");
            entity.Property(e => e.ErrorRows).HasColumnName("error_rows");
            entity.Property(e => e.ImportedBy).HasColumnName("imported_by");
            entity.Property(e => e.ImportedAt).HasColumnName("imported_at");
            entity.Property(e => e.DataCompleteThrough).HasColumnName("data_complete_through");
            entity.Property(e => e.CoveredDepartmentId).HasColumnName("covered_department_id");
            entity.HasIndex(e => e.CoveredDepartmentId, "ix_import_batch_covered_department");
            entity.HasOne(e => e.CoveredDepartment).WithMany().HasForeignKey(e => e.CoveredDepartmentId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_import_batch_covered_department");
        });

        modelBuilder.Entity<ImportBatchError>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("import_batch_error_pkey");
            entity.ToTable("import_batch_error");
            entity.HasIndex(e => new { e.ImportBatchId, e.RowNumber }, "ix_import_batch_error_batch_row");
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.ImportBatchId).HasColumnName("import_batch_id");
            entity.Property(e => e.RowNumber).HasColumnName("row_number");
            entity.Property(e => e.Field).HasMaxLength(50).HasColumnName("field");
            entity.Property(e => e.Code).HasMaxLength(50).HasColumnName("code");
            entity.Property(e => e.Message).HasMaxLength(500).HasColumnName("message");
            entity.HasOne(e => e.ImportBatch).WithMany(b => b.Errors).HasForeignKey(e => e.ImportBatchId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_import_batch_error_batch");
        });

        modelBuilder.Entity<ImportedTransaction>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("imported_transaction_pkey");
            entity.ToTable("imported_transaction");
            entity.HasIndex(e => e.TransactionCode, "uq_imported_transaction_code").IsUnique();
            entity.HasIndex(e => e.ImportBatchId, "ix_imported_transaction_batch");
            entity.HasIndex(e => e.EmployeeId, "ix_imported_transaction_employee");
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.ImportBatchId).HasColumnName("import_batch_id");
            entity.Property(e => e.TransactionCode).HasMaxLength(100).HasColumnName("transaction_code");
            entity.Property(e => e.CustomerCode).HasMaxLength(50).HasColumnName("customer_code");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.ProductCode).HasMaxLength(100).HasColumnName("product_code");
            entity.Property(e => e.TransactionDate).HasColumnName("transaction_date");
            entity.Property(e => e.Amount).HasPrecision(18, 4).HasColumnName("amount");
            entity.Property(e => e.Denominator).HasPrecision(18, 4).HasColumnName("denominator");
            entity.Property(e => e.ReferEmployeeCode).HasMaxLength(50).HasColumnName("refer_employee_code");
            entity.HasOne(e => e.ImportBatch).WithMany(b => b.Transactions).HasForeignKey(e => e.ImportBatchId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_imported_transaction_batch");
            entity.HasOne(e => e.Employee).WithMany().HasForeignKey(e => e.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_imported_transaction_employee");
        });

        modelBuilder.Entity<WorkTransaction>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("work_transaction_pkey");
            entity.ToTable("work_transaction", table => table.HasCheckConstraint("ck_work_transaction_status", "status IN ('IN_REVIEW','MATCHED','NOT_MATCHED')"));
            entity.HasIndex(e => e.TransactionCode, "uq_work_transaction_code").IsUnique();
            entity.HasIndex(e => e.WorkId, "ix_work_transaction_work");
            entity.HasIndex(e => e.ImportedTransactionId, "uq_work_transaction_imported").IsUnique();
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.WorkId).HasColumnName("work_id");
            entity.Property(e => e.TransactionCode).HasMaxLength(100).HasColumnName("transaction_code");
            entity.Property(e => e.Status).HasMaxLength(20).HasColumnName("status");
            entity.Property(e => e.Reason).HasMaxLength(100).HasColumnName("reason");
            entity.Property(e => e.ImportedTransactionId).HasColumnName("imported_transaction_id");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.HasOne(e => e.Work).WithMany().HasForeignKey(e => e.WorkId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_work_transaction_work");
            entity.HasOne(e => e.ImportedTransaction).WithMany().HasForeignKey(e => e.ImportedTransactionId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_work_transaction_imported");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    /// <summary>Maps an enum to its <c>[PgName]</c> text, so the stored values stay the UPPER_SNAKE strings the check constraints use.</summary>
    private static ValueConverter<TEnum, string> PgNameConverter<TEnum>()
        where TEnum : struct, Enum
    {
        var names = Enum.GetValues<TEnum>().ToDictionary(
            value => value,
            value => typeof(TEnum).GetField(value.ToString())!.GetCustomAttribute<PgNameAttribute>()!.PgName);
        var values = names.ToDictionary(pair => pair.Value, pair => pair.Key);
        return new ValueConverter<TEnum, string>(value => names[value], text => values[text]);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
