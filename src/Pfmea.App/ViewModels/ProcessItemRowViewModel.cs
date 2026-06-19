using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Pfmea.Domain.Models;

namespace Pfmea.App.ViewModels;

public partial class ProcessItemRowViewModel : ObservableObject
{
    /// <summary>Underlying process item used by View/Details/Add/Delete/Move. For a single-customer group
    /// this IS the real ProcessItem (reference equality is what Move/Delete rely on). For a multi-customer
    /// group (the read-only "All customers" view) it is a combined snapshot whose Rows concatenate every
    /// customer's rows so View shows them all.</summary>
    public ProcessItem Source { get; }
    public string Code { get; }
    public string Name { get; }
    public string Display => string.IsNullOrEmpty(Code) ? Name : $"{Code} - {Name}";
    public int RowCount { get; }

    /// <summary>Origin-customer tag column. Lists every customer carrying this Code, each with its remark
    /// in parentheses when present (e.g. "M1(Remark), S1, SIX"). In a per-customer view it is the one
    /// selected customer; in the merged "All customers" view all of them appear on this single row.</summary>
    public string Tag { get; }

    public ProcessItemRowViewModel(ProcessItem item) : this(new[] { item }) { }

    public ProcessItemRowViewModel(IReadOnlyList<ProcessItem> group)
    {
        var first = group[0];
        Code = first.Code;
        Name = first.Name;
        RowCount = group.Sum(g => g.Rows.Count);
        Tag = string.Join(", ", group.Select(FormatCustomer));

        Source = group.Count == 1
            ? first
            : new ProcessItem
            {
                Code = first.Code,
                Name = first.Name,
                Customer = string.Empty,
                Rows = group.SelectMany(g => g.Rows).ToList()
            };
    }

    private static string FormatCustomer(ProcessItem item)
    {
        var remark = item.Rows
            .Select(r => r.Remark)
            .FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
        return string.IsNullOrWhiteSpace(remark) ? item.Customer : $"{item.Customer}({remark})";
    }
}
