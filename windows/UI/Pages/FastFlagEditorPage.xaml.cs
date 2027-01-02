using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BloxCode.Core;

namespace BloxCode.UI.Pages;

/// <summary>One editable row. The page owns validation because duplicates need the whole list.</summary>
public sealed class FlagEntry(string name, string value, Action<FlagEntry> changed, Action selectionChanged) : INotifyPropertyChanged
{
    private string _name = name, _value = value;
    private bool _isChecked;

    public string Name
    {
        get => _name;
        set
        {
            value = value.Trim();
            if (_name == value) return;
            _name = value;
            changed(this);
        }
    }

    public string Value
    {
        get => _value;
        set
        {
            value = FastFlagValidator.Normalize(_name, value);
            if (_value == value) return;
            _value = value;
            changed(this);
        }
    }

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value) return;
            _isChecked = value;
            Raise(nameof(IsChecked));
            // Selection is UI-only: no need to revalidate or save the whole list.
            selectionChanged();
        }
    }

    public FlagKind Kind => FastFlagValidator.KindOf(Name);
    public string KindText => FastFlagValidator.Describe(Kind);
    public bool IsBool => Kind == FlagKind.Bool && Value is "True" or "False";
    public bool IsPreset => FastFlagPresets.PresetFlags.Contains(Name);
    /// <summary>For a screen reader, which would hear a list of buttons all called "Delete".</summary>
    public string DeleteName => L.F($"Delete {Name}");
    public string ValueName => L.F($"Value of {Name}");

    public bool BoolValue
    {
        get => Value == "True";
        set => Value = value ? "True" : "False";
    }

    public string? NameError { get; set; }
    public string? ValueError { get; set; }
    public string? Error => NameError is not null ? L.F($"Not saved: {NameError}") : ValueError;
    public bool HasError => Error is not null;
    public bool HasNameError => NameError is not null;
    public bool HasValueError => !HasNameError && ValueError is not null;
    /// <summary>Valid but pointless: Roblox drops local flags that aren't on its allow-list.</summary>
    public bool IsIgnored => !HasError && !FastFlagPresets.IsAllowlisted(Name);

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Raise(string? property = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property ?? string.Empty));
}

public partial class FastFlagEditorPage : UserControl
{
    private const string AllowlistUrl = "https://devforum.roblox.com/t/allowlist-for-local-client-configuration-via-fast-flags/3966569";

    private readonly MainWindow _window;
    private readonly ObservableCollection<FlagEntry> _entries = new();
    private readonly ICollectionView _view;
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private bool _bulk;

    public FastFlagEditorPage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);

        foreach (var (name, value) in Store.Settings.FastFlags.OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase))
            _entries.Add(NewEntry(name, value));

        _view = CollectionViewSource.GetDefaultView(_entries);
        _view.Filter = Matches;
        FlagList.ItemsSource = _view;

        _toastTimer.Tick += (_, _) => { Toast.Text = ""; _toastTimer.Stop(); };

        Revalidate();
        RefreshChrome();
    }

    private bool Matches(object item)
    {
        var entry = (FlagEntry)item;
        if (entry.IsPreset && ShowPresets.IsChecked != true)
            return false;

        string query = SearchBox.Text.Trim();
        return query.Length == 0
               || entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
               || entry.Value.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private IEnumerable<FlagEntry> Visible => _view.Cast<FlagEntry>();

    private FlagEntry NewEntry(string name, string value) => new(name, value, OnEntryChanged, () =>
    {
        if (!_bulk) RefreshChrome();
    });

    private void OnEntryChanged(FlagEntry entry)
    {
        if (_bulk) return;
        Revalidate();
        Save();
        RefreshChrome();
    }

    /// <summary>Recomputes every row's errors (duplicates depend on the whole list) and refreshes bindings.</summary>
    private void Revalidate()
    {
        // The first row with a name owns it; only later copies are flagged, so the original keeps saving.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in _entries)
        {
            entry.NameError = FastFlagValidator.ValidateName(entry.Name)
                              ?? (!seen.Add(entry.Name) ? L.T("an entry for this flag name already exists.") : null);
            if (entry.NameError is not null && entry.NameError.Length > 0)
                entry.NameError = char.ToLowerInvariant(entry.NameError[0]) + entry.NameError[1..];
            entry.ValueError = entry.NameError is null ? FastFlagValidator.ValidateValue(entry.Name, entry.Value) : null;
            entry.Raise();
        }
    }

    /// <summary>Rows with a bad or duplicate name stay on screen but out of ClientAppSettings.json.</summary>
    private void Save()
    {
        var flags = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in _entries)
            if (entry.NameError is null)
                flags[entry.Name] = entry.Value;

        FastFlagPresets.ReplaceAll(flags);
        Store.SaveSettings();
    }

    private void RefreshChrome()
    {
        var visible = Visible.ToList();
        int selected = visible.Count(e => e.IsChecked);
        int hiddenPresets = ShowPresets.IsChecked == true ? 0 : _entries.Count(e => e.IsPreset);
        int problems = _entries.Count(e => e.HasError);

        ExportButton.IsEnabled = Store.Settings.FastFlags.Count > 0;
        DeleteButton.IsEnabled = selected > 0;
        DeleteButton.Content = selected > 0 ? L.F($"Delete {selected}") : L.T("Delete");
        SelectAll.IsChecked = visible.Count > 0 && selected == visible.Count ? true : selected == 0 ? false : null;

        bool searching = SearchBox.Text.Trim().Length > 0;
        EmptyState.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Header.Visibility = SearchBox.Visibility = visible.Count == 0 && !searching ? Visibility.Hidden : Visibility.Visible;
        EmptyTitle.Text = searching ? L.T("Nothing matches your search") : L.T("No flags of your own yet");
        EmptyText.Text = searching ? L.T("Try part of the name or the value.") : L.T("Add one by name, or paste a whole JSON config.");

        var parts = new List<string> { _entries.Count == 1 ? L.T("1 flag") : L.F($"{_entries.Count} flags") };
        if (hiddenPresets > 0) parts.Add(hiddenPresets == 1 ? L.T("1 from the Graphics page hidden") : L.F($"{hiddenPresets} from the Graphics page hidden"));
        if (problems > 0) parts.Add(problems == 1 ? L.T("1 needs attention") : L.F($"{problems} need attention"));
        Summary.Text = string.Join(", ", parts);
    }

    private void ShowToast(string text, bool failed = false)
    {
        Toast.SetResourceReference(TextBlock.ForegroundProperty, failed ? "Brush.Danger" : "Brush.Success");
        Toast.Text = text;
        Toast.Announce();
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    /// <summary>The columns' names stay over their columns when the list gets a scrollbar.</summary>
    private void OnListScroll(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource is ScrollViewer { TemplatedParent: ItemsControl })   // and not a text box in a row
            Header.Padding = new Thickness(0, 0, Math.Max(0, FlagList.ActualWidth - e.ViewportWidth), 0);
    }

    private void OnAddNew(object sender, RoutedEventArgs e)
    {
        var dialog = new AddFlagDialog(_window, _entries.Select(x => x.Name).ToHashSet(StringComparer.Ordinal));
        if (dialog.ShowDialog() != true)
            return;

        _bulk = true;
        FlagEntry? last = null;
        foreach (var (name, value) in dialog.Result)
        {
            var existing = _entries.FirstOrDefault(x => x.Name == name);
            if (existing is not null)
            {
                existing.Value = value;
                last = existing;
            }
            else
            {
                last = NewEntry(name, value);
                _entries.Add(last);
            }
        }
        _bulk = false;

        // Make sure what was just added is visible, then point at it.
        if (last is not null && !Matches(last))
        {
            SearchBox.Text = "";
            if (last.IsPreset) ShowPresets.IsChecked = true;
        }
        _view.Refresh();
        OnEntryChanged(last!);
        if (last is not null)
            Dispatcher.InvokeAsync(() => ScrollTo(last), DispatcherPriority.Loaded);

        ShowToast(dialog.Result.Count == 1 ? L.T("Flag added.") : L.F($"{dialog.Result.Count} flags imported."));
    }

    /// <summary>By its number: a row far down the list isn't made until the list gets there, so there is nothing yet to bring into view.</summary>
    private void ScrollTo(FlagEntry entry)
    {
        if (FlagList.Template.FindName("Rows", FlagList) is ItemsPresenter rows && VisualTreeHelper.GetChildrenCount(rows) > 0
            && VisualTreeHelper.GetChild(rows, 0) is VirtualizingPanel panel && FlagList.Items.IndexOf(entry) is >= 0 and var index)
            panel.BringIndexIntoViewPublic(index);
    }

    private void OnDeleteSelected(object sender, RoutedEventArgs e)
    {
        var doomed = Visible.Where(x => x.IsChecked).ToList();
        if (doomed.Count == 0)
            return;
        if (doomed.Count > 1 && !MessageDialog.Ask(_window, L.F($"Delete {doomed.Count} flags?"), string.Join(", ", doomed.Take(6).Select(x => x.Name)) + (doomed.Count > 6 ? "…" : ""), L.T("Delete"), L.T("Cancel"), danger: true))
            return;

        _bulk = true;
        foreach (var entry in doomed)
            _entries.Remove(entry);
        _bulk = false;
        Revalidate();
        Save();
        RefreshChrome();
        ShowToast(doomed.Count == 1 ? L.T("Flag deleted.") : L.F($"{doomed.Count} flags deleted."));
    }

    private void OnDeleteRow(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FlagEntry entry } button)
        {
            bool keyboard = button.IsKeyboardFocused;
            int at = FlagList.Items.IndexOf(entry);
            _entries.Remove(entry);
            Revalidate();
            Save();
            RefreshChrome();
            ShowToast(L.T("Flag deleted."));
            if (keyboard)
                FocusDelete(at);
        }
    }

    /// <summary>The button went with its row, and the keyboard would go back to the top of the window: on to the row that is there now.</summary>
    private void FocusDelete(int at)
    {
        at = Math.Min(at, FlagList.Items.Count - 1);
        FlagList.UpdateLayout();
        if (at >= 0 && FlagList.ItemContainerGenerator.ContainerFromIndex(at) is { } row && Access.Inside<Button>(row).LastOrDefault() is { } next)
            next.Focus();
        else if (!SearchBox.Focus())
            AddButton.Focus();
    }

    /// <summary>The keyboard goes from one Delete to the next, so Enter held down a moment too long would delete them all.</summary>
    private void OnListKeyDown(object sender, KeyEventArgs e) =>
        e.Handled = e is { IsRepeat: true, Key: Key.Enter, OriginalSource: Button };

    private void OnSelectAll(object sender, RoutedEventArgs e)
    {
        // Clicking an indeterminate box selects everything, like most file managers.
        bool select = Visible.Any(x => !x.IsChecked);
        _bulk = true;
        foreach (var entry in Visible)
            entry.IsChecked = select;
        _bulk = false;
        RefreshChrome();
    }

    private void OnExport(object sender, RoutedEventArgs e)
    {
        string json = JsonSerializer.Serialize(Store.Settings.FastFlags, new JsonSerializerOptions { WriteIndented = true });
        bool copied = Shell.TryCopy(json);
        ShowToast(copied ? L.T("Copied to clipboard.") : L.T("The clipboard is busy. Try again."), failed: !copied);
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (_view is null) return;
        _view.Refresh();
        RefreshChrome();
    }

    private void OnShowPresetsChanged(object sender, RoutedEventArgs e)
    {
        if (_view is null) return;
        _view.Refresh();
        RefreshChrome();
    }

    private void OnBack(object sender, RoutedEventArgs e) => _window.ShowPage(new FastFlagsPage(_window));

    private void OnAllowlistLink(object sender, RoutedEventArgs e) =>
        Shell.Open(AllowlistUrl, Window.GetWindow(this));
}
