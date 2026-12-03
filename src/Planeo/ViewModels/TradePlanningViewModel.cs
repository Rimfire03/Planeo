using System.Collections.ObjectModel;
using System.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Planeo.Core.Services;

namespace Planeo.ViewModels;

public sealed record PlanLineRow(string Mois, string Corps, string Numero, string Titre, string Famille, string Duree);

/// <summary>Un onglet du planning de charge : le récapitulatif (technicien × mois) ou le planning d'un technicien.</summary>
public sealed record PlanTab(string Header, DataView? Recap, List<PlanLineRow>? Lines)
{
    public bool IsRecap => Recap is not null;
    public bool IsLines => Recap is null;
}

/// <summary>Onglet « Planning de charge » d'un corps de métier : récapitulatif global puis un onglet par technicien, pour une année,
/// avec export Excel.</summary>
public partial class TradePlanningViewModel : ObservableObject
{
    private readonly int _tradeId;
    private PlanReport? _report;

    public ObservableCollection<int> Years { get; } = new();
    public ObservableCollection<PlanTab> Tabs { get; } = new();

    [ObservableProperty] private int? _selectedYear;
    [ObservableProperty] private string _note = "";

    public TradePlanningViewModel(int tradeId)
    {
        _tradeId = tradeId;
        foreach (var y in PlanReport.Years(App.Db, tradeId)) Years.Add(y);
        _selectedYear = Years.Contains(DateTime.Today.Year) ? DateTime.Today.Year : Years.Cast<int?>().FirstOrDefault();
        Build();
    }

    partial void OnSelectedYearChanged(int? value) => Build();

    private static string Cell(int count, double hours) => count == 0 ? "–" : $"{count} · {hours:0.#} h";

    private void Build()
    {
        Tabs.Clear();
        _report = null;
        if (SelectedYear is not { } year)
        {
            Note = "Aucun planning pour ce corps de métier : « Générer les plannings » (en bas du menu) le crée à partir des mois des MP et des techniciens rattachés.";
            return;
        }
        var report = _report = PlanReport.Build(App.Db, _tradeId, year);
        Note = $"Planning {year} : maintenances réparties entre les techniciens du corps de métier, en nombre et en heures. L'onglet d'un technicien montre toutes ses maintenances, de tous ses corps de métier ; la colonne « Tous corps de métier » du récapitulatif apparaît pour les techniciens rattachés à plusieurs. Durée manquante comptée à la moyenne ({report.AvgHours:0.#} h).";

        var table = new DataTable();
        table.Columns.Add("Technicien");
        foreach (var m in MpMonths.ShortNames) table.Columns.Add(m);
        table.Columns.Add("Total");
        table.Columns.Add("Tous corps de métier");
        foreach (var t in report.Techs)
        {
            var row = table.NewRow();
            row[0] = t.Name;
            for (var m = 1; m <= 12; m++) row[m] = Cell(t.Count(m), t.Hours(m));
            row[13] = Cell(t.TotalCount, t.TotalHours);
            row[14] = t.InSeveralTrades ? Cell(t.AllCount, t.AllHours) : "";
            table.Rows.Add(row);
        }
        var total = table.NewRow();
        total[0] = "Total";
        for (var m = 1; m <= 12; m++) total[m] = Cell(report.Techs.Sum(t => t.Count(m)), report.Techs.Sum(t => t.Hours(m)));
        total[13] = Cell(report.Techs.Sum(t => t.TotalCount), report.Techs.Sum(t => t.TotalHours));
        total[14] = "";
        table.Rows.Add(total);
        Tabs.Add(new PlanTab("Récapitulatif", table.DefaultView, null));

        foreach (var t in report.Techs)
            Tabs.Add(new PlanTab(t.Name, null, t.Lines.Select(l => new PlanLineRow(MpMonths.ShortNames[l.Month - 1], l.Trade, l.Numero?.ToString() ?? "", l.Titre, l.Famille,
                $"{l.Hours:0.##} h{(l.HoursEstimated ? " (estimée)" : "")}")).ToList()));
    }

    [RelayCommand]
    private void ExportExcel()
    {
        if (_report is null) { App.Dialogs.ShowMessage("Export Excel", "Aucun planning à exporter : générez d'abord les plannings."); return; }
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exporter le planning de charge", Filter = "Classeur Excel (*.xlsx)|*.xlsx",
            FileName = $"Planning {_report.TradeName} {_report.Year}.xlsx"
        };
        if (dlg.ShowDialog() != true) return;
        try { _report.ExportExcel(dlg.FileName); App.Dialogs.ShowMessage("Export Excel", "Planning exporté :\n" + dlg.FileName); }
        catch (Exception ex) { App.Dialogs.ShowMessage("Export Excel", "Échec de l'export : " + ex.Message); }
    }
}
