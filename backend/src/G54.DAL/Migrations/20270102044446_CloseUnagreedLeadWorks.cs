using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace G54.DAL.Migrations
{
    /// <inheritdoc />
    public partial class CloseUnagreedLeadWorks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Customers imported since AddCustomerCare get their customer, contacts and next step before their Work is closed.
            migrationBuilder.Sql(CustomerCareBackfill.Sql);
            migrationBuilder.Sql(LeadWorkCleanup.Sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The closed Works stay closed: what they were before is not kept (CUSTOMER_CARE_CONTRACT.md §7).
        }
    }
}
