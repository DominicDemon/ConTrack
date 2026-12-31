using System.Text.Json;
using ContractManagement.API.Domains.Email;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domain.Internal;
using ContractManagement.Infrastructure.Persistence.Master;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace ContractManagement.Tests.Infrastructure;

public sealed class CustomerContractMailerTests
{
    private sealed class Mailbox : IEmailTransport
    {
        public List<EmailMessage> Sent { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task SendForReviewUsesTheReviewCustomerVersionAndId()
    {
        await using var db = new MasterDbContext(
            new DbContextOptionsBuilder<MasterDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options
        );
        var now = DateTime.UtcNow;
        db.Customers.AddRange(
            new Customer
            {
                CustomerId = 1,
                CustomerEmail = "review-customer@example.test",
                CustomerPersonalPhone = "0912345678",
                CustomerPasswordHash = "hash",
                CustomerDisplayName = "Khách của lượt gửi",
                CustomerStatus = 1,
                CustomerPersonalPhoneVerifiedAt = now,
                CreatedAt = now,
            },
            new Customer
            {
                CustomerId = 2,
                CustomerEmail = "current-customer@example.test",
                CustomerPersonalPhone = "0987654321",
                CustomerPasswordHash = "hash",
                CustomerDisplayName = "Khách hiện tại",
                CustomerStatus = 1,
                CreatedAt = now,
            }
        );
        db.ContractDocuments.Add(
            new ContractDocument
            {
                ContractDocumentId = 4,
                ContractDocumentCurrentVersionId = 11,
                CustomerId = 2,
                EmployeeId = 7,
                ContractTemplateId = 3,
                ContractDocumentCode = "BG-4",
                ContractDocumentName = "Báo giá dịch vụ",
                ContractDocumentType = QuotationDocumentService.DocumentType,
                ContractDocumentStatus = ContractDocumentStatus.Draft,
                CreatedDate = now,
                RowVersion = [1],
            }
        );
        db.ContractReviewRequests.AddRange(Review(77, 10, 1, now.AddMinutes(-2)), Review(78, 11, 2, now.AddMinutes(-1)));
        db.ContractDynamicValues.AddRange(Snapshot(1, 10, "version-ten@example.test"), Snapshot(2, 11, "version-eleven@example.test"));
        await db.SaveChangesAsync();

        var mailbox = new Mailbox();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["CustomerPortal:BaseUrl"] = "https://portal.example.test" })
            .Build();
        var mailer = new CustomerContractMailer(db, mailbox, config, NullLogger<CustomerContractMailer>.Instance);

        var sent = await mailer.Send(
            4,
            "Có báo giá mới",
            "Lời nhắn của nhân viên",
            default,
            documentLabel: "Báo giá Excel",
            requestedReviewId: 77
        );

        Assert.True(sent);
        var email = mailbox.Sent[0];
        Assert.Equal("review-customer@example.test", email.Recipient);
        Assert.Contains("Báo giá Excel BG-4 · Báo giá dịch vụ", email.TextBody);
        Assert.Contains("https://portal.example.test/contracts/77", email.TextBody);
        Assert.DoesNotContain("/contracts/78", email.TextBody);

        var otpMailer = new CustomerOtpMailer(db, mailbox, NullLogger<CustomerOtpMailer>.Instance);
        await otpMailer.SendForReview(77, "012345", now.AddMinutes(5), default);

        var otp = mailbox.Sent[1];
        Assert.Equal("review-customer@example.test", otp.Recipient);
        Assert.Equal("Mã xác thực truy cập báo giá Excel", otp.Subject);
        Assert.Contains("xem báo giá Excel", otp.TextBody);
    }

    private static ContractReviewRequest Review(long id, long versionId, long customerId, DateTime sentAt) =>
        new()
        {
            ContractReviewRequestId = id,
            ContractDocumentId = 4,
            ContractVersionId = versionId,
            ContractReviewRequestDocumentHash = $"hash-{id}",
            CustomerId = customerId,
            SentByEmployeeId = 7,
            SentAt = sentAt,
            ContractReviewRequestStatus = ContractReviewStatus.Sent,
            CreatedAt = sentAt,
            Rowversion = [1],
        };

    private static ContractDynamicValue Snapshot(long id, long versionId, string email) =>
        new()
        {
            ContractDynamicValueId = id,
            ContractDocumentId = 4,
            ContractVersionId = versionId,
            FieldKey = InternalRepository.SnapshotKey,
            FieldValue = JsonSerializer.Serialize(
                new DraftContent
                {
                    DocumentKind = QuotationDocumentService.Kind,
                    Fields = new Dictionary<string, string> { [ReviewLink.EmailField] = email },
                },
                InternalRepository.Json
            ),
        };
}
