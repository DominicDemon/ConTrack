using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domain.Internal;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Infrastructure.Persistence.Master;

internal static class PartySnapshots
{
    /// <summary>
    /// The content snapshots (one per contract version) of contracts signed with a person, or with a business. The party type is only in
    /// the snapshot's JSON, some 50 KB each: comparing it byte by byte is about 15 times faster than by the column's Vietnamese collation.
    /// </summary>
    public static IQueryable<ContractDynamicValue> SnapshotsOfParty(this MasterDbContext db, string partyType)
    {
        var marker = InternalDraftPolicy.PartyTypeMarker(partyType)!;
        var snapshots = db.ContractDynamicValues.AsNoTracking().Where(v => v.FieldKey == InternalRepository.SnapshotKey);
        return db.Database.IsSqlServer()
            ? snapshots.Where(v => EF.Functions.Collate(v.FieldValue, "Latin1_General_BIN2").Contains(marker))
            : snapshots.Where(v => v.FieldValue.Contains(marker));
    }
}
