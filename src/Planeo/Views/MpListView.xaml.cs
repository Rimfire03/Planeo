using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Planeo.ViewModels;

namespace Planeo.Views;

public partial class MpListView : UserControl
{
    public MpListView() => InitializeComponent();

    /// <summary>Menu déroulant des familles : celles du corps de métier, « Aucune famille » et « Nouvelle famille… » (qui
    /// demande le nom).</summary>
    private static ContextMenu BuildFamilleMenu(MpRow row, MpListViewModel vm)
    {
        var menu = new ContextMenu();
        void Apply(string? famille) => vm.SetFamille(row, famille);

        foreach (var name in vm.Familles)
        {
            var item = new MenuItem { Header = name, FontWeight = name == row.Famille ? FontWeights.SemiBold : FontWeights.Normal };
            item.Click += (_, _) => Apply(name);
            menu.Items.Add(item);
        }
        if (vm.Familles.Count > 0) menu.Items.Add(new Separator());

        var none = new MenuItem { Header = "Aucune famille", IsEnabled = row.Famille.Length > 0 };
        none.Click += (_, _) => Apply(null);
        menu.Items.Add(none);

        var create = new MenuItem { Header = "Nouvelle famille…" };
        create.Click += (_, _) => vm.NewFamille(row);
        menu.Items.Add(create);
        return menu;
    }

    /// <summary>Clic droit sur la cellule « Famille » (mode édition seulement).</summary>
    private void Famille_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement cell || cell.DataContext is not MpRow row || DataContext is not MpListViewModel vm) return;
        cell.ContextMenu = vm.IsEditMode ? BuildFamilleMenu(row, vm) : null;
    }

    /// <summary>Double-clic sur la cellule « Famille » (mode édition seulement) : ouvre le même menu déroulant sous la cellule.</summary>
    private void Famille_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || e.ChangedButton != MouseButton.Left) return;
        if (sender is not FrameworkElement cell || cell.DataContext is not MpRow row || DataContext is not MpListViewModel vm || !vm.IsEditMode) return;
        e.Handled = true;
        var menu = BuildFamilleMenu(row, vm);
        menu.PlacementTarget = cell;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }
}
