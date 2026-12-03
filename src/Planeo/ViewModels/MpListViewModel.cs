using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Planeo.Core.Models;
using Planeo.Core.Services;
using Planeo.Services;

namespace Planeo.ViewModels;

public sealed record MpRow(MaintenanceTask Task)
{
    public string Numero => Task.NumeroMp?.ToString() ?? "";
    public string Titre => Task.Titre;
    public string Famille => Task.Famille;
    public string TypeMp => Task.TypeMp;
    /// <summary>Mois de réalisation (« Jan, Avr, Jul, Oct ») ou, à défaut, la fréquence en jours (« Hebdomadaire », « Annuelle »…).</summary>
    public string Periodicite => Task.Mois.Length > 0 ? MpMonths.Display(Task.Mois) : MpMonths.FrequencyText(Task.FrequenceJours);
    public string Requis => Task.TechniciensRequis.ToString();
    public string Planif => Task.PlanificationManuelle ? "Manuelle" : "";
    public string Heures => Task.HeuresTheoriques is { } h ? $"{h:0.##} h" : "";
    public string Notes => Task.Notes;
}

/// <summary>Liste des maintenances préventives (MP) d'un corps de métier. Consultation libre ; créer, modifier, supprimer et
/// régler les familles se fait en « Mode édition » (bouton rouge/vert, comme dans Filtres). Pas de saisie d'intervention.</summary>
public partial class MpListViewModel : ObservableObject
{
    private readonly int _tradeId;

    public string Title { get; }

    /// <summary>Onglet « Planning de charge » de ce corps de métier.</summary>
    public TradePlanningViewModel Planning { get; }
    public ObservableCollection<MpRow> Rows { get; } = new();

    /// <summary>Familles existantes du corps de métier (celles de ses MP).</summary>
    public List<string> Familles { get; private set; } = new();

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _countText = "";
    [ObservableProperty] private MpRow? _selectedRow;
    [ObservableProperty] private bool _isEditMode;

    public string EditModeButtonLabel => IsEditMode ? "Quitter le mode édition" : "Mode édition";
    partial void OnIsEditModeChanged(bool value) => OnPropertyChanged(nameof(EditModeButtonLabel));
    [RelayCommand] private void ToggleEditMode() => IsEditMode = !IsEditMode;

    public MpListViewModel(int tradeId)
    {
        _tradeId = tradeId;
        Title = App.Db.Trades.AsNoTracking().FirstOrDefault(t => t.Id == tradeId)?.Nom ?? "Corps de métier";
        Planning = new TradePlanningViewModel(tradeId);
        Load();
    }

    partial void OnSearchChanged(string value) => Load();

    private void Load()
    {
        var all = App.Db.MaintenanceTasks.AsNoTracking().Where(t => t.TradeId == _tradeId)
            .OrderBy(t => t.NumeroMp).ThenBy(t => t.Titre).ToList();
        var q = Search.Trim();
        var shown = q.Length == 0 ? all : all.Where(t => t.Titre.Contains(q, StringComparison.OrdinalIgnoreCase)
            || (t.NumeroMp?.ToString() ?? "").Contains(q) || t.Famille.Contains(q, StringComparison.OrdinalIgnoreCase)
            || t.Notes.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        Familles = FamilleService.Names(App.Db, _tradeId);
        Rows.Clear();
        foreach (var t in shown) Rows.Add(new MpRow(t));
        CountText = q.Length == 0 ? $"{all.Count} MP" : $"{shown.Count} sur {all.Count} MP";
    }

    /// <summary>Affecte (ou retire, si vide) la famille d'une MP ; une famille sans MP disparaît d'elle-même.</summary>
    public void SetFamille(MpRow row, string? famille)
    {
        if (!App.GuardWritable()) return;
        FamilleService.Set(App.Db, row.Task.Id, famille);
        Load();
    }

    /// <summary>« Nouvelle famille… » : saisie du nom puis affectation à la MP.</summary>
    public void NewFamille(MpRow row)
    {
        var nom = "";
        if (!App.Dialogs.EditFields("Nouvelle famille", new List<EditField> { EditField.Text("Nom de la famille", () => nom, x => nom = x, required: true) })
            || string.IsNullOrWhiteSpace(nom)) return;
        SetFamille(row, nom);
    }

    /// <summary>Saisie d'une MP (ajout et modification). Le sélecteur de mois reprend celui de Filtres : préréglages « N x par
    /// an » et charge des mois (autres MP du corps de métier).</summary>
    private bool Edit(string title, MaintenanceTask t)
    {
        var numero = t.NumeroMp; var titre = t.Titre; var type = t.TypeMp; var notes = t.Notes;
        var heures = (decimal)(t.HeuresTheoriques ?? 0);
        var manuelle = t.PlanificationManuelle;
        var requis = t.TechniciensRequis; var freq = t.FrequenceJours; var months = MpMonths.Parse(t.Mois);
        var load = MpMonths.Load(App.Db.MaintenanceTasks.AsNoTracking().Where(x => x.TradeId == _tradeId && x.Id != t.Id).Select(x => x.Mois).ToList());
        var ok = App.Dialogs.EditFields(title, new List<EditField>
        {
            EditField.NullableInt("N° de MP", () => numero, x => numero = x),
            EditField.Text("Intitulé", () => titre, x => titre = x, required: true),
            EditField.Text("Type", () => type, x => type = x),
            EditField.MonthsField("Mois de réalisation", () => months, x => months = x, load),
            EditField.IntField("Fréquence en jours (si pas en mois : hebdomadaire, pluriannuelle…)", () => freq, x => freq = x),
            EditField.DecimalField("Durée théorique (heures, 0 = non renseignée)", () => heures, x => heures = x),
            EditField.BoolField("Planification manuelle (hors planification automatique : technicien saisi à la génération)", () => manuelle, x => manuelle = x),
            EditField.IntField("Techniciens requis", () => requis, x => requis = x, required: true),
            EditField.Multiline("Notes", () => notes, x => notes = x ?? "")
        });
        if (!ok || string.IsNullOrWhiteSpace(titre)) return false;
        if (numero is { } n && App.Db.MaintenanceTasks.Any(x => x.NumeroMp == n && x.Id != t.Id))
        {
            App.Dialogs.ShowMessage("MP", $"Une MP n° {n} existe déjà.");
            return false;
        }
        t.NumeroMp = numero; t.Titre = titre.Trim(); t.TypeMp = type.Trim(); t.Notes = notes.Trim();
        t.TechniciensRequis = Math.Max(1, requis);
        t.HeuresTheoriques = heures > 0 ? (double)heures : null;
        t.PlanificationManuelle = manuelle;
        t.Mois = MpMonths.Format(months);
        t.FrequenceJours = t.Mois.Length > 0 ? 0 : Math.Max(0, freq); // les mois remplacent la fréquence en jours
        return true;
    }

    [RelayCommand]
    private void Add()
    {
        if (!IsEditMode || !App.GuardWritable()) return;
        var t = new MaintenanceTask { TradeId = _tradeId, Date = DateTime.Today };
        if (!Edit("Nouvelle MP", t)) return;
        App.Db.MaintenanceTasks.Add(t);
        App.Db.SaveChanges();
        Load();
    }

    [RelayCommand]
    private void EditSelected()
    {
        if (!IsEditMode || SelectedRow is not { } row || !App.GuardWritable()) return;
        var t = App.Db.MaintenanceTasks.First(x => x.Id == row.Task.Id);
        if (!Edit(t.NumeroMp is { } n ? $"MP n° {n}" : "Modifier la MP", t)) { App.Db.Entry(t).Reload(); return; }
        App.Db.SaveChanges();
        Load();
    }

    [RelayCommand]
    private void DeleteSelected()
    {
        if (!IsEditMode || SelectedRow is not { } row || !App.GuardWritable()) return;
        if (!App.Dialogs.ShowConfirm("Supprimer la MP", $"Supprimer « {row.Titre} » ?")) return;
        App.Db.MaintenanceTasks.Remove(App.Db.MaintenanceTasks.First(x => x.Id == row.Task.Id));
        App.Db.SaveChanges();
        Load();
    }
}
