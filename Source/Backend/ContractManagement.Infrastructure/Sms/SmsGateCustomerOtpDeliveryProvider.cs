using ContractManagement.API.Domains.CustomerAccess;

namespace ContractManagement.Infrastructure.Sms;

/// <summary>Uses SMSGate only when the customer OTP channel is explicitly configured as SMS.</summary>
public sealed class SmsGateCustomerOtpDeliveryProvider(ISmsGateClient sms) : ICustomerOtpDeliveryProvider
{
    public Task DeliverAsync(CustomerOtpDeliveryMessage message, CancellationToken cancellationToken)
    {
        if (message.ExpiresAt is not { } expiresAt || expiresAt <= DateTime.UtcNow)
            throw new InvalidOperationException("Customer OTP delivery has expired. Request a new code.");
        return sms.SendAsync(message.PhoneNumberNormalized,
            $"ConTrack: Ma xac nhan cua ban la {message.Otp}, het han sau 5 phut. Khong chia se ma nay.", cancellationToken);
    }
}
