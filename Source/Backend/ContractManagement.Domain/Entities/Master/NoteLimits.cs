namespace ContractManagement.Domain.Entities.Master;

/// <summary>
/// The one limit for every note, reason, message and result people type. The web keeps the same number in Shared/note-limits.ts,
/// the app in lib/utils/note_limits.dart, and the columns that hold them were widened by 038-notes-4000.sql.
/// </summary>
public static class NoteLimits
{
    public const int MaxLength = 4000;
}
