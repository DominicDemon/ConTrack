using ContractManagement.Application.Features.Internal.Scans;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Infrastructure.Persistence.Master;
using ContractManagement.Infrastructure.Persistence.Master.Scans;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ContractManagement.Tests.Infrastructure;

/// <summary>Paper-signing screen for a customer who has several legal entities.</summary>
public sealed class SignedEvidenceContractsTests
{
    private sealed class Reviewer : ICurrentEmployee
    {
        public long EmployeeId => 5;

        public bool HasPermission(string permissionCode) => true;
    }

    private static MasterDbContext Seed(string? snapshot)
    {
        var db = new MasterDbContext(
            new DbContextOptionsBuilder<MasterDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options
        );
        db.Customers.Add(
            new Customer
            {
                CustomerId = 1,
                CustomerPersonalPhone = "0912345001",
                CustomerPasswordHash = "x",
                CustomerDisplayName = "Khách ABC",
                CustomerStatus = 1,
            }
        );
        db.CustomerBusinesses.AddRange(
            new CustomerBusiness
            {
                CustomerBusinessId = 1,
                CustomerId = 1,
                CustomerBusinessLegalName = "Công ty Cổ phần ABC",
                CustomerBusinessCompanyTaxIdentifier = "0101010101",
            },
            new CustomerBusiness
            {
                CustomerBusinessId = 4,
                CustomerId = 1,
                CustomerBusinessLegalName = "Công ty TNHH Thương mại ABC",
                CustomerBusinessCompanyTaxIdentifier = "0404040404",
            }
        );
        db.ContractDocuments.Add(
            new ContractDocument
            {
                ContractDocumentId = 1,
                ContractDocumentCode = "HD-1",
                ContractDocumentName = "Hợp đồng 1",
                ContractDocumentStatus = 3,
                ContractDocumentCurrentVersionId = 10,
                EmployeeId = 5,
                CustomerId = 1,
                RowVersion = [1],
            }
        );
        db.ContractVersions.Add(
            new ContractVersion
            {
                ContractVersionId = 10,
                ContractDocumentId = 1,
                ContractVersionVersionNo = 1,
                ContractVersionCurrencycode = "VND",
                ContractVersionRowversion = [1],
            }
        );
        if (snapshot is not null)
            db.ContractDynamicValues.Add(
                new ContractDynamicValue
                {
                    ContractDocumentId = 1,
                    ContractVersionId = 10,
                    FieldKey = "__draft.v1",
                    FieldValue = snapshot,
                }
            );
        db.SaveChanges();
        return db;
    }

    // Only the database is used by the list and the overview of a contract without evidence.
    private static SignedEvidenceService Service(MasterDbContext db) =>
        new(db, null!, new Reviewer(), Options.Create(new ScanOcrOptions()), null!, null!);

    [Fact]
    public async Task CustomerWithTwoLegalEntities_ContractListedOnceAndOverviewOpens()
    {
        // A business contract that names no entity: the paper-signing queue lists it once.
        await using var db = Seed(snapshot: """{"customerId":"1","partyType":"BUSINESS"}""");
        var service = Service(db);

        var list = await service.ListContractsAsync(default);
        var overview = await service.GetOverviewAsync(1, default);

        Assert.Equal("BUSINESS", Assert.Single(list).PartyType);
        Assert.Equal(1, overview.DocumentId);
        // The draft names no entity: the customer's first one.
        Assert.Equal("Công ty Cổ phần ABC", overview.CustomerName);
        Assert.Equal("0101010101", overview.CustomerTaxCode);
    }

    [Theory]
    [InlineData("""{"customerId":"1","partyType":"PERSON"}""")]
    [InlineData(null)]
    public async Task APersonContractOrOneWithoutContent_IsNotInThePaperSigningQueue(string? snapshot)
    {
        // A person signs online, even while the director has not started the signing yet; a record without content
        // (inserted by hand) cannot be printed. Neither waits for a paper copy.
        await using var db = Seed(snapshot);
        Assert.Empty(await Service(db).ListContractsAsync(default));
    }

    [Fact]
    public async Task PaperCopies_AreSavedAndShownInTheListAndTheOverview()
    {
        // A chosen legal entity makes the overview rebuild its row: the copies must survive that.
        await using var db = Seed(snapshot: """{"customerId":"1","customerBusinessId":4,"partyType":"BUSINESS"}""");
        var service = Service(db);
        Assert.Null((await service.GetOverviewAsync(1, default)).PaperCopies);

        var copies = new PaperCopiesDto(2, 1, 2, new DateOnly(2026, 1, 5), 1, new DateOnly(2026, 1, 9));
        var overview = await service.SetPaperCopiesAsync(1, copies, default);

        Assert.Equal(copies, overview.PaperCopies);
        Assert.Equal(copies, Assert.Single(await service.ListContractsAsync(default)).PaperCopies);
        await Assert.ThrowsAsync<ArgumentException>(() => service.SetPaperCopiesAsync(1, copies with { Returned = 3 }, default));
    }

    [Fact]
    public async Task PaperCopies_KeepTheReturnDaysAndPapersAndTheContractListsItsAttachments()
    {
        await using var db = Seed(snapshot: """{"customerId":"1","partyType":"BUSINESS"}""");
        db.ContractDocuments.Add(
            new ContractDocument
            {
                ContractDocumentId = 2,
                ContractDocumentCode = "BB-2",
                ContractDocumentName = "Biên bản bàn giao",
                ContractDocumentStatus = 3,
                EmployeeId = 5,
                CustomerId = 1,
                RowVersion = [1],
                PrintedCopies = 2,
                ExpectedReturnCopies = 1,
            }
        );
        db.ContractDocumentRelations.Add(
            new ContractDocumentRelation
            {
                ParentDocumentId = 1,
                ChildDocumentId = 2,
                ContractDocumentRelationType = InternalRepository.ChildRelation,
            }
        );
        await db.SaveChangesAsync();
        var service = Service(db);

        var overview = await service.SetPaperCopiesAsync(
            1,
            new PaperCopiesDto(2, 1, 2, new DateOnly(2026, 1, 5), 0, null, 10, [new("  Hóa đơn VAT ", 1, 1, 0)]),
            default
        );

        Assert.Equal(10, overview.PaperCopies!.ReturnDays);
        Assert.Equal(new ContractManagement.Domain.Internal.PaperItem("Hóa đơn VAT", 1, 1, 0), Assert.Single(overview.PaperCopies.Items!));
        var attachment = Assert.Single(overview.Attachments!);
        Assert.Equal(("BB-2", 2), (attachment.DocumentCode, attachment.PaperCopies!.Printed));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SetPaperCopiesAsync(1, overview.PaperCopies with { Items = [new("Hóa đơn", 1, 2, 0)] }, default)
        );
    }

    [Fact]
    public async Task PaperCopies_AreRefusedBeforeTheContractWaitsForSigning()
    {
        await using var db = Seed(snapshot: null);
        db.ContractDocuments.Single().ContractDocumentStatus = 1;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ContractManagement.Application.Features.Internal.InternalAppException>(() =>
            Service(db).SetPaperCopiesAsync(1, new PaperCopiesDto(2, 1, 0, null, 0, null), default)
        );
    }

    [Fact]
    public async Task APersonContract_TakesItsStampedCopyOnlyOnceBothPartiesSignedByOtp()
    {
        await using var db = Seed(snapshot: """{"customerId":"1","partyType":"PERSON"}""");
        void Sign(int party, int status) =>
            db.ContractElectronicSignatures.Add(
                new ContractElectronicSignature
                {
                    ContractDocumentId = 1,
                    ContractVersionId = 10,
                    ContractElectronicPartytype = party,
                    ContractElectronicStatus = status,
                    ContractElectronicSignername = "Signer",
                    ContractElectronicSignertype = "Test",
                    ContractElectronicSignaturetype = "DRAWN",
                    ContractElectronicSignerphone = "0900000000",
                    Rowversion = [1],
                }
            );
        Sign(1, 1);
        Sign(2, 0);
        db.SaveChanges();
        var service = Service(db);

        // Only the company signed: the OTP signing is still running.
        var waiting = await service.GetOverviewAsync(1, default);
        Assert.False(waiting.CanUpload);
        Assert.Contains("Chờ hai bên ký xong", waiting.UploadBlockedReason);
        Assert.Empty(await service.ListContractsAsync(default));
        await Assert.ThrowsAsync<ContractManagement.Application.Features.Internal.InternalAppException>(() =>
            service.UploadAsync(1, 10, new DateOnly(2026, 12, 1), "scan.pdf", [1], default)
        );

        // Both signed and the contract is signed: the printed copy with the red seal may be filed.
        db.ContractElectronicSignatures.Local.Single(s => s.ContractElectronicPartytype == 2).ContractElectronicStatus = 1;
        db.ContractDocuments.Local.Single().ContractDocumentStatus = 4;
        // As the OTP signing does: its signed PDF (file role 1) gets an evidence row with status 1. It is no paper scan.
        db.FileStorages.Add(
            new FileStorage
            {
                FileStorageFileid = 6,
                FileStorageObjectid = 1,
                FileStorageObjecttype = "CONTRACT_SIGNING",
                FileStorageFiletype = "FULLY_SIGNED_PDF",
                FileStorageFilename = "signed.pdf",
                FileStorageFilepath = "signed.pdf",
                FileStorageStoragekey = "signed.pdf",
                FileStorageContenttype = "application/pdf",
                FileStorageFilesize = 1,
                FileStorageSha256 = "s",
            }
        );
        db.ContractDocumentFiles.Add(
            new ContractDocumentFile
            {
                ContractDocumentFileId = 6,
                ContractDocumentId = 1,
                ContractVersionId = 10,
                FileStorageFileid = 6,
                ContractDocumentFileRole = 1,
                IsPrimary = true,
            }
        );
        db.ContractSignedEvidences.Add(
            new ContractSignedEvidence
            {
                ContractSignedEvidenceId = 6,
                ContractDocumentFileId = 6,
                Rowversion = [1],
                ContractSignedEvidenceSigndate = new DateOnly(2026, 11, 20),
                UploadedByEmployeeid = 5,
                ContractSignedEvidenceStatus = 1,
            }
        );
        db.SaveChanges();
        var signed = await service.GetOverviewAsync(1, default);
        Assert.True(signed.SignedOnline);
        Assert.True(signed.CanUpload);
        Assert.Null(signed.UploadBlockedReason);
        // The stamped copy is required: the contract waits in the paper queue, still signed online, with nothing filed.
        var queued = Assert.Single(await service.ListContractsAsync(default));
        Assert.True(queued.SignedOnline);
        Assert.Equal("Signed", queued.ContractStatus);
        Assert.Null(queued.PaperEvidenceStatus);

        // Accepting the filed copy keeps the OTP signing date, the payment due date and the status.
        var signDate = new DateTime(2026, 11, 20, 3, 0, 0);
        db.ContractVersions.Local.Single().ContractVersionSigndate = signDate;
        db.ContractPaymentMilestones.Add(
            new ContractPaymentMilestone
            {
                ContractDocumentId = 1,
                ContractVersionId = 10,
                ContractPaymentMilestoneDueanchor = 1,
                ContractPaymentMilestoneCode = "D1",
                ContractPaymentMilestoneTitlevi = "Đợt 1",
                ContractPaymentMilestoneDueoffsetdays = 5,
                ContractPaymentMilestoneAnchordate = new DateOnly(2026, 11, 20),
                ContractPaymentMilestoneDuedate = new DateOnly(2026, 11, 25),
                Rowversion = [1],
            }
        );
        db.FileStorages.Add(
            new FileStorage
            {
                FileStorageFileid = 7,
                FileStorageObjectid = 1,
                FileStorageObjecttype = "CONTRACT_DOCUMENT",
                FileStorageFiletype = "SIGNED_PAPER",
                FileStorageFilename = "scan.pdf",
                FileStorageFilepath = "scan.pdf",
                FileStorageStoragekey = "scan.pdf",
                FileStorageContenttype = "application/pdf",
                FileStorageFilesize = 1,
                FileStorageSha256 = "x",
            }
        );
        db.ContractDocumentFiles.Add(
            new ContractDocumentFile
            {
                ContractDocumentFileId = 7,
                ContractDocumentId = 1,
                ContractVersionId = 10,
                FileStorageFileid = 7,
                ContractDocumentFileRole = ContractManagement.Domain.Internal.Scans.ContractDocumentFileRoles.SignedPaper,
            }
        );
        db.ContractSignedEvidences.Add(
            new ContractSignedEvidence
            {
                ContractSignedEvidenceId = 7,
                ContractDocumentFileId = 7,
                Rowversion = [1],
                ContractSignedEvidenceSigndate = new DateOnly(2026, 12, 1),
                UploadedByEmployeeid = 5,
                ContractSignedEvidenceStatus = (int)ContractManagement.Domain.Internal.Scans.SignedEvidenceStatus.PendingReview,
            }
        );
        db.OcrJobs.Add(
            new OcrJob
            {
                OcrJobId = 7,
                OcrBatchId = 1,
                FileStorageFileid = 7,
                PageCount = 1,
                ScannedAt = DateTime.UtcNow,
                OcrJobProcessingStatus = ContractManagement.Domain.Internal.Scans.OcrJobStatuses.Failed,
            }
        );
        db.SaveChanges();
        db.ChangeTracker.Clear();

        await service.AcceptAsync(7, "Đã đối chiếu bản in", default);

        db.ChangeTracker.Clear();
        Assert.Equal(
            (int)ContractManagement.Domain.Internal.Scans.SignedEvidenceStatus.Accepted,
            db.ContractSignedEvidences.Single(e => e.ContractSignedEvidenceId == 7).ContractSignedEvidenceStatus
        );
        Assert.True(db.ContractDocumentFiles.Single(f => f.ContractDocumentFileId == 6).IsPrimary);
        Assert.Equal(4, db.ContractDocuments.Single().ContractDocumentStatus);
        Assert.Equal(signDate, db.ContractVersions.Single().ContractVersionSigndate);
        Assert.Equal(new DateOnly(2026, 11, 25), db.ContractPaymentMilestones.Single().ContractPaymentMilestoneDuedate);
        Assert.Contains(db.AuditLogs, log => log.ActionType == SignedEvidenceService.StampedCopyAction);
        Assert.False((await service.GetOverviewAsync(1, default)).CanUpload);
        // Once filed, the stamped copy lists the contract on Bản ký giấy, marked as a person.
        Assert.Equal("PERSON", Assert.Single(await service.ListContractsAsync(default)).PartyType);
    }

    [Fact]
    public async Task ContractNumberWithĐ_MatchesTheScanWhereOcrReadItAsD()
    {
        await using var db = Seed(snapshot: """{"customerId":"1","customerBusinessId":4,"partyType":"BUSINESS"}""");
        db.ContractDocuments.Local.Single().ContractDocumentCode = "DTC-HĐKT-20261223-01";
        db.FileStorages.Add(
            new FileStorage
            {
                FileStorageFileid = 7,
                FileStorageObjectid = 1,
                FileStorageObjecttype = "CONTRACT_DOCUMENT",
                FileStorageFiletype = "SIGNED_PAPER",
                FileStorageFilename = "scan.pdf",
                FileStorageFilepath = "scan.pdf",
                FileStorageStoragekey = "scan.pdf",
                FileStorageContenttype = "application/pdf",
                FileStorageFilesize = 1,
                FileStorageSha256 = "x",
            }
        );
        db.ContractDocumentFiles.Add(
            new ContractDocumentFile
            {
                ContractDocumentFileId = 7,
                ContractDocumentId = 1,
                ContractVersionId = 10,
                FileStorageFileid = 7,
                ContractDocumentFileRole = ContractManagement.Domain.Internal.Scans.ContractDocumentFileRoles.SignedPaper,
            }
        );
        db.ContractSignedEvidences.Add(
            new ContractSignedEvidence
            {
                ContractSignedEvidenceId = 7,
                ContractDocumentFileId = 7,
                Rowversion = [1],
                ContractSignedEvidenceSigndate = new DateOnly(2026, 12, 23),
                UploadedByEmployeeid = 5,
                ContractSignedEvidenceStatus = (int)ContractManagement.Domain.Internal.Scans.SignedEvidenceStatus.PendingReview,
            }
        );
        db.OcrJobs.Add(
            new OcrJob
            {
                OcrJobId = 7,
                OcrBatchId = 1,
                FileStorageFileid = 7,
                PageCount = 1,
                ScannedAt = DateTime.UtcNow,
                OcrJobProcessingStatus = ContractManagement.Domain.Internal.Scans.OcrJobStatuses.Success,
            }
        );
        // The extractor strips diacritics, so the scan's number is stored with D.
        db.ContractScanKeywords.Add(
            new ContractScanKeyword
            {
                FileStorageFileid = 7,
                ContractScanKeywordValue = "DTC-HDKT-20261223-01",
                ContractScanKeywordPagenumber = 1,
                ContractScanKeywordType = (int)ContractManagement.Domain.Internal.Scans.ScanKeywordType.ContractCode,
                ContractScanKeywordSource = (int)ContractManagement.Domain.Internal.Scans.ScanKeywordSource.Ocr,
                CreatedAt = DateTime.UtcNow,
            }
        );
        db.SaveChanges();

        var overview = await Service(db).GetOverviewAsync(1, default);

        var check = Assert.Single(Assert.Single(overview.Evidences).ContentChecks, c => c.Field == "ContractCode");
        Assert.Equal("Match", check.Result);
    }

    [Fact]
    public async Task EachPartysPhoneOnThePaperIsComparedWithThatParty()
    {
        await using var db = Seed(
            snapshot: """{"customerId":"1","customerBusinessId":4,"partyType":"BUSINESS","fields":{"CUSTOMER_CONTACT_PHONE":"0911 259 922","PROVIDER_PHONE":"(+84-24) 3 557 3636"}}"""
        );
        db.FileStorages.Add(
            new FileStorage
            {
                FileStorageFileid = 7,
                FileStorageObjectid = 1,
                FileStorageObjecttype = "CONTRACT_DOCUMENT",
                FileStorageFiletype = "SIGNED_PAPER",
                FileStorageFilename = "scan.pdf",
                FileStorageFilepath = "scan.pdf",
                FileStorageStoragekey = "scan.pdf",
                FileStorageContenttype = "application/pdf",
                FileStorageFilesize = 1,
                FileStorageSha256 = "x",
            }
        );
        db.ContractDocumentFiles.Add(
            new ContractDocumentFile
            {
                ContractDocumentFileId = 7,
                ContractDocumentId = 1,
                ContractVersionId = 10,
                FileStorageFileid = 7,
                ContractDocumentFileRole = ContractManagement.Domain.Internal.Scans.ContractDocumentFileRoles.SignedPaper,
            }
        );
        db.ContractSignedEvidences.Add(
            new ContractSignedEvidence
            {
                ContractSignedEvidenceId = 7,
                ContractDocumentFileId = 7,
                Rowversion = [1],
                ContractSignedEvidenceSigndate = new DateOnly(2026, 12, 23),
                UploadedByEmployeeid = 5,
                ContractSignedEvidenceStatus = (int)ContractManagement.Domain.Internal.Scans.SignedEvidenceStatus.PendingReview,
            }
        );
        db.OcrJobs.Add(
            new OcrJob
            {
                OcrJobId = 7,
                OcrBatchId = 1,
                FileStorageFileid = 7,
                PageCount = 1,
                ScannedAt = DateTime.UtcNow,
                OcrJobProcessingStatus = ContractManagement.Domain.Internal.Scans.OcrJobStatuses.Success,
            }
        );
        // Only Bên B's phone could be read on the paper.
        db.ContractScanKeywords.Add(
            new ContractScanKeyword
            {
                FileStorageFileid = 7,
                ContractScanKeywordValue = "02435573636",
                ContractScanKeywordPagenumber = 1,
                ContractScanKeywordType = (int)ContractManagement.Domain.Internal.Scans.ScanKeywordType.PhoneNumber,
                ContractScanKeywordSource = (int)ContractManagement.Domain.Internal.Scans.ScanKeywordSource.Ocr,
                CreatedAt = DateTime.UtcNow,
            }
        );
        db.SaveChanges();

        var checks = Assert.Single((await Service(db).GetOverviewAsync(1, default)).Evidences).ContentChecks;

        var customer = Assert.Single(checks, c => c.Field == "PhoneNumber");
        Assert.Equal("0911 259 922", customer.Expected);
        Assert.Empty(customer.Found);
        Assert.Equal("NotFound", customer.Result); // not "Mismatch" against Bên B's number
        var own = Assert.Single(checks, c => c.Field == SignedEvidenceService.ProviderPhoneField);
        Assert.Equal("Match", own.Result);
    }

    [Theory]
    [InlineData("HDKT")]
    [InlineData("hđkt")]
    [InlineData("HĐKT")]
    public void ContractNumberSearch_ReadsĐAsD(string typed)
    {
        // As the list queries compare: the stored number with Đ read as D, against the typed text read the same way.
        Assert.Contains(
            ContractCodeText.Plain(typed).ToUpperInvariant(),
            ContractCodeText.Plain("DTC-HĐKT-20261223-01").ToUpperInvariant()
        );
    }

    [Fact]
    public async Task Overview_ComparesWithTheLegalEntityChosenInTheContract()
    {
        await using var db = Seed(snapshot: """{"customerId":"1","customerBusinessId":4,"partyType":"BUSINESS"}""");

        var overview = await Service(db).GetOverviewAsync(1, default);

        Assert.Equal("Công ty TNHH Thương mại ABC", overview.CustomerName);
        Assert.Equal("0404040404", overview.CustomerTaxCode);
    }
}
