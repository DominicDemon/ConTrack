using System.Text.Json;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Internal;
using ContractManagement.Infrastructure.Persistence.Master;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Infrastructure.Sms;

public interface ICustomerSigningOtpSender
{
    Task<string> Send(long documentId, string otp, DateTime expiresAt, CancellationToken ct);
}

public sealed class SmsGateSigningOtpSender(MasterDbContext db, ISmsGateClient sms) : ICustomerSigningOtpSender
{
    public async Task<string> Send(long documentId, string otp, DateTime expiresAt, CancellationToken ct)
    {
        var target = await (from d in db.ContractDocuments.AsNoTracking()
            join c in db.Customers.AsNoTracking() on d.CustomerId equals c.CustomerId
            where d.ContractDocumentId == documentId
            select new { d.ContractDocumentCurrentVersionId, c.CustomerPersonalPhone }).SingleOrDefaultAsync(ct)
            ?? throw new InternalAppException(404, "Không tìm thấy hợp đồng.");
        var snapshot = await db.ContractDynamicValues.AsNoTracking().Where(v => v.ContractDocumentId == documentId
            && v.ContractVersionId == target.ContractDocumentCurrentVersionId && v.FieldKey == InternalRepository.SnapshotKey)
            .Select(v => v.FieldValue).FirstOrDefaultAsync(ct);
        var fields = snapshot is null ? new Dictionary<string, string>() :
            JsonSerializer.Deserialize<DraftContent>(snapshot, InternalRepository.Json)?.Fields ?? [];
        var phone = ReviewLink.ContactPhone(fields, target.CustomerPersonalPhone);
        if (phone is null) throw new InternalAppException(422, "Hợp đồng chưa có số điện thoại hợp lệ của khách hàng.");
        try { await sms.SendAsync(phone, $"ConTrack: Ma OTP ky hop dong cua ban la {otp}, het han sau 5 phut.", ct); }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            throw new InternalAppException(503, "Không gửi được mã xác nhận qua SMS. Vui lòng thử lại sau.");
        }
        return PhoneNumber.Mask(phone);
    }
}
