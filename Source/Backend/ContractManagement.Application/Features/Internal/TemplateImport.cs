using ContractManagement.Domain.Internal;

namespace ContractManagement.Application.Features.Internal;

public sealed record TemplateFileInput(string FileName, string Base64);
