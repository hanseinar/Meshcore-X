using System.Globalization;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using MC1.Windows.ViewModels;

namespace MC1.Windows.Views;

public partial class AntennaCoverageView : UserControl
{
    public AntennaCoverageView()
    {
        InitializeComponent();
        Map.MapContextRequested += ShowContextMenu;
    }

    private void ShowContextMenu(double lat, double lon)
    {
        if (DataContext is not AntennaCoverageViewModel vm) return;
        var coords = string.Create(CultureInfo.InvariantCulture, $"{lat:0.000000}, {lon:0.000000}");
        var menu = new ContextMenu
        {
            ItemsSource = new object[]
            {
                new MenuItem { Header = coords, IsEnabled = false },
                new Separator(),
                new MenuItem { Header = L.T("Add antenna site here"), Command = new RelayCommand(() => vm.AddSiteAt(lat, lon)) },
                new MenuItem { Header = L.T("Copy coordinates"), Command = new AsyncRelayCommand(() => AppHost.Dialogs.CopyToClipboard(coords)) },
            },
        };
        menu.Open(Map);
    }
}
