using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.DAL;

public partial class AppDbContext
{
    private static void ConfigureTargetHandovers(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DepartmentTargetHandover>(entity =>
        {
            entity.ToTable("department_target_handover", table =>
            {
                table.HasCheckConstraint("ck_department_target_handover_decision",
                    "(status = 'PENDING' AND decided_by_id IS NULL AND decided_at IS NULL AND reason IS NULL) OR "
                    + "(status = 'CONFIRMED' AND decided_by_id IS NOT NULL AND decided_at IS NOT NULL AND reason IS NULL) OR "
                    + "(status = 'RETURNED' AND decided_by_id IS NOT NULL AND decided_at IS NOT NULL AND length(trim(reason)) > 0 AND reason IS NOT NULL)");
                table.HasCheckConstraint("ck_department_target_handover_version", "version > 0");
            });
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => new { e.DepartmentId, e.Year, e.Version }).IsUnique();
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.DepartmentId).HasColumnName("department_id");
            entity.Property(e => e.Year).HasColumnName("year");
            entity.Property(e => e.Version).HasColumnName("version");
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(20);
            entity.Property(e => e.ReleasedById).HasColumnName("released_by_id");
            entity.Property(e => e.ReleasedAt).HasColumnName("released_at");
            entity.Property(e => e.DecidedById).HasColumnName("decided_by_id");
            entity.Property(e => e.DecidedAt).HasColumnName("decided_at");
            entity.Property(e => e.Reason).HasColumnName("reason").HasMaxLength(1000);
            entity.HasOne<Department>().WithMany().HasForeignKey(e => e.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Account>().WithMany().HasForeignKey(e => e.ReleasedById).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.DecidedBy).WithMany().HasForeignKey(e => e.DecidedById).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
