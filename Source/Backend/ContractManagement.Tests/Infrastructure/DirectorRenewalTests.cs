using System.Security.Cryptography;
using ContractManagement.API.Domains.Email;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Internal;
using ContractManagement.Infrastructure.Files;
using ContractManagement.Infrastructure.Persistence.Master;
using ContractManagement.Infrastructure.Sms;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ContractManagement.Tests.Infrastructure;

/// <summary>A renewal the Sếp makes goes to the customer without Hành chính, and once agreed the Sếp opens signing.</summary>
[Collection("InternalMaster")]
public class DirectorRenewalTests
{
    private sealed class Mailbox : IEmailTransport
    {
        public Task SendAsync(EmailMessage message, CancellationToken ct) => Task.CompletedTask;
    }

    [MasterDatabaseFact]
    public async Task DirectorSendsRenewalAndOpensSigningWithoutHanhChinh()
    {
        var connection = Environment.GetEnvironmentVariable("CONTRACK_MASTER_TEST_CONNECTION")!;
        await using var db = new MasterDbContext(new DbContextOptionsBuilder<MasterDbContext>().UseSqlServer(connection).Options);
        var storage = new InternalTemplateStorage(Path.Combine(Path.GetTempPath(), "contrack-renewal-tests"));
        var word = new InternalWordTemplates(
            db,
            storage,
            new InternalWordDocument(LiveOnlyOffice.Converter()),
            new EphemeralDataProtectionProvider()
        );
        var repository = new InternalRepository(db, storage, word);
        var drafts = new InternalDraftService(repository);
        var approvals = new InternalApprovalService(db, word);
        var progress = new ContractProgressService(db);
        var employee = await db.Employees.Where(e => e.EmployeeStatus == "ACTIVE").Select(e => e.EmployeeId).FirstAsync();
        var sale = new InternalUser(employee, "Sale test", "test", ["draft.write"]);
        var office = sale with { Permissions = ["contract.check"] };
        var director = sale with { Permissions = ["contract.approve"] };

        var templateId = await db.ContractTemplates.Select(t => t.ContractTemplateId).FirstAsync();
        var template = new TemplateDefinition(
            templateId,
            "Test renewal",
            "test",
            true,
            [new("CUSTOMER_CONTACT_PHONE", "Điện thoại"), new("CUSTOMER_EMAIL", "Email")],
            [new("PAY", "Thanh toán", "Thanh toán đầy đủ")]
        );
        using var documentBytes = new MemoryStream();
        using (var document = WordprocessingDocument.Create(documentBytes, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
            document.AddMainDocumentPart().Document = new Document(
                new Body(new Paragraph(new Run(new Text("RENEWAL | {{CONTRACT_NUMBER}} | {{TOTAL_AMOUNT}}"))))
            );
        var bytes = documentBytes.ToArray();
        Directory.CreateDirectory(storage.Root);
        var wordKey = Guid.NewGuid().ToString("N") + ".docx";
        await File.WriteAllBytesAsync(Path.Combine(storage.Root, wordKey), bytes);
        template = DraftCompletionPolicy.UpgradeTemplate(template) with
        {
            WordStorageKey = wordKey,
            WordSha256 = Convert.ToHexString(SHA256.HashData(bytes)),
            ManualWordContent = true,
        };

        var customer = await repository.CreateCustomer(
            new(
                "Khách gia hạn " + Guid.NewGuid().ToString("N"),
                "09" + Random.Shared.Next(10000000, 99999999),
                $"renewal-{Guid.NewGuid():N}@example.invalid",
                null,
                null,
                "Hà Nội"
            ),
            employee,
            default
        );
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        var content = new DraftContent
        {
            TemplateId = templateId,
            CustomerId = customer.Id,
            EffectiveDate = today.AddYears(-1),
            ExpireDate = today.AddDays(10),
            Name = "TEST — Gia hạn bởi Sếp",
            PartyType = "PERSON",
            PaymentMethod = "BANK_TRANSFER",
            TemplateSnapshot = template,
            Terms = template.Terms,
            Items = [new(null, "Dịch vụ", 1, 100000, 0, 0)],
            Milestones = [new("PAY1", "Thanh toán", "PAY", 100)],
        };
        foreach (var field in DraftCompletionPolicy.PartyFields.Where(f => f.Required))
            content.Fields[field.Key] = "Thông tin kiểm thử";
        content.Fields["CUSTOMER_CONTACT_PHONE"] = "0901234567";
        content.Fields["CUSTOMER_EMAIL"] = "renewal@example.invalid";
        content.Fields["PROVIDER_REPRESENTATIVE_NAME"] = "Nguyễn Văn Sếp";
        DraftValidation.Prepare(content, template);

        // The original contract, signed and ending in ten days.
        var source = await repository.Save(null, new(content, null, null), sale, default);
        var sourceRow = await db.ContractDocuments.SingleAsync(d => d.ContractDocumentId == source.Id);
        sourceRow.ContractDocumentStatus = ContractDocumentStatus.Signed;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var renewalSource = await drafts.RenewalSource(source.Id, director, default);
        var renewalContent = renewalSource.Content;
        renewalContent.ContractNumber = null;
        renewalContent.OfficeOrigin = null;
        renewalContent.EffectiveDate = today.AddDays(11);
        renewalContent.ExpireDate = today.AddYears(1);
        renewalContent.Name = "TEST — Gia hạn bởi Sếp (mới)";
        // The Sếp drafts only renewals.
        Assert.Equal(
            403,
            (
                await Assert.ThrowsAsync<InternalAppException>(() => drafts.Save(null, new(renewalContent, null, null), director, default))
            ).Status
        );
        var renewal = await drafts.Save(null, new(renewalContent, null, null, RenewalSourceId: source.Id), director, default);
        Assert.True(renewal.Content.DirectorOrigin);
        Assert.NotEqual(true, renewal.Content.OfficeOrigin);
        // The Sếp edits the renewal they made: the payment instalment points at a section of the renewal Word.
        renewal.Content.Milestones = [new("PAY1", "Thanh toán", renewal.Content.Terms[0].Key, 100)];
        renewal = await drafts.Save(renewal.Id, new(renewal.Content, renewal.RowVersion, renewal.VersionRowVersion), director, default);
        Assert.True(renewal.Content.DirectorOrigin);
        Assert.Equal(
            403,
            (
                await Assert.ThrowsAsync<InternalAppException>(() =>
                    drafts.Save(source.Id, new(source.Content, source.RowVersion, source.VersionRowVersion), director, default)
                )
            ).Status
        );
        // No Hành chính step before sending: the Sếp may send at once; Sale and Hành chính may not send it.
        var forDirector = await drafts.Get(renewal.Id, director, default);
        Assert.Null(forDirector.SendBlockedReason);
        Assert.True(forDirector.CanEdit);
        Assert.Equal("Chỉ Sếp tạo hồ sơ gia hạn này được gửi khách.", (await drafts.Get(renewal.Id, office, default)).SendBlockedReason);
        var mine = Assert.Single((await progress.List(new(Search: renewal.Code, Mine: true), director, default)).Items);
        Assert.Equal("Sếp", mine.Department);

        var config = new ConfigurationBuilder().Build();
        var reviews = new ContractReviewRepository(
            db,
            repository,
            new ReviewLinkMailer(new Mailbox(), config, new HostingEnvironment(), NullLogger<ReviewLinkMailer>.Instance),
            config,
            approvals
        );
        renewal = (await repository.Draft(renewal.Id, default))!;
        Assert.Equal(
            403,
            (
                await Assert.ThrowsAsync<InternalAppException>(() =>
                    reviews.SendReview(
                        renewal.Id,
                        new(null, renewal.RowVersion, renewal.VersionRowVersion, true, DateTimeOffset.UtcNow.AddDays(1)),
                        sale,
                        default
                    )
                )
            ).Status
        );
        var sent = await reviews.SendReview(
            renewal.Id,
            new(null, renewal.RowVersion, renewal.VersionRowVersion, true, DateTimeOffset.UtcNow.AddDays(1)),
            director,
            default
        );
        Assert.Equal("SENT", sent.Status);

        // The customer agrees: no Hành chính check of the agreed version, straight to signing.
        var portal = new CustomerPortalRepository(
            db,
            Options.Create(new EsmsOptions()),
            new CustomerContractMailer(db, new Mailbox(), config, NullLogger<CustomerContractMailer>.Instance)
        );
        var view = await portal.Review(customer.Id, sent.Id, default);
        await portal.Respond(customer.Id, sent.Id, new("APPROVE", null, view.DocumentHash, view.RowVersion), null, null, default);
        db.ChangeTracker.Clear();
        Assert.Equal(
            ContractDocumentStatus.PendingSignature,
            await db.ContractDocuments.Where(d => d.ContractDocumentId == renewal.Id).Select(d => d.ContractDocumentStatus).SingleAsync()
        );
        Assert.Equal(1, (await reviews.InternalApproval(renewal.Id, director, default))!.Status);
        Assert.DoesNotContain((await progress.List(new(Search: renewal.Code, Stage: "FINAL_CHECK"), office, default)).Items, row =>
            row.Id == renewal.Id
        );

        // The Sếp opens company signing; Sale may not.
        var signing = new InternalSigningService(db, storage, word, new ElectronicSigningPdfService());
        Assert.Equal(
            403,
            (await Assert.ThrowsAsync<InternalAppException>(() => signing.StartAfterFinalApproval(renewal.Id, sale, default))).Status
        );
        var started = await signing.StartAfterFinalApproval(renewal.Id, director, default);
        Assert.NotNull(started);
        Assert.Contains((await signing.Queue(director, default)), item => item.DocumentId == renewal.Id);
    }
}
