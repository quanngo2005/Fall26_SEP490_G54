using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.DAL;

public partial class AppDbContext
{
    /// <summary>KPI-CALC F4: one row per normalized business transaction code, across manual and import.</summary>
    public virtual DbSet<TransactionEvent> TransactionEvents { get; set; }

    /// <summary>KPI-CALC F4: same code with different data, waiting for reconciliation.</summary>
    public virtual DbSet<TransactionConflict> TransactionConflicts { get; set; }

    /// <summary>KPI-CALC F1: approved credit limit of a credit Work.</summary>
    public virtual DbSet<CreditApproval> CreditApprovals { get; set; }

    /// <summary>KPI-CALC F6: shared Customer per normalized CIF.</summary>
    public virtual DbSet<Customer> Customers { get; set; }

    /// <summary>KPI-CALC F6: NEW_CUST credit ledger, one per Customer.</summary>
    public virtual DbSet<CustomerKpiCredit> CustomerKpiCredits { get; set; }

    /// <summary>KPI-CALC F5: traced ledger adjustments.</summary>
    public virtual DbSet<LedgerAdjustment> LedgerAdjustments { get; set; }

    /// <summary>KPI Calculation Phase 3 storage: evidence date (F2), transaction identity (F4), credit approval (F1).</summary>
    private static void ConfigureKpiCalculationPhase3(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ResultSubmission>(entity =>
        {
            entity.Property(e => e.EvidenceDate).HasColumnName("evidence_date");
            entity.Property(e => e.TransactionCode).HasMaxLength(100).HasColumnName("transaction_code");
            entity.Property(e => e.TransactionAmount).HasPrecision(20, 4).HasColumnName("transaction_amount");
        });

        modelBuilder.Entity<KpiDefinition>(entity =>
            entity.Property(e => e.RequiresCreditApproval).HasDefaultValue(false).HasColumnName("requires_credit_approval"));

        modelBuilder.Entity<TransactionEvent>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("transaction_event_pkey");
            entity.ToTable("transaction_event", table =>
            {
                table.HasCheckConstraint("ck_transaction_event_code", "transaction_code = upper(btrim(transaction_code)) AND transaction_code <> ''");
                table.HasCheckConstraint("ck_transaction_event_channel", "first_channel IN ('MANUAL','IMPORT')");
            });
            entity.HasIndex(e => e.TransactionCode, "uq_transaction_event_code").IsUnique();
            entity.Property(e => e.Id).HasDefaultValueSql("gen_random_uuid()").HasColumnName("id");
            entity.Property(e => e.TransactionCode).HasMaxLength(100).HasColumnName("transaction_code");
            entity.Property(e => e.Amount).HasPrecision(20, 4).HasColumnName("amount");
            entity.Property(e => e.TransactionDate).HasColumnName("transaction_date");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.VerifiedWorkResultId).HasColumnName("verified_work_result_id");
            entity.Property(e => e.FirstChannel).HasMaxLength(20).HasColumnName("first_channel");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()").HasColumnName("created_at");
            entity.HasOne<Employee>().WithMany().HasForeignKey(e => e.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_transaction_event_employee");
            entity.HasOne<VerifiedWorkResult>().WithMany().HasForeignKey(e => e.VerifiedWorkResultId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_transaction_event_result");
        });

        modelBuilder.Entity<TransactionConflict>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("transaction_conflict_pkey");
            entity.ToTable("transaction_conflict", table =>
            {
                table.HasCheckConstraint("ck_transaction_conflict_channel", "channel IN ('MANUAL','IMPORT')");
                table.HasCheckConstraint("ck_transaction_conflict_status", "status IN ('OPEN','RESOLVED')");
                table.HasCheckConstraint("ck_transaction_conflict_source", "(result_submission_id IS NULL) <> (imported_transaction_id IS NULL)");
            });
            entity.HasIndex(e => new { e.TransactionCode, e.Status }, "ix_transaction_conflict_code");
            entity.Property(e => e.Id).HasDefaultValueSql("gen_random_uuid()").HasColumnName("id");
            entity.Property(e => e.TransactionCode).HasMaxLength(100).HasColumnName("transaction_code");
            entity.Property(e => e.Channel).HasMaxLength(20).HasColumnName("channel");
            entity.Property(e => e.IncomingAmount).HasPrecision(20, 4).HasColumnName("incoming_amount");
            entity.Property(e => e.IncomingDate).HasColumnName("incoming_date");
            entity.Property(e => e.RecordedAmount).HasPrecision(20, 4).HasColumnName("recorded_amount");
            entity.Property(e => e.RecordedDate).HasColumnName("recorded_date");
            entity.Property(e => e.ResultSubmissionId).HasColumnName("result_submission_id");
            entity.Property(e => e.ImportedTransactionId).HasColumnName("imported_transaction_id");
            entity.Property(e => e.Status).HasMaxLength(20).HasDefaultValue(TransactionConflictStatus.Open).HasColumnName("status");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()").HasColumnName("created_at");
            entity.HasOne<ResultSubmission>().WithMany().HasForeignKey(e => e.ResultSubmissionId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_transaction_conflict_submission");
            entity.HasOne<ImportedTransaction>().WithMany().HasForeignKey(e => e.ImportedTransactionId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_transaction_conflict_imported");
        });

        modelBuilder.Entity<KpiDefinition>(entity =>
            entity.Property(e => e.CreditedFromCifEvent).HasDefaultValue(false).HasColumnName("credited_from_cif_event"));

        modelBuilder.Entity<Customer>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("customer_pkey");
            entity.ToTable("customer", table =>
            {
                table.HasCheckConstraint("ck_customer_cif", "cif = upper(btrim(cif)) AND cif <> ''");
                table.HasCheckConstraint("ck_customer_cif_or_phone", "cif IS NOT NULL OR phone IS NOT NULL");
                table.HasCheckConstraint("ck_customer_next_step", NextStepCheck);
                table.HasCheckConstraint("ck_customer_event_status", "event_status IN ('PENDING','VERIFIED','INVALID')");
                table.HasCheckConstraint("ck_customer_verified_evidence",
                    "event_status <> 'VERIFIED' OR (cif_opened_on IS NOT NULL AND credited_employee_id IS NOT NULL AND creation_event_source IS NOT NULL AND creation_event_reference IS NOT NULL)");
            });
            entity.HasIndex(e => e.Cif, "uq_customer_cif").IsUnique();
            entity.HasIndex(e => e.Phone, "uq_customer_phone_without_cif").IsUnique().HasFilter("cif IS NULL");
            entity.HasIndex(e => e.OwnerEmployeeId, "ix_customer_owner");
            entity.HasIndex(e => new { e.CreationEventSource, e.CreationEventReference }, "uq_customer_creation_event")
                .IsUnique().HasFilter("creation_event_reference IS NOT NULL");
            entity.Property(e => e.Id).HasDefaultValueSql("gen_random_uuid()").HasColumnName("id");
            entity.Property(e => e.Cif).HasMaxLength(50).HasColumnName("cif");
            entity.Property(e => e.FullName).HasMaxLength(200).HasColumnName("full_name");
            entity.Property(e => e.Phone).HasMaxLength(20).HasColumnName("phone");
            entity.Property(e => e.OwnerEmployeeId).HasColumnName("owner_employee_id");
            entity.Property(e => e.NextStepType).HasMaxLength(20).HasColumnName("next_step_type");
            entity.Property(e => e.NextStepAt).HasColumnName("next_step_at");
            entity.Property(e => e.CifOpenedOn).HasColumnName("cif_opened_on");
            entity.Property(e => e.CreditedEmployeeId).HasColumnName("credited_employee_id");
            entity.Property(e => e.CreationEventSource).HasMaxLength(50).HasColumnName("creation_event_source");
            entity.Property(e => e.CreationEventReference).HasMaxLength(100).HasColumnName("creation_event_reference");
            entity.Property(e => e.EventStatus).HasMaxLength(20).HasDefaultValue(CustomerEventStatus.Pending).HasColumnName("event_status");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.HasOne(e => e.CreditedEmployee).WithMany().HasForeignKey(e => e.CreditedEmployeeId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_customer_credited_employee");
            entity.HasOne(e => e.OwnerEmployee).WithMany().HasForeignKey(e => e.OwnerEmployeeId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_customer_owner");
        });

        modelBuilder.Entity<CampaignCustomer>(entity =>
        {
            entity.ToTable(table => table.HasCheckConstraint("ck_campaign_customer_next_step", NextStepCheck));
            entity.Property(e => e.NextStepType).HasMaxLength(20).HasColumnName("next_step_type");
            entity.Property(e => e.NextStepAt).HasColumnName("next_step_at");
            entity.Property(e => e.CustomerId).HasColumnName("customer_id");
            entity.HasIndex(e => e.CustomerId, "ix_campaign_customer_customer");
            entity.HasIndex(e => new { e.BusinessCampaignId, e.CustomerId }, "uq_campaign_customer_customer")
                .IsUnique().HasFilter("customer_id IS NOT NULL");
            entity.HasOne(e => e.Customer).WithMany().HasForeignKey(e => e.CustomerId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_campaign_customer_customer");
        });

        modelBuilder.Entity<CustomerKpiCredit>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("customer_kpi_credit_pkey");
            entity.ToTable("customer_kpi_credit", table =>
            {
                table.HasCheckConstraint("ck_customer_kpi_credit_status", "status IN ('RECORDED','REVERSED')");
                table.HasCheckConstraint("ck_customer_kpi_credit_reversal", "(status = 'REVERSED') = (reversed_at IS NOT NULL)");
            });
            entity.HasIndex(e => e.CustomerId, "uq_customer_kpi_credit_recorded").IsUnique().HasFilter("status = 'RECORDED'");
            entity.Property(e => e.Id).HasDefaultValueSql("gen_random_uuid()").HasColumnName("id");
            entity.Property(e => e.CustomerId).HasColumnName("customer_id");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.TargetAssignmentId).HasColumnName("target_assignment_id");
            entity.Property(e => e.ActualProgressId).HasColumnName("actual_progress_id");
            entity.Property(e => e.ProgressDate).HasColumnName("progress_date");
            entity.Property(e => e.Value).HasPrecision(20, 4).HasColumnName("value");
            entity.Property(e => e.Status).HasMaxLength(20).HasDefaultValue(CustomerKpiCreditStatus.Recorded).HasColumnName("status");
            entity.Property(e => e.RecordedAt).HasDefaultValueSql("now()").HasColumnName("recorded_at");
            entity.Property(e => e.ReversedAt).HasColumnName("reversed_at");
            entity.Property(e => e.ReversedBy).HasColumnName("reversed_by");
            entity.Property(e => e.ReversalReason).HasMaxLength(500).HasColumnName("reversal_reason");
            entity.HasOne<Customer>().WithMany().HasForeignKey(e => e.CustomerId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_customer_kpi_credit_customer");
            entity.HasOne<Employee>().WithMany().HasForeignKey(e => e.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_customer_kpi_credit_employee");
            entity.HasOne<TargetAssignment>().WithMany().HasForeignKey(e => e.TargetAssignmentId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_customer_kpi_credit_target");
            entity.HasOne<ActualProgress>().WithMany().HasForeignKey(e => e.ActualProgressId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_customer_kpi_credit_progress");
        });

        modelBuilder.Entity<LedgerAdjustment>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("ledger_adjustment_pkey");
            entity.ToTable("ledger_adjustment", table =>
            {
                table.HasCheckConstraint("ck_ledger_adjustment_kind", "kind IN ('AMOUNT_CORRECTION','CANCELLATION','EMPLOYEE_TRANSFER')");
                table.HasCheckConstraint("ck_ledger_adjustment_replacement", "(kind = 'CANCELLATION') = (replacement_result_id IS NULL)");
                table.HasCheckConstraint("ck_ledger_adjustment_transfer", "(kind = 'EMPLOYEE_TRANSFER') = (to_employee_id IS NOT NULL)");
                table.HasCheckConstraint("ck_ledger_adjustment_reason", "btrim(reason) <> ''");
            });
            entity.HasIndex(e => e.OriginalResultId, "uq_ledger_adjustment_original").IsUnique();
            entity.Property(e => e.Id).HasDefaultValueSql("gen_random_uuid()").HasColumnName("id");
            entity.Property(e => e.Kind).HasMaxLength(30).HasColumnName("kind");
            entity.Property(e => e.OriginalResultId).HasColumnName("original_result_id");
            entity.Property(e => e.ReplacementResultId).HasColumnName("replacement_result_id");
            entity.Property(e => e.KpiDefinitionId).HasColumnName("kpi_definition_id");
            entity.Property(e => e.FromEmployeeId).HasColumnName("from_employee_id");
            entity.Property(e => e.ToEmployeeId).HasColumnName("to_employee_id");
            entity.Property(e => e.ValueBefore).HasPrecision(20, 4).HasColumnName("value_before");
            entity.Property(e => e.ValueAfter).HasPrecision(20, 4).HasColumnName("value_after");
            entity.Property(e => e.Reason).HasMaxLength(500).HasColumnName("reason");
            entity.Property(e => e.RequestedBy).HasColumnName("requested_by");
            entity.Property(e => e.ConfirmedBy).HasColumnName("confirmed_by");
            entity.Property(e => e.BusinessDate).HasColumnName("business_date");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()").HasColumnName("created_at");
            entity.HasOne<VerifiedWorkResult>().WithMany().HasForeignKey(e => e.OriginalResultId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_ledger_adjustment_original");
            entity.HasOne<VerifiedWorkResult>().WithMany().HasForeignKey(e => e.ReplacementResultId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_ledger_adjustment_replacement");
            entity.HasOne<KpiDefinition>().WithMany().HasForeignKey(e => e.KpiDefinitionId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_ledger_adjustment_kpi");
        });

        modelBuilder.Entity<CreditApproval>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("credit_approval_pkey");
            entity.ToTable("credit_approval", table =>
            {
                table.HasCheckConstraint("ck_credit_approval_limit", "approved_limit > 0");
                table.HasCheckConstraint("ck_credit_approval_status", "status IN ('ACTIVE','CLOSED')");
                table.HasCheckConstraint("ck_credit_approval_closed", "(status = 'CLOSED') = (closed_on IS NOT NULL)");
                table.HasCheckConstraint("ck_credit_approval_text", "btrim(dossier_code) <> '' AND btrim(confirmation_source) <> ''");
            });
            entity.HasIndex(e => e.WorkId, "uq_credit_approval_work").IsUnique();
            entity.Property(e => e.Id).HasDefaultValueSql("gen_random_uuid()").HasColumnName("id");
            entity.Property(e => e.WorkId).HasColumnName("work_id");
            entity.Property(e => e.DossierCode).HasMaxLength(100).HasColumnName("dossier_code");
            entity.Property(e => e.ApprovedLimit).HasPrecision(20, 4).HasColumnName("approved_limit");
            entity.Property(e => e.ApprovedOn).HasColumnName("approved_on");
            entity.Property(e => e.ConfirmationSource).HasMaxLength(100).HasColumnName("confirmation_source");
            entity.Property(e => e.Status).HasMaxLength(20).HasDefaultValue(CreditApprovalStatus.Active).HasColumnName("status");
            entity.Property(e => e.ClosedOn).HasColumnName("closed_on");
            entity.Property(e => e.ClosedBy).HasColumnName("closed_by");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()").HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasDefaultValueSql("now()").HasColumnName("updated_at");
            entity.HasOne(e => e.Work).WithMany().HasForeignKey(e => e.WorkId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_credit_approval_work");
        });
    }
}
