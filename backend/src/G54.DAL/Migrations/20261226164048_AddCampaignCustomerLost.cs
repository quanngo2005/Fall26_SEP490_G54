using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddCampaignCustomerLost : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Npgsql would emit a plain ADD VALUE, which fails when the migration runs again after a rollback (PostgreSQL keeps
            // enum labels). Nothing below may name LOST: a new label cannot be used in the transaction that adds it.
            migrationBuilder.Sql("ALTER TYPE campaign_contact_status ADD VALUE IF NOT EXISTS 'LOST' AFTER 'CLOSED';");

            migrationBuilder.AddColumn<string>(
                name: "lost_note",
                table: "campaign_customer",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "lost_reason",
                table: "campaign_customer",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_campaign_customer_lost_reason",
                table: "campaign_customer",
                sql: "lost_reason IS NULL OR lost_reason IN ('REFUSED', 'UNREACHABLE', 'NOT_ELIGIBLE', 'ALREADY_HAS_PRODUCT', 'OTHER')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The previous version cannot read a LOST customer; the label itself stays, PostgreSQL cannot drop enum labels.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM campaign_customer WHERE contact_status::text = 'LOST') THEN
                        RAISE EXCEPTION 'Rollback AddCampaignCustomerLost bị chặn để bảo toàn dữ liệu: còn khách hàng chiến dịch ở trạng thái LOST. Hãy sao lưu và xử lý dữ liệu này trước khi rollback; migration không tự xóa dữ liệu.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_campaign_customer_lost_reason",
                table: "campaign_customer");

            migrationBuilder.DropColumn(
                name: "lost_note",
                table: "campaign_customer");

            migrationBuilder.DropColumn(
                name: "lost_reason",
                table: "campaign_customer");
        }
    }
}
