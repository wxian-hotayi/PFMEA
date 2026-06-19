using Pfmea.Services.Common;

namespace Pfmea.Services.Sync;

public interface ISyncService
{
    Result<SyncState> CheckState(string customer);
    Result<SyncReport> BuildReport(string customer);
    Result Apply(string customer, IReadOnlyList<SyncDecision> decisions);
}
