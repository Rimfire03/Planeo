using System.Windows;
using Planeo.Core.Services;

namespace Planeo.Views.Dialogs;

/// <summary>Ligne de la grille : un passage d'une MP à planification manuelle et le technicien choisi (index dans <see cref="Options"/>).</summary>
public sealed class ManualRow
{
    public required PlanningGenerator.ManualSlot Slot { get; init; }
    public string Corps => Slot.Corps;
    public string Numero => Slot.Numero?.ToString() ?? "";
    public string Titre => Slot.Titre;
    public string Mois => MpMonths.ShortNames[Slot.Month - 1];
    public string Passage => Slot.Slots > 1 ? $"Technicien {Slot.Slot + 1}/{Slot.Slots}" : "";
    public List<string> Options => Slot.Team.Select(t => t.Name).ToList();
    public int Index { get; set; } = -1;
}

/// <summary>Fenêtre ouverte à la génération quand des MP sont hors planification automatique (liées aux horaires de travail des
/// techniciens) : le technicien de chaque passage est saisi à la main, obligatoirement.</summary>
public partial class ManualPlanningWindow : Window
{
    private readonly List<ManualRow> _rows;

    /// <summary>Technicien de chaque passage (clé : MP, mois, rang), rempli quand la fenêtre est validée.</summary>
    public Dictionary<(int Task, int Month, int Slot), int> Result { get; } = new();

    public ManualPlanningWindow(List<PlanningGenerator.ManualSlot> slots)
    {
        InitializeComponent();
        _rows = slots.Select(s => new ManualRow { Slot = s, Index = s.TechnicianId is { } id ? s.Team.FindIndex(t => t.Id == id) : -1 }).ToList();
        Grid.ItemsSource = _rows;
        Explanation.Text = $"{slots.Select(s => s.TaskId).Distinct().Count()} MP ne sont pas soumises à la planification automatique (liées aux horaires de "
            + "travail des techniciens, équilibrage impossible). Choisis le technicien de chaque passage : la saisie est obligatoire. "
            + "Ces passages sont figés et comptent dans la charge des techniciens, les autres MP s'équilibrent autour.";
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        Grid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row, true);
        var missing = _rows.Count(r => r.Index < 0);
        if (missing > 0)
        {
            MessageBox.Show(this, $"{missing} passage(s) sans technicien : la saisie est obligatoire.", "Saisie manuelle obligatoire", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Result.Clear();
        foreach (var r in _rows) Result[(r.Slot.TaskId, r.Slot.Month, r.Slot.Slot)] = r.Slot.Team[r.Index].Id;
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
