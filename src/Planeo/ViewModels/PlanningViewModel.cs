using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Planeo.Core.Models;
using Planeo.Core.Services;
using Planeo.Services;

namespace Planeo.ViewModels;

public sealed record TaskRow(MaintenanceTask Task, DateTime Today, string TradeName = "")
{
    public string DateText => Task.Date.ToString("ddd dd/MM", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
    public string Titre => Task.Titre;
    public string Equipement => Task.Equipement;
    public string TechnicianName => Task.Technician?.Nom ?? "Non affectée";
    public string TechnicianColor => Task.Technician?.Couleur ?? "#94A3B8";
    public string Requis => Task.TechniciensRequis.ToString();
    public string Duree => Task.DureeMinutes % 60 == 0 ? $"{Task.DureeMinutes / 60} h" : $"{Task.DureeMinutes} min";
    public string RecurrenceName => Task.FrequenceJours > 0 ? $"Tous les {Task.FrequenceJours} j" : PlanningService.Name(Task.Recurrence);
    public bool IsDone => Task.Done;
    public bool IsLate => !Task.Done && Task.Date.Date < Today;
    public string Statut => Task.Done ? "Faite" : IsLate ? "En retard" : "À faire";
    public string CompleteLabel => Task.Done ? "Rouvrir" : "Terminer";
}

/// <summary>Filtre « technicien » du planning : Id null = tous, 0 = non affectées.</summary>
public sealed record TechnicianFilter(int? Id, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Page « Planning » : interventions d'une semaine, par technicien.</summary>
public partial class PlanningViewModel : ObservableObject
{
    private static readonly List<string> RecurrenceNames =
        new[] { "Ponctuelle" }.Concat(Enum.GetValues<Recurrence>().Select(r => Periods.Name(r))).ToList();

    public ObservableCollection<TaskRow> Rows { get; } = new();
    public List<TechnicianFilter> Filters { get; }

    [ObservableProperty] private DateTime _weekStart = PlanningService.WeekStart(DateTime.Today);
    [ObservableProperty] private TechnicianFilter _selectedFilter;
    [ObservableProperty] private string _weekLabel = "";
    [ObservableProperty] private string _loadSummary = "";

    private readonly int? _tradeId;

    /// <summary>Titre de la page : « Planning de maintenance » (tous les corps de métier) ou le nom du corps de métier.</summary>
    public string Title { get; }

    /// <summary>Techniciens proposés : tous, ou seulement ceux du corps de métier de la vue.</summary>
    private IQueryable<Technician> Technicians()
    {
        var q = App.Db.Technicians.AsNoTracking();
        if (_tradeId is { } tid)
        {
            var ids = App.Db.TechnicianTrades.AsNoTracking().Where(l => l.TradeId == tid).Select(l => l.TechnicianId).ToList();
            q = q.Where(t => ids.Contains(t.Id));
        }
        return q;
    }

    public PlanningViewModel(int? tradeId = null)
    {
        _tradeId = tradeId;
        Title = tradeId is { } id ? App.Db.Trades.AsNoTracking().FirstOrDefault(t => t.Id == id)?.Nom ?? "Corps de métier" : "Planning de maintenance";
        Filters = new() { new(null, "Tous les techniciens"), new(0, "Non affectées") };
        Filters.AddRange(Technicians().OrderBy(t => t.Ordre).ThenBy(t => t.Nom).ToList().Select(t => new TechnicianFilter(t.Id, t.Nom)));
        _selectedFilter = Filters[0];
        Load();
    }

    partial void OnSelectedFilterChanged(TechnicianFilter value) => Load();
    partial void OnWeekStartChanged(DateTime value) => Load();

    private void Load()
    {
        if (SelectedFilter is null) return;
        var end = WeekStart.AddDays(7);
        WeekLabel = Periods.Label(Recurrence.Hebdo, WeekStart);
        var tasks = PlanningService.Range(App.Db, WeekStart, end, SelectedFilter.Id, _tradeId);
        var trades = App.Db.Trades.AsNoTracking().ToDictionary(x => x.Id, x => x.Nom);
        Rows.Clear();
        foreach (var t in tasks) Rows.Add(new TaskRow(t, DateTime.Today, t.TradeId is { } tr ? trades.GetValueOrDefault(tr, "") : ""));
        var load = tasks.Where(t => !t.Done).GroupBy(t => t.Technician?.Nom ?? "Non affectée")
            .Select(g => $"{g.Key} : {g.Sum(t => t.DureeMinutes) / 60.0:0.#} h").ToList();
        LoadSummary = load.Count == 0 ? "Aucune intervention à faire cette semaine." : "Charge restante : " + string.Join("  ·  ", load);
    }

    [RelayCommand] private void PreviousWeek() => WeekStart = WeekStart.AddDays(-7);
    [RelayCommand] private void NextWeek() => WeekStart = WeekStart.AddDays(7);
    [RelayCommand] private void ThisWeek() => WeekStart = PlanningService.WeekStart(DateTime.Today);

    /// <summary>Saisie d'une intervention (champs communs à l'ajout et à la modification).</summary>
    private bool Edit(string title, MaintenanceTask t)
    {
        var technicians = Technicians().Where(x => !x.Inactif || x.Id == t.TechnicianId).OrderBy(x => x.Ordre).ThenBy(x => x.Nom).ToList();
        var names = new[] { "(non affectée)" }.Concat(technicians.Select(x => x.Nom)).ToList();
        var trades = App.Db.Trades.AsNoTracking().OrderBy(x => x.Nom).ToList();
        var tradeNames = new[] { "(aucun)" }.Concat(trades.Select(x => x.Nom)).ToList();
        var trade = Math.Max(0, trades.FindIndex(x => x.Id == t.TradeId) + 1);
        var requis = t.TechniciensRequis; var freq = t.FrequenceJours; var tol = t.ToleranceJours;
        var titre = t.Titre; var equip = t.Equipement; var notes = t.Notes; var duree = t.DureeMinutes;
        DateOnly? date = DateOnly.FromDateTime(t.Date);
        var tech = Math.Max(0, technicians.FindIndex(x => x.Id == t.TechnicianId) + 1);
        var rec = t.Recurrence is { } r ? (int)r + 1 : 0;
        var ok = App.Dialogs.EditFields(title, new List<EditField>
        {
            EditField.Text("Intervention", () => titre, x => titre = x, required: true),
            EditField.Text("Équipement ou local", () => equip, x => equip = x),
            EditField.ComboField("Corps de métier", tradeNames, () => trade, x => trade = x),
            EditField.IntField("Techniciens requis", () => requis, x => requis = x, required: true),
            EditField.ComboField("Technicien", names, () => tech, x => tech = x),
            EditField.DateField("Date prévue", () => date, x => date = x),
            EditField.IntField("Durée estimée (minutes)", () => duree, x => duree = x, required: true),
            EditField.ComboField("Récurrence", RecurrenceNames, () => rec, x => rec = x),
            EditField.IntField("Fréquence en jours (0 = selon la récurrence)", () => freq, x => freq = x),
            EditField.IntField("Tolérance (jours)", () => tol, x => tol = x),
            EditField.Multiline("Notes", () => notes, x => notes = x ?? "")
        });
        if (!ok || string.IsNullOrWhiteSpace(titre) || date is null) return false;
        t.Titre = titre.Trim(); t.Equipement = equip.Trim(); t.Notes = notes.Trim();
        t.TechnicianId = tech > 0 ? technicians[tech - 1].Id : null;
        t.TradeId = trade > 0 ? trades[trade - 1].Id : null;
        t.TechniciensRequis = Math.Max(1, requis);
        t.FrequenceJours = Math.Max(0, freq); t.ToleranceJours = Math.Max(0, tol);
        t.Date = date.Value.ToDateTime(TimeOnly.MinValue);
        t.DureeMinutes = Math.Max(5, duree);
        t.Recurrence = rec > 0 ? (Recurrence)(rec - 1) : null;
        return true;
    }

    [RelayCommand]
    private void Add()
    {
        if (!App.GuardWritable()) return;
        var t = new MaintenanceTask { Date = WeekStart <= DateTime.Today && DateTime.Today < WeekStart.AddDays(7) ? DateTime.Today : WeekStart };
        if (SelectedFilter.Id is > 0) t.TechnicianId = SelectedFilter.Id;
        t.TradeId = _tradeId;
        if (!Edit("Nouvelle intervention", t)) return;
        App.Db.MaintenanceTasks.Add(t);
        App.Db.SaveChanges();
        Load();
    }

    [RelayCommand]
    private void EditRow(TaskRow row)
    {
        if (!App.GuardWritable()) return;
        var t = App.Db.MaintenanceTasks.First(x => x.Id == row.Task.Id);
        if (!Edit("Modifier l'intervention", t)) { App.Db.Entry(t).Reload(); return; }
        App.Db.SaveChanges();
        Load();
    }

    [RelayCommand]
    private void Delete(TaskRow row)
    {
        if (!App.GuardWritable()) return;
        if (!App.Dialogs.ShowConfirm("Supprimer l'intervention", $"Supprimer « {row.Titre} » du {row.Task.Date:dd/MM/yyyy} ?")) return;
        App.Db.MaintenanceTasks.Remove(App.Db.MaintenanceTasks.First(x => x.Id == row.Task.Id));
        App.Db.SaveChanges();
        Load();
    }

    [RelayCommand]
    private void Complete(TaskRow row)
    {
        if (!App.GuardWritable()) return;
        if (row.IsDone) PlanningService.Reopen(App.Db, row.Task.Id);
        else PlanningService.Complete(App.Db, row.Task.Id, Environment.UserName, DateTime.Now);
        Load();
    }
}
