using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ContractManagement.Infrastructure.Migrations.Application
{
    /// <inheritdoc />
    public partial class QuotationWorkflowLifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "QuotationRecord",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    Number = table.Column<string>(type: "varchar(50)", unicode: false, maxLength: 50, nullable: false),
                    CreatedByEmployeeId = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CurrentVersionId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuotationRecord", x => x.Id);
                    table.CheckConstraint("CK_QuotationRecord_CustomerId", "[CustomerId] > 0");
                    table.ForeignKey(
                        name: "FK_QuotationRecord_tbl_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "tbl_Customers",
                        principalColumn: "CustomerId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "QuotationVersion",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    QuotationId = table.Column<int>(type: "int", nullable: false),
                    VersionNumber = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IssueDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpirationDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CurrencyCode = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: false),
                    Subtotal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    DiscountAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TaxAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    GrandTotal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TermsAndConditions = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    InternalNotes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Status = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    SentAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ViewedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuotationVersion", x => x.Id);
                    table.CheckConstraint("CK_QuotationVersion_Amounts", "[Subtotal] >= 0 AND [DiscountAmount] >= 0 AND [TaxAmount] >= 0 AND [GrandTotal] >= 0");
                    table.CheckConstraint("CK_QuotationVersion_Status", "[Status] IN ('Draft','Sent','Viewed','Accepted','Rejected','Expired')");
                    table.ForeignKey(
                        name: "FK_QuotationVersion_QuotationRecord_QuotationId",
                        column: x => x.QuotationId,
                        principalTable: "QuotationRecord",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "QuotationAccessLink",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    QuotationVersionId = table.Column<int>(type: "int", nullable: false),
                    TokenHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RevokedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuotationAccessLink", x => x.Id);
                    table.ForeignKey(
                        name: "FK_QuotationAccessLink_QuotationVersion_QuotationVersionId",
                        column: x => x.QuotationVersionId,
                        principalTable: "QuotationVersion",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "QuotationContractOrigin",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    QuotationVersionId = table.Column<int>(type: "int", nullable: false),
                    ContractId = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuotationContractOrigin", x => x.Id);
                    table.ForeignKey(
                        name: "FK_QuotationContractOrigin_QuotationVersion_QuotationVersionId",
                        column: x => x.QuotationVersionId,
                        principalTable: "QuotationVersion",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_QuotationContractOrigin_tbl_Contract_ContractId",
                        column: x => x.ContractId,
                        principalTable: "tbl_Contract",
                        principalColumn: "ContractId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "QuotationCustomerResponse",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    QuotationVersionId = table.Column<int>(type: "int", nullable: false),
                    Response = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    RespondedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuotationCustomerResponse", x => x.Id);
                    table.CheckConstraint("CK_QuotationCustomerResponse_Response", "[Response] IN ('Accepted','Rejected')");
                    table.ForeignKey(
                        name: "FK_QuotationCustomerResponse_QuotationVersion_QuotationVersionId",
                        column: x => x.QuotationVersionId,
                        principalTable: "QuotationVersion",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "QuotationItemSnapshot",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    QuotationVersionId = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: true),
                    ServiceId = table.Column<int>(type: "int", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Unit = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    DiscountAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TaxRate = table.Column<decimal>(type: "decimal(9,4)", precision: 9, scale: 4, nullable: false),
                    LineTotal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuotationItemSnapshot", x => x.Id);
                    table.CheckConstraint("CK_QuotationItemSnapshot_Quantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_QuotationItemSnapshot_QuotationVersion_QuotationVersionId",
                        column: x => x.QuotationVersionId,
                        principalTable: "QuotationVersion",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_QuotationAccessLink_QuotationVersionId",
                table: "QuotationAccessLink",
                column: "QuotationVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_QuotationAccessLink_TokenHash",
                table: "QuotationAccessLink",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_QuotationContractOrigin_ContractId",
                table: "QuotationContractOrigin",
                column: "ContractId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_QuotationContractOrigin_QuotationVersionId",
                table: "QuotationContractOrigin",
                column: "QuotationVersionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_QuotationCustomerResponse_QuotationVersionId",
                table: "QuotationCustomerResponse",
                column: "QuotationVersionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_QuotationItemSnapshot_ProductId",
                table: "QuotationItemSnapshot",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_QuotationItemSnapshot_QuotationVersionId",
                table: "QuotationItemSnapshot",
                column: "QuotationVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_QuotationItemSnapshot_ServiceId",
                table: "QuotationItemSnapshot",
                column: "ServiceId");

            migrationBuilder.CreateIndex(
                name: "IX_QuotationRecord_CustomerId",
                table: "QuotationRecord",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_QuotationRecord_Number",
                table: "QuotationRecord",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_QuotationVersion_QuotationId_VersionNumber",
                table: "QuotationVersion",
                columns: new[] { "QuotationId", "VersionNumber" },
                unique: true);

            migrationBuilder.Sql(
                """
                IF OBJECT_ID(N'dbo.tbl_Quotation', N'U') IS NOT NULL
                   AND OBJECT_ID(N'dbo.tbl_QuotationDetail', N'U') IS NOT NULL
                BEGIN
                    DECLARE @QuotationMap TABLE (LegacyQuotationId int NOT NULL PRIMARY KEY, QuotationId int NOT NULL);
                    DECLARE @VersionMap TABLE (QuotationId int NOT NULL PRIMARY KEY, VersionId int NOT NULL);

                    MERGE dbo.QuotationRecord AS target
                    USING
                    (
                        SELECT q.QuotationId AS LegacyQuotationId,
                               q.CustomerId,
                               q.QuotationNo,
                               q.QuotationDate,
                               q.TotalAmount,
                               q.QuatationStatus,
                               q.CreatedEmployeeId
                        FROM dbo.tbl_Quotation AS q
                        INNER JOIN dbo.tbl_Customers AS customer ON customer.CustomerId = q.CustomerId
                    ) AS source
                    ON 1 = 0
                    WHEN NOT MATCHED THEN
                        INSERT (CustomerId, Number, CreatedByEmployeeId, CreatedAtUtc, UpdatedAtUtc, CurrentVersionId)
                        VALUES
                        (
                            source.CustomerId,
                            CONCAT(LEFT(COALESCE(NULLIF(LTRIM(RTRIM(source.QuotationNo)), ''), CONCAT('LEGACY-', source.LegacyQuotationId)), 35), '-L', source.LegacyQuotationId),
                            COALESCE(source.CreatedEmployeeId, 1),
                            COALESCE(source.QuotationDate, GETUTCDATE()),
                            COALESCE(source.QuotationDate, GETUTCDATE()),
                            0
                        )
                    OUTPUT source.LegacyQuotationId, inserted.Id INTO @QuotationMap (LegacyQuotationId, QuotationId);

                    INSERT INTO dbo.QuotationVersion
                    (
                        QuotationId, VersionNumber, Title, Description, IssueDate, ExpirationDate,
                        CurrencyCode, Subtotal, DiscountAmount, TaxAmount, GrandTotal,
                        TermsAndConditions, InternalNotes, Status, CreatedAtUtc
                    )
                    OUTPUT inserted.QuotationId, inserted.Id INTO @VersionMap (QuotationId, VersionId)
                    SELECT map.QuotationId,
                           1,
                           CONCAT(N'Báo giá ', COALESCE(NULLIF(LTRIM(RTRIM(q.QuotationNo)), ''), CONCAT(N'LEGACY-', q.QuotationId))),
                           NULL,
                           CONVERT(date, COALESCE(q.QuotationDate, GETUTCDATE())),
                           DATEADD(day, 30, CONVERT(date, COALESCE(q.QuotationDate, GETUTCDATE()))),
                           'VND',
                           CASE WHEN COALESCE(q.TotalAmount, 0) < 0 THEN 0 ELSE COALESCE(q.TotalAmount, 0) END,
                           0,
                           0,
                           CASE WHEN COALESCE(q.TotalAmount, 0) < 0 THEN 0 ELSE COALESCE(q.TotalAmount, 0) END,
                           NULL,
                           CASE WHEN NULLIF(LTRIM(RTRIM(q.QuatationStatus)), '') IS NULL THEN N'Imported from legacy quotation.'
                                ELSE CONCAT(N'Imported from legacy quotation. Previous status: ', q.QuatationStatus) END,
                           'Draft',
                           COALESCE(q.QuotationDate, GETUTCDATE())
                    FROM @QuotationMap AS map
                    INNER JOIN dbo.tbl_Quotation AS q ON q.QuotationId = map.LegacyQuotationId;

                    UPDATE quotation
                    SET CurrentVersionId = versionMap.VersionId
                    FROM dbo.QuotationRecord AS quotation
                    INNER JOIN @VersionMap AS versionMap ON versionMap.QuotationId = quotation.Id;

                    INSERT INTO dbo.QuotationItemSnapshot
                    (
                        QuotationVersionId, ProductId, ServiceId, Name, Description,
                        Quantity, Unit, UnitPrice, DiscountAmount, TaxRate, LineTotal
                    )
                    SELECT versionMap.VersionId,
                           detail.ProductId,
                           NULL,
                           COALESCE(NULLIF(LTRIM(RTRIM(product.ProductName)), N''), CONCAT(N'Sản phẩm #', detail.ProductId)),
                           product.ProductShortDesc,
                           CASE WHEN COALESCE(detail.Quantity, 0) <= 0 THEN 1 ELSE detail.Quantity END,
                           LEFT(product.UnitName, 50),
                           CASE WHEN COALESCE(detail.UnitPrice, 0) < 0 THEN 0 ELSE COALESCE(detail.UnitPrice, 0) END,
                           0,
                           0,
                           CASE WHEN COALESCE(detail.Amount, COALESCE(detail.Quantity, 1) * COALESCE(detail.UnitPrice, 0)) < 0 THEN 0
                                ELSE COALESCE(detail.Amount, COALESCE(detail.Quantity, 1) * COALESCE(detail.UnitPrice, 0)) END
                    FROM @QuotationMap AS map
                    INNER JOIN @VersionMap AS versionMap ON versionMap.QuotationId = map.QuotationId
                    INNER JOIN dbo.tbl_QuotationDetail AS detail ON detail.QuotationId = map.LegacyQuotationId
                    LEFT JOIN dbo.tbl_Products AS product ON product.ProductId = detail.ProductId;
                END
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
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
    }
}
