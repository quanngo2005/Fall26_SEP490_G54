using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AllowCampaignCustomerWithoutCif : Migration
    {
        private static readonly string[] PhoneIndexColumns = ["business_campaign_id", "phone"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "customer_cif",
                table: "campaign_customer",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50);

            migrationBuilder.CreateIndex(
                name: "uq_campaign_customer_phone_without_cif",
                table: "campaign_customer",
                columns: PhoneIndexColumns,
                unique: true,
                filter: "customer_cif IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_campaign_customer_cif_or_phone",
                table: "campaign_customer",
                sql: "customer_cif IS NOT NULL OR phone IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The previous version requires a CIF, and one cannot be made up.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM campaign_customer WHERE customer_cif IS NULL) THEN
                        RAISE EXCEPTION 'Rollback AllowCampaignCustomerWithoutCif bị chặn để bảo toàn dữ liệu: còn khách hàng chiến dịch chưa có CIF. Hãy sao lưu và xử lý dữ liệu này trước khi rollback; migration không tự xóa dữ liệu.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropIndex(
                name: "uq_campaign_customer_phone_without_cif",
                table: "campaign_customer");

            migrationBuilder.DropCheckConstraint(
                name: "ck_campaign_customer_cif_or_phone",
                table: "campaign_customer");

            migrationBuilder.AlterColumn<string>(
                name: "customer_cif",
                table: "campaign_customer",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50,
                oldNullable: true);
        }
    }
}
