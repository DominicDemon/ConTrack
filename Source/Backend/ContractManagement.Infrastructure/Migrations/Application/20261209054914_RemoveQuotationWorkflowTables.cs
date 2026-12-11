using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ContractManagement.Infrastructure.Migrations.Application
{
    /// <inheritdoc />
    public partial class RemoveQuotationWorkflowTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_QuotationRecord_QuotationVersion_CurrentVersionId",
                table: "QuotationRecord");

            migrationBuilder.DropTable(
                name: "QuotationAccessLink");

            migrationBuilder.DropTable(
                name: "QuotationContractOrigin");

            migrationBuilder.DropTable(
                name: "QuotationCustomerResponse");

            migrationBuilder.DropTable(
                name: "QuotationItemSnapshot");

            migrationBuilder.DropTable(
                name: "QuotationVersion");

            migrationBuilder.DropTable(
                name: "QuotationRecord");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Quotation tables were removed after moving quotations to shared documents; restore them only from a database backup.");
        }
    }
}
