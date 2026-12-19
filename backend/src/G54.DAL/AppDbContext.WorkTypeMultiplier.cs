using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.DAL;

public partial class AppDbContext
{
    public DbSet<WorkTypeMultiplierRequest> WorkTypeMultiplierRequests => Set<WorkTypeMultiplierRequest>();

    private static void ConfigureWorkTypeMultiplierRequests(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WorkTypeMultiplierRequest>(entity =>
        {
            entity.ToTable("work_type_multiplier_request", table =>
            {
                table.HasCheckConstraint("ck_work_type_multiplier_request_status", "status IN ('PENDING_APPROVAL','APPROVED','REJECTED','CANCELLED')");
                table.HasCheckConstraint("ck_work_type_multiplier_request_multiplier", "proposed_multiplier >= 0.0001 AND proposed_multiplier <= 10");
            });
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.WorkTypeId).HasColumnName("work_type_id");
            entity.Property(e => e.KpiDefinitionId).HasColumnName("kpi_definition_id");
            entity.Property(e => e.ProductCode).HasColumnName("product_code").HasMaxLength(50);
            entity.Property(e => e.EffectiveFrom).HasColumnName("effective_from");
            entity.Property(e => e.EffectiveTo).HasColumnName("effective_to");
            entity.Property(e => e.OriginalMultiplier).HasColumnName("original_multiplier").HasPrecision(6, 4);
            entity.Property(e => e.ProposedMultiplier).HasColumnName("proposed_multiplier").HasPrecision(6, 4);
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(20);
            entity.Property(e => e.Reason).HasColumnName("reason").HasMaxLength(500);
            entity.Property(e => e.SubmittedBy).HasColumnName("submitted_by");
            entity.Property(e => e.SubmittedAt).HasColumnName("submitted_at");
            entity.Property(e => e.DecidedBy).HasColumnName("decided_by");
            entity.Property(e => e.DecidedAt).HasColumnName("decided_at");
            entity.HasIndex(e => new { e.WorkTypeId, e.KpiDefinitionId }, "uq_work_type_multiplier_request_pending")
                .IsUnique().HasFilter("status = 'PENDING_APPROVAL'");
            entity.HasOne(e => e.WorkType).WithMany().HasForeignKey(e => e.WorkTypeId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.KpiDefinition).WithMany().HasForeignKey(e => e.KpiDefinitionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Account>().WithMany().HasForeignKey(e => e.SubmittedBy).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Account>().WithMany().HasForeignKey(e => e.DecidedBy).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
