using Avalonia.Controls;
using Avalonia.Interactivity;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenRevelare.Gui.Models;
using static OpenRevelare.Gui.Models.FrameSyncFields;

namespace OpenRevelare.Gui.Views;

public partial class SyncDialog : Window
{
    private readonly SyncDialogOption[] _options = [];

    public SyncDialog() => InitializeComponent();

    internal SyncDialog(string title, string source, IReadOnlyList<SyncDialogGroup> groups, FrameSyncFields defaults) : this()
    {
        TargetTitle.Text = title;
        SourceText.Text = source;
        ToolTip.SetTip(SourceText, source);
        Groups.ItemsSource = groups;
        _options = groups.SelectMany(group => group.Options).ToArray();
        foreach (var option in _options)
        {
            option.Checked = option.Available && defaults.HasFlag(option.Field);
            option.PropertyChanged += (_, _) => OnOptionChanged(option);
        }
        UpdateApply();
    }

    private void UpdateApply() => ApplyButton.IsEnabled = _options.Any(o => o.Checked && o.Available);

    private static FrameSyncFields ConflictingFields(FrameSyncFields field) => field switch
    {
        AutoCalibrate => FilmBase | DMin | DMax,
        FilmBase or DMin or DMax => AutoCalibrate,
        AutoSplit => Split,
        Split => AutoSplit,
        _ => None,
    };

    private void OnOptionChanged(SyncDialogOption option)
    {
        if (option.Checked && option.Available)
        {
            var conflicts = ConflictingFields(option.Field);
            foreach (var other in _options.Where(o => (o.Field & conflicts) != 0)) other.Checked = false;
        }
        UpdateApply();
    }

    private void OnSelectAllClick(object? sender, RoutedEventArgs e)
    {
        var available = _options.Where(o => o.Available).Aggregate(None, (fields, option) => fields | option.Field);
        var chosen = _options.Where(o => o.Available && o.Checked).Aggregate(None, (fields, option) => fields | option.Field);
        // Keep any explicit automatic choice. By default prefer copying when both are available.
        foreach (var automatic in new[] { AutoCalibrate, AutoSplit })
        {
            var conflicts = ConflictingFields(automatic);
            if ((available & conflicts) == 0) continue;
            available &= chosen.HasFlag(automatic) ? ~conflicts : ~automatic;
        }
        foreach (var option in _options) option.Checked = (available & option.Field) != 0;
    }
    private void OnClearAllClick(object? sender, RoutedEventArgs e)
    {
        foreach (var option in _options) option.Checked = false;
    }
    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(FrameSyncFields.None);
    private void OnApplyClick(object? sender, RoutedEventArgs e) => Close(_options.Where(o => o.Checked && o.Available)
        .Aggregate(FrameSyncFields.None, (fields, option) => fields | option.Field));
}

internal sealed record SyncDialogGroup(string Title, IReadOnlyList<SyncDialogOption> Options);

internal sealed partial class SyncDialogOption : ObservableObject
{
    internal FrameSyncFields Field { get; }
    public string Name { get; }
    public string Summary { get; }
    public bool Available { get; }
    [ObservableProperty] private bool _checked;

    internal SyncDialogOption(FrameSyncFields field, string name, string summary, bool available = true)
    {
        Field = field;
        Name = Loc.T(name);
        Summary = summary;
        Available = available;
    }
}
