namespace ContractManagement.API.Domains.CustomerAccess;

/// <summary>
/// Development-only delivery sink. Never logs OTP values.
/// </summary>
internal sealed class FakeCustomerOtpDeliveryProvider(
    ILogger<FakeCustomerOtpDeliveryProvider> logger)
    : ICustomerOtpDeliveryProvider
{
    public Task DeliverAsync(
        CustomerOtpDeliveryMessage message,
        CancellationToken cancellationToken)
    {
        var phoneSuffix = message.PhoneNumberNormalized.Length <= 4
            ? message.PhoneNumberNormalized
            : message.PhoneNumberNormalized[^4..];

        logger.LogWarning("DEVELOPMENT ONLY - Customer OTP delivery skipped for phone ending {PhoneSuffix}.", phoneSuffix);

        return Task.CompletedTask;
    }
}
