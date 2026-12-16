using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ContractManagement.Infrastructure.Migrations.Application
{
    /// <inheritdoc />
    public partial class QuotationMasterIdCompatibility : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_QuotationContractOrigin_tbl_Contract_ContractId",
                table: "QuotationContractOrigin");

            migrationBuilder.DropForeignKey(
                name: "FK_QuotationRecord_tbl_Customers_CustomerId",
                table: "QuotationRecord");

            migrationBuilder.DropIndex(
                name: "IX_QuotationRecord_CustomerId",
                table: "QuotationRecord");

            migrationBuilder.AlterColumn<long>(
                name: "CustomerId",
                table: "QuotationRecord",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AlterColumn<long>(
                name: "CreatedByEmployeeId",
                table: "QuotationRecord",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AlterColumn<long>(
                name: "ServiceId",
                table: "QuotationItemSnapshot",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "ProductId",
                table: "QuotationItemSnapshot",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "ContractId",
                table: "QuotationContractOrigin",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "CustomerId",
                table: "QuotationRecord",
                type: "int",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AlterColumn<int>(
                name: "CreatedByEmployeeId",
                table: "QuotationRecord",
                type: "int",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AlterColumn<int>(
                name: "ServiceId",
                table: "QuotationItemSnapshot",
                type: "int",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "ProductId",
                table: "QuotationItemSnapshot",
                type: "int",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "ContractId",
                table: "QuotationContractOrigin",
                type: "int",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.CreateIndex(
                name: "IX_QuotationRecord_CustomerId",
                table: "QuotationRecord",
                column: "CustomerId");

            migrationBuilder.AddForeignKey(
                name: "FK_QuotationContractOrigin_tbl_Contract_ContractId",
                table: "QuotationContractOrigin",
                column: "ContractId",
                principalTable: "tbl_Contract",
                principalColumn: "ContractId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_QuotationRecord_tbl_Customers_CustomerId",
                table: "QuotationRecord",
                column: "CustomerId",
                principalTable: "tbl_Customers",
                principalColumn: "CustomerId",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
