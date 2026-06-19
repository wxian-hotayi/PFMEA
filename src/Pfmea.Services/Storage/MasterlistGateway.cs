using Pfmea.Domain.Models;
using Pfmea.Services.Common;

namespace Pfmea.Services.Storage;

/// <summary>
/// The app's single seam for loading a customer's masterlist, hiding whether the on-disk layout is legacy
/// (per-customer <c>pfmea_masterlist.json</c>) or the migrated merged store (a per-customer projection of
/// the global <c>Master_list/</c>). Switches on <see cref="PpapStorageMode"/>, so the running app is
/// behaviourally unchanged until the migration runs. Either way the caller receives a single-customer
/// <see cref="PfmeaMasterList"/> exactly as before — model/sync code is unaffected.
/// </summary>
public sealed class MasterlistGateway
{
    private readonly PpapStorageMode _mode;
    private readonly IPfmeaRepository _legacy;
    private readonly MergedMasterlistStore _merged;

    public MasterlistGateway(PpapStorageMode mode, IPfmeaRepository legacy, MergedMasterlistStore merged)
    {
        _mode = mode;
        _legacy = legacy;
        _merged = merged;
    }

    /// <summary>True when serving from the migrated merged store.</summary>
    public bool IsMigrated => _mode.IsMigrated;

    /// <summary>True if this customer has a masterlist (legacy: its JSON exists; merged: it has tagged rows).</summary>
    public bool Exists(string customer) =>
        _mode.IsMigrated
            ? _merged.Customers().Contains(customer, StringComparer.OrdinalIgnoreCase)
            : _legacy.Exists(customer);

    /// <summary>Loads the masterlist for one customer. Merged mode returns the per-customer projection of
    /// the global store (Codes unique within the customer again); legacy mode delegates to the per-customer
    /// repository unchanged.</summary>
    public Result<PfmeaMasterList> LoadForCustomer(string customer) =>
        _mode.IsMigrated
            ? Result<PfmeaMasterList>.Ok(_merged.LoadForCustomer(customer))
            : _legacy.Load(customer);

    /// <summary>Saves one customer's masterlist. Merged mode writes it back into the merged store (replacing
    /// only that customer's tagged items — other customers untouched); legacy mode writes the per-customer
    /// JSON unchanged. <paramref name="masterList"/>.Customer names the customer being saved.</summary>
    public Result SaveForCustomer(PfmeaMasterList masterList)
    {
        if (!_mode.IsMigrated) return _legacy.Save(masterList);
        // The 'All customers' view loads with the merged sentinel as its customer and is read-only — refuse
        // the save rather than corrupt attribution (defense-in-depth alongside the store's own guard).
        if (string.IsNullOrWhiteSpace(masterList.Customer) || PPAPStoragePaths.IsMergedSentinel(masterList.Customer))
            return Result.Fail(ErrorCode.ValidationFailed,
                "The 'All customers' view is read-only — select a specific customer to edit.");
        try
        {
            _merged.SaveCustomerProjection(masterList.Customer, masterList);
            return Result.Ok();
        }
        catch (Exception ex)
        {
            return Result.Fail(ErrorCode.WriteFailed, $"Merged masterlist write-back failed: {ex.Message}");
        }
    }
}
