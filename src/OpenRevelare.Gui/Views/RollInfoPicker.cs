using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using OpenRevelare.Gui.Services;
using OpenRevelare.Presentation.MacOS;

namespace OpenRevelare.Gui.Views;

internal sealed partial class RollInfoPicker : Window
{
    internal sealed record Entry(string Name, CanisterCatalog.Stock? Stock = null, string? Address = null, bool Added = false)
    {
        internal static Entry ForStock(CanisterCatalog.Stock stock) => new(stock.DisplayName, stock);

        internal bool Matches(string[] terms)
        {
            var fields = new[] { Name, Address, Stock?.Attrs.Manufacturer, Stock?.Attrs.Iso?.ToString(), Stock?.Notes }
                .Concat(Stock?.Tags ?? []);
            return terms.All(term => fields.Any(field => field?.Contains(term, StringComparison.CurrentCultureIgnoreCase) == true));
        }
    }

    internal static IEnumerable<Entry> Choices(IEnumerable<string?> values) => values
        .OfType<string>().Select(value => value.Trim()).Where(value => value.Length != 0)
        .Distinct(StringComparer.OrdinalIgnoreCase).Select(value => new Entry(value));

    internal RollInfoPicker(string title, string watermark, string addLabel, string fieldLabel,
        IEnumerable<Entry> choices, string current, string? selectedId = null, string? subtitle = null,
        bool searchAddresses = false, Action<string>? deleteCamera = null,
        CanisterCatalog.Stock? stockTemplate = null, Action<CanisterCatalog.Stock, CanisterCatalog.Stock>? stockEdited = null)
    {
        InitializeComponent();
        Title = PickerTitle.Text = Loc.T(title);
        Height = searchAddresses ? 500 : 560;
        PickerSubtitle.Text = subtitle;
        PickerSubtitleBadge.IsVisible = subtitle is not null;
        SearchField.Watermark = Loc.T(watermark);
        AutomationProperties.SetName(SearchField, SearchField.Watermark);
        AutomationProperties.SetName(AddChoice, Loc.T(addLabel));
        ToolTip.SetTip(AddChoice, Loc.T(addLabel));
        PickerHeader.PointerPressed += (_, e) =>
        {
            if (e.Source == PickerHeader && e.GetCurrentPoint(PickerHeader).Properties.IsLeftButtonPressed)
                BeginMoveDrag(e);
        };
        ClearChoice.IsVisible = !string.IsNullOrWhiteSpace(current);

        var art = new List<(CanisterCatalog.Stock Stock, Image Image)>();
        bool mapAvailable = searchAddresses && OperatingSystem.IsMacOS();
        var entries = new List<ListBoxItem>();
        bool closed = false;
        CancellationTokenSource? request = null;
        entries.AddRange(choices.OrderBy(choice => choice.Name, StringComparer.CurrentCultureIgnoreCase).Select(MakeRow));

        ClearChoice.Click += (_, _) => Close(new Entry(""));
        CancelPicker.Click += (_, _) => Close(null);
        ApplyChoice.Click += (_, _) => SelectCurrent();
        TypedLocation.Click += (_, _) => UseTypedLocation();
        ChoicesList.SelectionChanged += (_, _) => ApplyChoice.IsEnabled = ChoicesList.SelectedItem is ListBoxItem;
        ChoicesList.DoubleTapped += (_, e) =>
        {
            if (e.Source is Visual source && source.FindAncestorOfType<Button>(includeSelf: true) is null &&
                source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null)
                SelectCurrent();
        };
        ChoicesList.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || ChoicesList.SelectedItem is null) return;
            SelectCurrent();
            e.Handled = true;
        };
        SearchField.TextChanged += (_, _) => Refresh();
        SearchField.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Down || ChoicesList.Items.Count == 0) return;
            if (ChoicesList.SelectedIndex < 0) ChoicesList.SelectedIndex = 0;
            ChoicesList.ScrollIntoView(ChoicesList.SelectedItem!);
            ((ListBoxItem)ChoicesList.SelectedItem!).Focus(NavigationMethod.Directional);
            e.Handled = true;
        };
        AddChoice.Click += async (_, _) =>
        {
            if (stockTemplate is not null)
            {
                var draft = stockTemplate with { Name = SearchField.Text?.Trim() ?? "" };
                if (await new StockEditor(draft, adding: true).ShowDialog<CanisterCatalog.Stock?>(this) is { } added)
                    Close(Entry.ForStock(added) with { Added = true });
                return;
            }
            string? value = await new PromptDialog(Loc.T(addLabel), Loc.T(fieldLabel), SearchField.Text ?? "").ShowDialog<string?>(this);
            if (!string.IsNullOrWhiteSpace(value)) Close(FindOrAdd(value.Trim()));
        };
        Closed += (_, _) =>
        {
            closed = true;
            request?.Cancel();
            foreach (var (_, image) in art)
            {
                (image.Source as Bitmap)?.Dispose();
                image.Source = null;
            }
        };
        Refresh();
        ChoicesList.SelectedItem = selectedId is null
            ? entries.FirstOrDefault(row => ((Entry)row.Tag!).Name.Equals(current, StringComparison.OrdinalIgnoreCase))
            : entries.FirstOrDefault(row => ((Entry)row.Tag!).Stock?.Id == selectedId);
        Opened += async (_, _) =>
        {
            SearchField.Focus();
            // Loading every 4K canister in alphabetical order can leave search results
            // blank for seconds. Re-evaluate the visible rows after each decode.
            var pending = art.ToList();
            while (!closed && pending.Count > 0)
            {
                int index = pending.FindIndex(item =>
                    item.Image.TranslatePoint(new Point(0, item.Image.Height / 2), ChoicesList) is { } center &&
                    center.Y >= 0 && center.Y <= ChoicesList.Bounds.Height);
                if (index < 0) index = 0;
                var (stock, image) = pending[index];
                pending.RemoveAt(index);
                try
                {
                    var cutout = await Task.Run(() => CanisterCatalog.PickerPreview(stock));
                    if (closed) return;
                    image.Source = cutout.ToBitmap();
                }
                catch (Exception ex) when (ex is IOException or SixLabors.ImageSharp.ImageFormatException)
                {
                    Console.Error.WriteLine($"[canister] {stock.Id}: {ex.Message}");
                }
            }
        };

        void Refresh()
        {
            request?.Cancel();
            string query = SearchField.Text?.Trim() ?? "";
            TypedLocation.IsVisible = searchAddresses && query.Length > 0;
            string[] terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var matches = entries.Where(row => ((Entry)row.Tag!).Matches(terms)).ToArray();
            ShowRows(matches);
            EmptyTitle.Text = searchAddresses ? Loc.T(title) : Loc.T("没有匹配的选项");
            EmptyHint.Text = Loc.T(searchAddresses ? "搜索地点或地址，也可以直接保存输入内容。" : "点击搜索栏右侧的加号添加选项。");
            if (TypedLocation.IsVisible)
                TypedLocation.Content = EntryText(Loc.T("使用输入的地点"), query);
            SearchStatus.IsVisible = mapAvailable && query.Length > 0;
            if (SearchStatus.IsVisible)
            {
                SearchStatus.Text = Loc.T("正在搜索 Apple 地图…");
                request = new CancellationTokenSource();
                _ = LoadAddressesAsync(query, matches, request);
            }
        }

        async Task LoadAddressesAsync(string query, ListBoxItem[] matches, CancellationTokenSource pending)
        {
            try
            {
                await Task.Delay(550, pending.Token);
                var found = await MacOSAddressSearch.SearchAsync(query, pending.Token);
                if (pending.IsCancellationRequested || closed) return;
                SearchStatus.Text = Loc.T(found is null ? "暂时无法搜索 Apple 地图" : found.Length == 0 ? "Apple 地图没有找到匹配结果" : "Apple 地图结果");
                if (found is { Length: > 0 })
                    ShowRows(matches.Concat(found.Distinct().Select(item => MakeRow(new Entry(item.Name, Address: item.Address)))));
            }
            catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
            catch (Exception ex) when (ex is TimeoutException or System.Text.Json.JsonException)
            {
                if (!pending.IsCancellationRequested && !closed) SearchStatus.Text = Loc.T("暂时无法搜索 Apple 地图");
            }
            finally
            {
                if (ReferenceEquals(request, pending)) request = null;
                pending.Dispose();
            }
        }

        void ShowRows(IEnumerable<ListBoxItem> rows)
        {
            var selected = ChoicesList.SelectedItem as ListBoxItem;
            var displayed = rows.ToArray();
            ChoicesList.ItemsSource = displayed;
            if (selected is not null && displayed.Contains(selected)) ChoicesList.SelectedItem = selected;
            ChoicesList.IsVisible = ChoicesList.ItemCount > 0;
            EmptyResults.IsVisible = !ChoicesList.IsVisible && !TypedLocation.IsVisible;
            ApplyChoice.IsEnabled = ChoicesList.SelectedItem is ListBoxItem;
        }

        void SelectCurrent()
        {
            if (ChoicesList.SelectedItem is ListBoxItem { Tag: Entry choice }) Close(choice);
        }

        void UseTypedLocation()
        {
            if (SearchField.Text?.Trim() is { Length: > 0 } text) Close(FindOrAdd(text));
        }

        Entry FindOrAdd(string name) => entries.Select(row => (Entry)row.Tag!)
            .FirstOrDefault(choice => choice.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? new Entry(name, Added: true);

        ListBoxItem MakeRow(Entry choice)
        {
            var row = new ListBoxItem { Tag = choice, Content = EntryText(choice.Name, choice.Address) };
            AutomationProperties.SetName(row, choice.Name);
            if (choice.Stock is { } stock)
            {
                var image = new Image { Width = 48, Height = 60, Stretch = Stretch.Uniform };
                if (stock.HasArtwork) art.Add((stock, image));
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("66,*") };
                grid.Children.Add(image);
                row.Content = grid;
                ShowStock(stock);
                var edit = new MenuItem { Header = Loc.T("编辑胶片型号") };
                row.ContextMenu = new ContextMenu { Items = { edit } };
                edit.Click += async (_, _) =>
                {
                    var previous = ((Entry)row.Tag!).Stock!;
                    var edited = await new StockEditor(previous).ShowDialog<CanisterCatalog.Stock?>(this);
                    if (edited is null || closed) return;
                    stockEdited?.Invoke(previous, edited);
                    if (stockTemplate is not null && !edited.Matches(stockTemplate.TypeKey, stockTemplate.Tags[0]))
                        entries.Remove(row);
                    else
                    {
                        ShowStock(edited);
                        entries.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(((Entry)a.Tag!).Name, ((Entry)b.Tag!).Name));
                    }
                    Refresh();
                };

                void ShowStock(CanisterCatalog.Stock model)
                {
                    row.Tag = Entry.ForStock(model);
                    AutomationProperties.SetName(row, model.DisplayName);
                    string details = string.Join(" · ", (model.Attrs.Iso is int iso ? new[] { $"ISO {iso}" } : [])
                        .Concat(model.Tags).Concat(string.IsNullOrWhiteSpace(model.Notes) ? [] : new[] { model.Notes }));
                    if (grid.Children.Count > 1) grid.Children.RemoveAt(1);
                    var text = EntryText(model.DisplayName, details);
                    Grid.SetColumn(text, 1);
                    grid.Children.Add(text);
                }
            }
            else if (deleteCamera is not null)
            {
                var remove = new Button
                {
                    Classes = { "icon" }, Opacity = 0, IsHitTestVisible = false,
                    Content = new Controls.Icon { Data = (Geometry?)Application.Current?.FindResource("IcoClose"), Foreground = Brushes.White },
                };
                AutomationProperties.SetName(remove, Loc.T("删除相机型号"));
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                grid.Children.Add(EntryText(choice.Name, null));
                Grid.SetColumn(remove, 1);
                grid.Children.Add(remove);
                row.Content = grid;
                row.PointerEntered += (_, _) => { remove.Opacity = 1; remove.IsHitTestVisible = true; };
                row.PointerExited += (_, _) => { remove.Opacity = 0; remove.IsHitTestVisible = false; };
                remove.Click += (_, e) =>
                {
                    e.Handled = true;
                    deleteCamera(choice.Name);
                    if (choice.Name.Equals(current, StringComparison.OrdinalIgnoreCase)) ClearChoice.IsVisible = false;
                    entries.Remove(row);
                    Refresh();
                };
            }
            return row;
        }
    }

    private static StackPanel EntryText(string name, string? detail)
    {
        var text = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = name, FontWeight = FontWeight.Medium, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrWhiteSpace(detail))
        {
            var subtitle = new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap };
            subtitle.Classes.Add("muted");
            text.Children.Add(subtitle);
        }
        return text;
    }
}
