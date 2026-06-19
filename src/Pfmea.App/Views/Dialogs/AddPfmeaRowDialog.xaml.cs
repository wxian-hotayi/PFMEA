using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Pfmea.Domain.Models;

namespace Pfmea.App.Views.Dialogs;

public partial class AddPfmeaRowDialog : Window
{
    private readonly ProcessItem _parent;
    private readonly Dictionary<string, Func<string?>> _getters = new();
    private FrameworkElement? _firstInput;

    public PfmeaRow? ResultRow { get; private set; }

    public AddPfmeaRowDialog(ProcessItem parent, string sourceLabel)
    {
        InitializeComponent();
        _parent = parent;

        HeaderTabLabel.Text = sourceLabel.ToUpperInvariant();
        HeaderCode.Text     = string.IsNullOrWhiteSpace(parent.Code) ? "—" : parent.Code;
        HeaderName.Text     = string.IsNullOrWhiteSpace(parent.Name) ? "(unnamed process item)" : parent.Name;

        BuildForm();

        Loaded += (_, _) => _firstInput?.Focus();
    }

    private void BuildForm()
    {
        var labelStyle = (Style)Application.Current.FindResource("T.SectionLabel");
        var inputStyle = (Style)Application.Current.FindResource("TextBox.Multiline");

        int tab = 0;
        foreach (var def in PfmeaColumnSchema.Columns)
        {
            // The form is built from the one unified schema. ReadOnly columns (Customer / Process
            // Item Code / Process Item) are not collected from the user — Customer is backfilled by
            // PfmeaJson.EnsureCanonicalShape on save, and Code/Name are set from the parent item in
            // OnConfirmClick. Remark is editable text and IS included.
            if (def.Kind == PfmeaColumnKind.ReadOnly)
                continue;

            var label = new TextBlock
            {
                Text = def.Header.ToUpperInvariant(),
                Style = labelStyle,
                Margin = new Thickness(0, tab == 0 ? 0 : 18, 0, 6),
            };
            FormStack.Children.Add(label);

            FrameworkElement input = def.Kind switch
            {
                PfmeaColumnKind.Scaling => BuildScalingField(def, tab),
                _                       => BuildTextField(def, inputStyle, tab),
            };
            FormStack.Children.Add(input);
            _firstInput ??= input;
            tab++;
        }
    }

    private FrameworkElement BuildTextField(PfmeaColumnDef def, Style inputStyle, int tab)
    {
        var tb = new TextBox { Style = inputStyle, TabIndex = tab };
        _getters[def.Property] = () => string.IsNullOrWhiteSpace(tb.Text) ? null : tb.Text;
        return tb;
    }

    private FrameworkElement BuildScalingField(PfmeaColumnDef def, int tab)
    {
        var editor = new ScalingValueEditor { TabIndex = tab };
        _getters[def.Property] = () => editor.Value;
        return editor;
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        var row = new PfmeaRow
        {
            ProcessItemCode = _parent.Code,
            ProcessItemName = _parent.Name,
        };

        foreach (var (property, getter) in _getters)
            PfmeaRowProperties.Set(row, property, getter());

        ResultRow = row;
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();

    private static class PfmeaRowProperties
    {
        private static readonly Dictionary<string, PropertyInfo> Cache = new();

        public static void Set(PfmeaRow target, string propertyName, string? value)
        {
            if (!Cache.TryGetValue(propertyName, out var pi))
            {
                pi = typeof(PfmeaRow).GetProperty(propertyName)!;
                Cache[propertyName] = pi;
            }
            pi.SetValue(target, value);
        }
    }
}
