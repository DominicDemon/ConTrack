using ContractManagement.Application.Features.Internal;

namespace ContractManagement.Infrastructure.Sms;

public interface ICustomerSigningOtpSender
{
    Task Send(string phone, string otp, DateTime expiresAt, CancellationToken ct);
}

public sealed class SmsGateSigningOtpSender(ISmsGateClient sms) : ICustomerSigningOtpSender
{
    public async Task Send(string phone, string otp, DateTime expiresAt, CancellationToken ct)
    {
        try { await sms.SendAsync(phone, $"ConTrack: Ma OTP ky hop dong cua ban la {otp}, het han sau 5 phut.", ct); }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            throw new InternalAppException(503, "Không gửi được mã xác nhận qua SMS. Vui lòng thử lại sau.");
        }
    }
}
