using ContractManagement.Application.Features.Internal;

namespace ContractManagement.Infrastructure.Sms;

/// <summary>Adapts SMSGate to the SMS outbox used for customer notifications and temporary credentials.</summary>
public sealed class SmsGateSmsSender(ISmsGateClient sms) : ISmsSender
{
    public async Task<SmsSendResult> SendAsync(string phone, string content, string requestId, CancellationToken ct)
    {
        await sms.SendAsync(phone, content, ct);
        return new SmsSendResult("100", null, null);
    }
}
