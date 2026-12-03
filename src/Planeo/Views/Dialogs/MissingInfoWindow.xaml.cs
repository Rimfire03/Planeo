using System.Windows;
using Planeo.Core.Services;

namespace Planeo.Views.Dialogs;

public enum MissingInfoOutcome { Cancel, Fill, Skip }

/// <summary>Fenêtre ouverte à la génération du planning quand des MP n'ont pas de mois de réalisation ou de durée théorique :
/// saisie des informations manquantes dans une grille.</summary>
public partial class MissingInfoWindow : Window
{
    private readonly List<MissingMp> _rows;

    public MissingInfoOutcome Outcome { get; private set; } = MissingInfoOutcome.Cancel;
    public List<MissingMp> Rows => _rows;

    public MissingInfoWindow(List<MissingMp> rows)
    {
        InitializeComponent();
        _rows = rows;
        Grid.ItemsSource = rows;
        var noMonths = rows.Count(r => r.MissingMonths);
        var noHours = rows.Count(r => r.MissingHours);
        Explanation.Text = $"{noMonths} MP sans mois de réalisation et {noHours} MP sans durée théorique. Complète ce que tu connais : "
            + "« Enregistrer et générer » enregistre les saisies dans les MP. Une MP laissée sans mois n'est pas planifiée ; "
            + "une durée laissée vide compte pour la durée moyenne du corps de métier.";
    }

    private void OnFill(object sender, RoutedEventArgs e)
    {
        Grid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row, true);
        var errors = MpCompleteness.Validate(_rows);
        if (errors.Count > 0)
        {
            MessageBox.Show(this, string.Join("\n", errors.Take(10)) + (errors.Count > 10 ? $"\n… et {errors.Count - 10} autres." : ""),
                "Saisie à corriger", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Outcome = MissingInfoOutcome.Fill;
        DialogResult = true;
    }

    private void OnSkip(object sender, RoutedEventArgs e)
    {
        Outcome = MissingInfoOutcome.Skip;
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
