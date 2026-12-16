using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.Views;

internal sealed class StockEditor : Window
{
    internal StockEditor(CanisterCatalog.Stock stock, bool adding = false)
    {
        Title = Loc.T(adding ? "添加胶片型号" : "编辑胶片型号");
        Classes.Add("dialog");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 440;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        var form = new StackPanel { Spacing = 12, Margin = new Thickness(20) };
        Content = form;

        var name = Field("胶片型号", stock.Name);
        var brand = Field("厂商", stock.Attrs.Manufacturer);
        var iso = Field("ISO", stock.Attrs.Iso?.ToString(CultureInfo.InvariantCulture) ?? "");
        string[] types = ["彩色负片", "彩色反转片", "黑白负片", "黑白反转片"];
        var type = Choice("胶片类型", RollInfoDialog.FilmTypes.Select(t => Loc.T(t.Label)).ToArray(),
            Array.IndexOf(types, stock.Attrs.FilmType));
        var gauge = Choice("胶卷规格", ["135", "120"], stock.Tags.Contains("120") ? 1 : 0);
        type.IsEnabled = gauge.IsEnabled = !adding;
        var tags = Field("标签", string.Join("，", stock.Tags.Where(tag => tag is not ("135" or "120"))));
        var notes = Field("备注", stock.Notes);
        notes.AcceptsReturn = true;
        notes.TextWrapping = TextWrapping.Wrap;
        notes.Height = 68;
        var save = new Button { Content = Loc.T("保存"), Classes = { "primary" }, IsDefault = true };
        var cancel = new Button { Content = Loc.T("取消"), IsCancel = true };
        cancel.Click += (_, _) => Close(null);
        form.Children.Add(DialogLayout.Actions(cancel, save));
        void Validate()
        {
            save.IsEnabled = !string.IsNullOrWhiteSpace(name.Text) &&
                (string.IsNullOrWhiteSpace(iso.Text) || int.TryParse(iso.Text, out int speed) && speed > 0);
        }
        name.TextChanged += (_, _) => Validate();
        iso.TextChanged += (_, _) => Validate();
        Validate();
        save.Click += (_, _) =>
        {
            string[] labels = (tags.Text ?? "").Split([',', '，', '、'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            Close(stock with
            {
                Name = name.Text!.Trim(),
                Attrs = new(brand.Text?.Trim() ?? "", types[type.SelectedIndex], int.TryParse(iso.Text, out int speed) ? speed : null),
                Tags = labels.Where(tag => tag is not ("135" or "120")).Prepend(gauge.SelectedIndex == 1 ? "120" : "135").Distinct().ToArray(),
                Notes = notes.Text?.Trim() ?? "",
            });
        };
        Opened += (_, _) => name.Focus();

        TextBox Field(string key, string text)
        {
            var input = new TextBox { Text = text };
            Row(key, input);
            return input;
        }

        ComboBox Choice(string key, string[] values, int index)
        {
            var picker = new ComboBox { ItemsSource = values, SelectedIndex = Math.Max(0, index), HorizontalAlignment = HorizontalAlignment.Stretch };
            Row(key, picker);
            return picker;
        }

        void Row(string key, Control control)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("100,*") };
            row.Children.Add(new TextBlock { Text = Loc.T(key), VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(control, 1);
            AutomationProperties.SetName(control, Loc.T(key));
            row.Children.Add(control);
            form.Children.Add(row);
        }
    }
}
