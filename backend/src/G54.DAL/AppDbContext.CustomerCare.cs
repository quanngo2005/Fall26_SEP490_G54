using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.DAL;

// Contacts with customers (CUSTOMER_CARE_CONTRACT.md §2.2).
public partial class AppDbContext
{
    private const string NextStepCheck =
        "(next_step_type IS NULL) = (next_step_at IS NULL) AND (next_step_type IS NULL OR next_step_type IN ('CALL_BACK', 'APPOINTMENT', 'SEND_DOCUMENTS'))";

    public virtual DbSet<CustomerContact> CustomerContacts { get; set; }

    public virtual DbSet<CustomerContactResult> CustomerContactResults { get; set; }

    private static void ConfigureCustomerCare(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CustomerContact>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("customer_contact_pkey");
            entity.ToTable("customer_contact", table =>
            {
                table.HasCheckConstraint("ck_customer_contact_channel", "channel IN ('CALL', 'MESSAGE', 'MEETING')");
                table.HasCheckConstraint("ck_customer_contact_next_step", NextStepCheck);
            });
            entity.Property(e => e.Id).HasDefaultValueSql("gen_random_uuid()").HasColumnName("id");
            entity.Property(e => e.CustomerId).HasColumnName("customer_id");
            entity.Property(e => e.EmployeeId).HasColumnName("employee_id");
            entity.Property(e => e.Channel).HasMaxLength(20).HasColumnName("channel");
            entity.Property(e => e.Note).HasMaxLength(1500).HasColumnName("note");
            entity.Property(e => e.NextStepType).HasMaxLength(20).HasColumnName("next_step_type");
            entity.Property(e => e.NextStepAt).HasColumnName("next_step_at");
            entity.Property(e => e.ContactedAt).HasDefaultValueSql("now()").HasColumnName("contacted_at");
            entity.Property(e => e.UndoneAt).HasColumnName("undone_at");
            entity.Property(e => e.UndoState).HasColumnType("jsonb").HasColumnName("undo_state");
            entity.HasIndex(e => new { e.CustomerId, e.ContactedAt }, "ix_customer_contact_customer");
            entity.HasIndex(e => e.EmployeeId, "ix_customer_contact_employee");
            entity.HasOne(e => e.Customer).WithMany().HasForeignKey(e => e.CustomerId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_customer_contact_customer");
            entity.HasOne(e => e.Employee).WithMany().HasForeignKey(e => e.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_customer_contact_employee");
        });

        modelBuilder.Entity<CustomerContactResult>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("customer_contact_result_pkey");
            entity.ToTable("customer_contact_result", table =>
            {
                table.HasCheckConstraint("ck_customer_contact_result_result",
                    "result IN ('NO_ANSWER', 'TALKED', 'AGREED', 'LOST') OR (campaign_customer_id IS NULL AND result IN ('WANTS_MORE', 'NEEDS_SUPPORT', 'COMPLAINT'))");
                table.HasCheckConstraint("ck_customer_contact_result_lost_reason",
                    "lost_reason IS NULL OR (result = 'LOST' AND lost_reason IN ('REFUSED', 'UNREACHABLE', 'NOT_ELIGIBLE', 'ALREADY_HAS_PRODUCT', 'OTHER'))");
            });
            entity.Property(e => e.Id).HasDefaultValueSql("gen_random_uuid()").HasColumnName("id");
            entity.Property(e => e.ContactId).HasColumnName("contact_id");
            entity.Property(e => e.CampaignCustomerId).HasColumnName("campaign_customer_id");
            entity.Property(e => e.Result).HasMaxLength(30).HasColumnName("result");
            entity.Property(e => e.LostReason).HasMaxLength(30).HasColumnName("lost_reason");
            entity.HasIndex(e => new { e.ContactId, e.CampaignCustomerId }, "uq_customer_contact_result_invitation")
                .IsUnique().AreNullsDistinct(false);
            entity.HasIndex(e => e.CampaignCustomerId, "ix_customer_contact_result_campaign_customer");
            entity.HasOne(e => e.Contact).WithMany(c => c.Results).HasForeignKey(e => e.ContactId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_customer_contact_result_contact");
            entity.HasOne(e => e.CampaignCustomer).WithMany().HasForeignKey(e => e.CampaignCustomerId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_customer_contact_result_campaign_customer");
        });

        modelBuilder.Entity<Work>(entity =>
        {
            entity.Property(e => e.SourceContactId).HasColumnName("source_contact_id");
            entity.HasIndex(e => e.SourceContactId, "ix_work_source_contact");
            entity.HasOne<CustomerContact>().WithMany().HasForeignKey(e => e.SourceContactId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_work_source_contact");
        });
    }
}
