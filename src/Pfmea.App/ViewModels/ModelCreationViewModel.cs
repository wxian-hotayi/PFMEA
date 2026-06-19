using System.Linq;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using Pfmea.Domain.Models;
using Pfmea.Services.Models;
using Pfmea.Services.Revisions;

namespace Pfmea.App.ViewModels;

/// <summary>
/// Drives the Model Creation window: an in-memory draft (cover + process tabs) that only touches
/// disk when the user clicks Save As Model.
/// </summary>
public partial class ModelCreationViewModel : ObservableObject
{
    private readonly IModelService _modelService;
    private readonly PfmeaMasterList _draft;
    private readonly PfmeaMasterList _masterlist;
    private readonly string _customer;
    private readonly string _masterlistXlsxPath;
    private readonly bool _isExistingModel;

    public string ModelName { get; }
    public string Customer => _customer;

    /// <summary>"Update" when modifying an existing model, "Save As Model" when creating a new one.</summary>
    public string SaveButtonText => _isExistingModel ? "Update" : "Save As Model";
    public string WindowTitle => _isExistingModel ? "Edit Model" : "Create Model";

    public CoverTabViewModel CoverTab { get; }
    public ModelSheetTabViewModel SmtTab { get; }
    public ModelSheetTabViewModel BeTab { get; }
    public ModelSheetTabViewModel ShippingTab { get; }

    public ModelCreationViewModel(
        IModelService modelService,
        string customer,
        string modelName,
        PfmeaMasterList draft,
        PfmeaMasterList masterlist,
        string masterlistXlsxPath,
        IReadOnlyDictionary<string, List<string?>>? headerColorsBySheet,
        bool isExistingModel)
    {
        _modelService = modelService;
        _customer = customer;
        ModelName = modelName;
        _draft = draft;
        _masterlist = masterlist;
        _masterlistXlsxPath = masterlistXlsxPath;
        _isExistingModel = isExistingModel;

        // The cover template (field titles) is inherited from the Masterlist and stays fixed here;
        // the user only fills in the values. So hide Edit/Add/Delete and allow value entry only.
        CoverTab = new CoverTabViewModel
        {
            ShowApplyControls = false,
            ShowEditControls = false,
            AllowValueEdit = true,
        };
        CoverTab.Load(_draft.Cover);

        SmtTab      = MakeSheet("PFMEA (SMT)", "SMT", headerColorsBySheet);
        BeTab       = MakeSheet("PFMEA (BE)", "BE", headerColorsBySheet);
        ShippingTab = MakeSheet("PFMEA (Shipping)", "Shipping", headerColorsBySheet);
    }

    private ModelSheetTabViewModel MakeSheet(
        string title, string key, IReadOnlyDictionary<string, List<string?>>? headerColors)
    {
        var draftSheet = _draft.Sheets[key];
        var masterlistSheet = _masterlist.Sheets.TryGetValue(key, out var ms) ? ms : new PfmeaSheet();
        var colors = headerColors != null && headerColors.TryGetValue(key, out var c) ? c : null;
        // View (read-only row inspection) is always available now that it's no longer a separate
        // entry point on the Models page — it lives inside the Edit window in both create and edit modes.
        return new ModelSheetTabViewModel(title, draftSheet, masterlistSheet, colors, showViewButton: true);
    }

    /// <summary>Sets the owner window for the dialogs each sheet tab opens.</summary>
    public void SetOwner(Window owner)
    {
        SmtTab.Owner = owner;
        BeTab.Owner = owner;
        ShippingTab.Owner = owner;
    }

    private int TotalProcessItems() =>
        _draft.Sheets.Values.Sum(s => s.ProcessItems.Count);

    /// <summary>
    /// Validates, confirms, then writes JSON + Excel via the model service. Returns true when the
    /// model was saved (the window should close). On any validation/lock failure it warns and
    /// returns false so the window stays open with the draft intact.
    /// </summary>
    public bool SaveAsModel()
    {
        if (CoverTab.Fields.Count == 0)
        {
            Warn("Add at least one Cover Page field before saving the model.");
            return false;
        }

        if (TotalProcessItems() == 0)
        {
            Warn("Add at least one process item before saving the model.");
            return false;
        }

        if (_modelService.IsModelXlsxLocked(_customer, ModelName))
        {
            Warn($"The model Excel file '{ModelName}.xlsx' is currently open.\n" +
                 "Please close it before saving, then try again.");
            return false;
        }

        var verb = _isExistingModel ? "Update" : "Save";
        var confirm = MessageBox.Show(
            $"{verb} model '{ModelName}'?\n\nThis writes the model JSON and generates {ModelName}.xlsx.",
            _isExistingModel ? "Confirm Update" : "Confirm Save As Model",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.OK) return false;

        _draft.Customer = _customer;
        _draft.Cover = CoverTab.ToCoverInfo();

        var action = _isExistingModel ? "Update Model" : "Create Model";
        var detail = _isExistingModel ? "Model updated from the edit window" : "Model created";
        var res = _modelService.SaveModel(_customer, ModelName, _masterlistXlsxPath, _draft,
            new AuditContext(action, ModelName, detail));
        if (!res.IsSuccess)
        {
            MessageBox.Show(res.ErrorMessage ?? "Save failed.", "Save As Model",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        return true;
    }

    public bool HasDraftContent() =>
        TotalProcessItems() > 0 || CoverTab.Fields.Count > 0;

    private static void Warn(string message) =>
        MessageBox.Show(message, "Save As Model", MessageBoxButton.OK, MessageBoxImage.Warning);
}
