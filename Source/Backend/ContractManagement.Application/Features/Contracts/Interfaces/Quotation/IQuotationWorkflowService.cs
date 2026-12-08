using ContractManagement.Domains.DTOs.Requests.Quotation;
using ContractManagement.Domains.DTOs.Responses.Quotation;

namespace ContractManagement.Domains.Interfaces.Quotation;

public interface IQuotationWorkflowService
{
    Task<IReadOnlyList<QuotationWorkflowResponse>> ListAsync(CancellationToken cancellationToken);
    Task<QuotationWorkflowResponse> GetAsync(int id, CancellationToken cancellationToken);
    Task<IReadOnlyList<QuotationWorkflowResponse>> GetHistoryAsync(int id, CancellationToken cancellationToken);
    Task<QuotationWorkflowResponse> CreateAsync(SaveQuotationRequest request, long employeeId, CancellationToken cancellationToken);
    Task<QuotationWorkflowResponse> UpdateDraftAsync(int id, SaveQuotationRequest request, CancellationToken cancellationToken);
    Task<QuotationWorkflowResponse> DuplicateAsync(int id, long employeeId, CancellationToken cancellationToken);
    Task<QuotationWorkflowResponse> CreateVersionAsync(int id, long employeeId, CancellationToken cancellationToken);
    Task DeleteDraftAsync(int id, CancellationToken cancellationToken);
    Task<QuotationShareResponse> SendAsync(int id, ShareQuotationRequest request, CancellationToken cancellationToken);
    Task<QuotationShareResponse> RetrySendAsync(int id, CancellationToken cancellationToken);
    Task RevokeAsync(int id, CancellationToken cancellationToken);
    Task RecordDeliveryAsync(string token, bool delivered, string? error, CancellationToken cancellationToken);
    Task<PublicQuotationResponse> GetPublicAsync(string token, CancellationToken cancellationToken);
    Task RespondAsync(string token, QuotationResponseRequest request, CancellationToken cancellationToken);
    Task<byte[]> ExportDocxAsync(int id, CancellationToken cancellationToken);
    Task<byte[]> ExportXlsxAsync(int id, CancellationToken cancellationToken);
}
