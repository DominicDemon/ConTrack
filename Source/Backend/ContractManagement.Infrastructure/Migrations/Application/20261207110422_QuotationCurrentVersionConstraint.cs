using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ContractManagement.Infrastructure.Migrations.Application
{
    /// <inheritdoc />
    public partial class QuotationCurrentVersionConstraint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "CurrentVersionId",
                table: "QuotationRecord",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.CreateIndex(
                name: "IX_QuotationRecord_CurrentVersionId",
                table: "QuotationRecord",
                column: "CurrentVersionId");

            migrationBuilder.AddForeignKey(
                name: "FK_QuotationRecord_QuotationVersion_CurrentVersionId",
                table: "QuotationRecord",
                column: "CurrentVersionId",
                principalTable: "QuotationVersion",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_QuotationRecord_QuotationVersion_CurrentVersionId",
                table: "QuotationRecord");

            migrationBuilder.DropIndex(
                name: "IX_QuotationRecord_CurrentVersionId",
                table: "QuotationRecord");

            migrationBuilder.AlterColumn<int>(
                name: "CurrentVersionId",
                table: "QuotationRecord",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
        }
    }
}
