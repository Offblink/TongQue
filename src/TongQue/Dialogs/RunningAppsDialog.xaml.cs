using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongQue.Core;

namespace TongQue.Dialogs;

public sealed partial class RunningAppsDialog : ContentDialog
{
    public RunningAppsDialog()
    {
        InitializeComponent();
    }

    public static async Task<string?> PickAsync(XamlRoot root, IReadOnlyList<RunningApp> apps)
    {
        var dialog = new RunningAppsDialog
        {
            Title = "从运行中选择",
            XamlRoot = root,
        };

        dialog.AppList.ItemsSource = apps;
        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary
            ? (dialog.AppList.SelectedItem as RunningApp)?.Path
            : null;
    }

    private void AppList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        IsPrimaryButtonEnabled = AppList.SelectedItem is RunningApp;
    }

    private void AppList_ItemClick(object sender, ItemClickEventArgs e)
    {
        AppList.SelectedItem = e.ClickedItem;
        IsPrimaryButtonEnabled = true;
    }
}
