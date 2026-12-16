using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ContractManagement.Infrastructure.Persistence.Application;

#nullable disable

namespace ContractManagement.Infrastructure.Migrations.Application;

[DbContext(typeof(DbDtctechContext))]
[Migration("20261209120000_QuotationSections")]
public sealed class QuotationSections : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "SectionsJson", table: "QuotationVersion", type: "nvarchar(max)", nullable: true);
        migrationBuilder.AddColumn<string>(name: "SectionKey", table: "QuotationItemSnapshot", type: "nvarchar(36)", maxLength: 36, nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "SectionsJson", table: "QuotationVersion");
        migrationBuilder.DropColumn(name: "SectionKey", table: "QuotationItemSnapshot");
    }
}
