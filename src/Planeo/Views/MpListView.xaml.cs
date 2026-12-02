using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Planeo.ViewModels;

namespace Planeo.Views;

public partial class MpListView : UserControl
{
    public MpListView() => InitializeComponent();

    /// <summary>Clic droit sur la cellule « Famille » : familles existantes du corps de métier, « Aucune famille », et un champ
    /// de saisie (Entrée) pour en créer une nouvelle.</summary>
    private void Famille_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement cell || cell.DataContext is not MpRow row || DataContext is not MpListViewModel vm) return;
        if (!vm.IsEditMode) { cell.ContextMenu = null; return; } // familles modifiables seulement en mode édition

        var menu = new ContextMenu();
        void Apply(string? famille)
        {
            menu.IsOpen = false;
            vm.SetFamille(row, famille);
        }

        foreach (var name in vm.Familles)
        {
            var item = new MenuItem { Header = name, IsCheckable = false, FontWeight = name == row.Famille ? FontWeights.SemiBold : FontWeights.Normal };
            item.Click += (_, _) => Apply(name);
            menu.Items.Add(item);
        }
        if (vm.Familles.Count > 0) menu.Items.Add(new Separator());

        var none = new MenuItem { Header = "Aucune famille", IsEnabled = row.Famille.Length > 0 };
        none.Click += (_, _) => Apply(null);
        menu.Items.Add(none);
        menu.Items.Add(new Separator());

        var box = new TextBox { MinWidth = 180, ToolTip = "Nom de la nouvelle famille, puis Entrée" };
        box.KeyDown += (_, k) =>
        {
            if (k.Key != Key.Enter) return;
            k.Handled = true;
            if (box.Text.Trim().Length > 0) Apply(box.Text);
        };
        var panel = new StackPanel { Margin = new Thickness(4, 2, 4, 2) };
        panel.Children.Add(new TextBlock { Text = "Nouvelle famille :", Margin = new Thickness(0, 0, 0, 2) });
        panel.Children.Add(box);
        menu.Items.Add(new MenuItem { Header = panel, StaysOpenOnClick = true, Focusable = false });

        cell.ContextMenu = menu;
    }
}
