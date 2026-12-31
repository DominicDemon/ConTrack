using ContractManagement.Domain.Internal;
using ContractManagement.Infrastructure.Persistence.Master;

namespace ContractManagement.Tests.Infrastructure;

public sealed class QuotationDraftDeletionTests
{
    [Theory]
    [InlineData(QuotationDocumentService.DocumentType, ContractDocumentStatus.Draft, false, false, true)]
    [InlineData(QuotationDocumentService.DocumentType, ContractDocumentStatus.Draft, true, false, false)]
    [InlineData(QuotationDocumentService.DocumentType, ContractDocumentStatus.Draft, false, true, false)]
    [InlineData(QuotationDocumentService.DocumentType, ContractDocumentStatus.Negotiating, false, false, false)]
    [InlineData(1, ContractDocumentStatus.Draft, false, false, false)]
    public void CanDeleteQuotationDraft_OnlyAllowsUnlockedUnsentDraft(
        int documentType,
        int status,
        bool versionLocked,
        bool hasReviews,
        bool expected
    )
    {
        var result = ContractHardDelete.CanDeleteQuotationDraft(documentType, status, versionLocked, hasReviews);

        Assert.Equal(expected, result);
    }
}
