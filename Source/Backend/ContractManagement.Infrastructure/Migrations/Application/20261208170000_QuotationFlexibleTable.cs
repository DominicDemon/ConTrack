using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ContractManagement.Infrastructure.Persistence.Application;

#nullable disable

namespace ContractManagement.Infrastructure.Migrations.Application;

[DbContext(typeof(DbDtctechContext))]
[Migration("20261208170000_QuotationFlexibleTable")]
public sealed class QuotationFlexibleTable : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "TableColumnsJson", table: "QuotationVersion", type: "nvarchar(max)", nullable: true);
        migrationBuilder.AddColumn<string>(name: "ColumnValuesJson", table: "QuotationItemSnapshot", type: "nvarchar(max)", nullable: true);
        migrationBuilder.AddColumn<string>(name: "GroupName", table: "QuotationItemSnapshot", type: "nvarchar(200)", maxLength: 200, nullable: true);
        migrationBuilder.AddColumn<string>(name: "ProductCode", table: "QuotationItemSnapshot", type: "nvarchar(50)", maxLength: 50, nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "TableColumnsJson", table: "QuotationVersion");
        migrationBuilder.DropColumn(name: "ColumnValuesJson", table: "QuotationItemSnapshot");
        migrationBuilder.DropColumn(name: "GroupName", table: "QuotationItemSnapshot");
        migrationBuilder.DropColumn(name: "ProductCode", table: "QuotationItemSnapshot");
    }
}
