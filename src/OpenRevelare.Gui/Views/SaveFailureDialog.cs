using Avalonia.Controls;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.Views;

public enum SaveFailureChoice { Cancel, Retry, Recovery, Discard }

internal sealed class SaveFailureDialog : Window
{
    public SaveFailureDialog(string detail)
    {
        Classes.Add("hasHeading");
        Title = Loc.T("工程尚未保存");
        Width = 580; MinWidth = 360; MinHeight = 220; MaxHeight = 520;
        SizeToContent = SizeToContent.Height;
        CanResize = false; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var buttons = new List<Button>();
        foreach (var (label, choice) in new[]
        {
            (Loc.T("继续编辑"), SaveFailureChoice.Cancel),
            (Loc.T("另存恢复副本"), SaveFailureChoice.Recovery),
            (Loc.T("放弃未保存修改并关闭"), SaveFailureChoice.Discard),
            (Loc.T("重试保存"), SaveFailureChoice.Retry),
        })
        {
            var button = new Button { Content = label };
            button.IsCancel = choice == SaveFailureChoice.Cancel;
            button.IsDefault = choice == SaveFailureChoice.Retry;
            if (choice == SaveFailureChoice.Retry) button.Classes.Add("primary");
            if (choice == SaveFailureChoice.Discard) button.Classes.Add("destructive");
            button.Click += (_, _) => Close(choice);
            buttons.Add(button);
        }
        var details = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = Title, Classes = { "dialogTitle" } },
                new TextBlock { Text = Loc.T("保存失败，修改仍保留在内存中。请重试或另存恢复副本。"), TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new SelectableTextBlock { Text = detail, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
            },
        };
        // Recovery actions must remain reachable even when an error contains several long paths.
        Content = DialogLayout.Compose(details, DialogLayout.Actions(buttons.ToArray()));
    }
}
