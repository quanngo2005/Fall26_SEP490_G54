using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.DAL;

public partial class AppDbContext
{
    /// <summary>Employee department history (CP-D04).</summary>
    public virtual DbSet<EmployeeDepartmentHistory> EmployeeDepartmentHistories { get; set; }

    /// <summary>Versioned BALANCE snapshots (CP-D05).</summary>
    public virtual DbSet<KpiBalanceSnapshot> KpiBalanceSnapshots { get; set; }

    /// <summary>
    /// KPI Calculation Phase 2 storage: department history, BALANCE snapshots, the signed-Actual KPI flag and the profile
    /// approval timestamp. The no-overlap exclusion constraint and the sign/denominator triggers live in the migration.
    /// </summary>
    private static void ConfigureKpiCalculationHistory(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<KpiDefinition>(entity =>
            entity.Property(e => e.AllowsNegativeActual).HasDefaultValue(false).HasColumnName("allows_negative_actual"));

        modelBuilder.Entity<EvaluationProfile>(entity =>
            entity.Property(e => e.ApprovedAt).HasColumnName("approved_at"));

        modelBuilder.Entity<EmployeeDepartmentHistory>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("employee_department_history_pkey");
            entity.ToTable("employee_department_history", table =>
                table.HasCheckConstraint(
                    "ck_employee_department_history_range",
                    "effective_to IS NULL OR effective_to > effective_from"));

            entity.HasIndex(e => new { e.EmployeeId, e.EffectiveFrom }, "uq_employee_department_history_start").IsUnique();
            entity.HasIndex(e => new { e.DepartmentId, e.EffectiveFrom }, "ix_employee_department_history_department");

            entity.Property(e => e.Id).HasDefaultValueSql("gen_random_uuid()").HasColumnName("id");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.DepartmentId).HasColumnName("department_id");
            entity.Property(e => e.EffectiveFrom).HasColumnName("effective_from");
            entity.Property(e => e.EffectiveTo).HasColumnName("effective_to");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()").HasColumnName("created_at");

            entity.HasOne(e => e.Employee).WithMany()
                .HasForeignKey(e => e.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_employee_department_history_employee");
            entity.HasOne(e => e.Department).WithMany()
                .HasForeignKey(e => e.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_employee_department_history_department");
        });

        modelBuilder.Entity<KpiBalanceSnapshot>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("kpi_balance_snapshot_pkey");
            entity.ToTable("kpi_balance_snapshot", table =>
            {
                table.HasCheckConstraint("ck_kpi_balance_snapshot_revision", "revision > 0");
                table.HasCheckConstraint(
                    "ck_kpi_balance_snapshot_change_reason",
                    "revision = 1 OR (change_reason IS NOT NULL AND btrim(change_reason) <> '')");
                table.HasCheckConstraint("ck_kpi_balance_snapshot_source", "btrim(source_reference) <> ''");
            });

            entity.HasIndex(
                e => new { e.EmployeeId, e.KpiDefinitionId, e.BusinessDate, e.Revision },
                "uq_kpi_balance_snapshot_revision").IsUnique();
            entity.HasIndex(e => new { e.KpiDefinitionId, e.BusinessDate }, "ix_kpi_balance_snapshot_kpi_date");
            entity.HasIndex(e => e.CreatedByEmployeeId, "ix_kpi_balance_snapshot_created_by");

            entity.Property(e => e.Id).HasDefaultValueSql("gen_random_uuid()").HasColumnName("id");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.KpiDefinitionId).HasColumnName("kpi_definition_id");
            entity.Property(e => e.BusinessDate).HasColumnName("business_date");
            entity.Property(e => e.Revision).HasColumnName("revision");
            entity.Property(e => e.BalanceValue).HasPrecision(18, 4).HasColumnName("balance_value");
            entity.Property(e => e.SourceReference).HasMaxLength(200).HasColumnName("source_reference");
            entity.Property(e => e.ChangeReason).HasMaxLength(500).HasColumnName("change_reason");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()").HasColumnName("created_at");
            entity.Property(e => e.CreatedByEmployeeId).HasColumnName("created_by_employee_id");

            entity.HasOne(e => e.Employee).WithMany()
                .HasForeignKey(e => e.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_kpi_balance_snapshot_employee");
            entity.HasOne(e => e.KpiDefinition).WithMany()
                .HasForeignKey(e => e.KpiDefinitionId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_kpi_balance_snapshot_kpi");
            entity.HasOne(e => e.CreatedByEmployee).WithMany()
                .HasForeignKey(e => e.CreatedByEmployeeId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_kpi_balance_snapshot_created_by");
        });
    }
}
