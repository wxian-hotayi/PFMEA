using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Pfmea.Domain.Models;

namespace Pfmea.App.ViewModels;

/// <summary>
/// Read-only view of a saved model: cover fields plus, for each PFMEA sheet, the full set of process
/// items and their rows (rendered by <c>ModelSheetView</c> as one Excel-like grid per tab). Carries the
/// per-sheet header colours so the grids match the Excel header colouring + colour-group filtering.
///
/// Optionally (Masterlist View usage only) carries a customer filter: when <see cref="Customers"/> is
/// non-empty, the displayed Smt/Be/ShippingItems are filtered in memory by <c>ProcessItem.Customer</c>
/// against <see cref="SelectedCustomer"/>. When <see cref="Customers"/> is empty (model-view usage),
/// behaviour is identical to before — all items, no filter.
/// </summary>
public partial class ModelViewViewModel : ObservableObject
{
    public string ModelName { get; }
    public CoverTabViewModel CoverTab { get; }

    // Full, unfiltered per-sheet items (loaded once).
    private readonly IReadOnlyList<ProcessItem> _allSmtItems;
    private readonly IReadOnlyList<ProcessItem> _allBeItems;
    private readonly IReadOnlyList<ProcessItem> _allShippingItems;

    /// <summary>Optional customer filter buttons (empty for model-view usage = no filter shown).</summary>
    public ObservableCollection<string> Customers { get; } = new();

    /// <summary>True only for Masterlist-View usage (customer buttons supplied); false for model views.</summary>
    public bool ShowCustomerFilter => Customers.Count > 0;

    /// <summary>Selected customer filter. null/empty or not in <see cref="Customers"/> = show ALL rows.</summary>
    [ObservableProperty] private string? _selectedCustomer;

    /// <summary>Displayed (filtered) items per sheet. When no customer is selected, these are the full lists.</summary>
    public IReadOnlyList<ProcessItem> SmtItems => Filter(_allSmtItems);
    public IReadOnlyList<ProcessItem> BeItems => Filter(_allBeItems);
    public IReadOnlyList<ProcessItem> ShippingItems => Filter(_allShippingItems);

    public IReadOnlyList<string?>? SmtColors { get; }
    public IReadOnlyList<string?>? BeColors { get; }
    public IReadOnlyList<string?>? ShippingColors { get; }

    /// <summary>Existing constructor — unchanged behaviour for model views (no customer filter).</summary>
    public ModelViewViewModel(
        string modelName, PfmeaMasterList model,
        IReadOnlyDictionary<string, List<string?>>? headerColors)
    {
        ModelName = modelName;

        // Read-only cover: no edit/apply affordances.
        CoverTab = new CoverTabViewModel { ShowApplyControls = false, ShowEditControls = false };
        CoverTab.Load(model.Cover);

        _allSmtItems = ItemsOf(model, "SMT");
        _allBeItems = ItemsOf(model, "BE");
        _allShippingItems = ItemsOf(model, "Shipping");

        SmtColors = ColorsOf(headerColors, "SMT");
        BeColors = ColorsOf(headerColors, "BE");
        ShippingColors = ColorsOf(headerColors, "Shipping");
    }

    /// <summary>Masterlist-View overload — adds an in-memory customer filter over the full masterlist.</summary>
    public ModelViewViewModel(
        string modelName, PfmeaMasterList fullMasterList,
        IReadOnlyDictionary<string, List<string?>>? headerColors,
        IEnumerable<string> customers, string? initialCustomer)
        : this(modelName, fullMasterList, headerColors)
    {
        foreach (var c in customers)
            Customers.Add(c);

        // Default to the main-page selection when it is one of the filter buttons (including the ALL
        // sentinel, which means "show all rows"); leave unselected only when it isn't in the list.
        if (initialCustomer != null && Customers.Contains(initialCustomer))
            SelectedCustomer = initialCustomer;
    }

    /// <summary>True when a specific customer filter is active.
    /// Returns false when no customer is selected OR when the ALL sentinel is selected (show all rows).</summary>
    private bool HasActiveFilter =>
        SelectedCustomer != null
        && Customers.Contains(SelectedCustomer)
        && SelectedCustomer != MainViewModel.AllCustomers;

    private IReadOnlyList<ProcessItem> Filter(IReadOnlyList<ProcessItem> items)
    {
        if (!HasActiveFilter) return items;
        return items
            .Where(i => string.Equals(i.Customer, SelectedCustomer, StringComparison.Ordinal))
            .ToList();
    }

    partial void OnSelectedCustomerChanged(string? value)
    {
        OnPropertyChanged(nameof(SmtItems));
        OnPropertyChanged(nameof(BeItems));
        OnPropertyChanged(nameof(ShippingItems));
    }

    private static IReadOnlyList<ProcessItem> ItemsOf(PfmeaMasterList model, string key) =>
        model.Sheets.TryGetValue(key, out var sheet) ? sheet.ProcessItems : new List<ProcessItem>();

    private static IReadOnlyList<string?>? ColorsOf(
        IReadOnlyDictionary<string, List<string?>>? headerColors, string key) =>
        headerColors != null && headerColors.TryGetValue(key, out var c) ? c : null;
}
