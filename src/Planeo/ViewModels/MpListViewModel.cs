using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Planeo.Core.Models;
using Planeo.Services;

namespace Planeo.ViewModels;

public sealed record MpRow(MaintenanceTask Task)
{
    public string Numero => Task.NumeroMp?.ToString() ?? "";
    public string Titre => Task.Titre;
    public string TypeMp => Task.TypeMp;
    public string Mode => Task.Mode;
    public string Prestataire => Task.Prestataire;
    public string Frequence => Task.FrequenceJours > 0 ? $"{Task.FrequenceJours} j" : "";
    public string Tolerance => Task.ToleranceJours > 0 ? $"{Task.ToleranceJours} j" : "";
    public string Requis => Task.TechniciensRequis.ToString();
    public string Technicien => Task.Technician?.Nom ?? "";
    public string Notes => Task.Notes;
}

/// <summary>Liste des maintenances préventives (MP) d'un corps de métier : consultation, ajustement (techniciens requis…),
/// suppression. Les MP arrivent par l'import (page « Corps de métier »), il n'y a pas de saisie d'intervention.</summary>
public partial class MpListViewModel : ObservableObject
{
    private readonly int _tradeId;

    public string Title { get; }
    public ObservableCollection<MpRow> Rows { get; } = new();

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _countText = "";

    public MpListViewModel(int tradeId)
    {
        _tradeId = tradeId;
        Title = App.Db.Trades.AsNoTracking().FirstOrDefault(t => t.Id == tradeId)?.Nom ?? "Corps de métier";
        Load();
    }

    partial void OnSearchChanged(string value) => Load();

    private void Load()
    {
        var all = App.Db.MaintenanceTasks.AsNoTracking().Include(t => t.Technician).Where(t => t.TradeId == _tradeId)
            .OrderBy(t => t.NumeroMp).ThenBy(t => t.Titre).ToList();
        var q = Search.Trim();
        var shown = q.Length == 0 ? all : all.Where(t => t.Titre.Contains(q, StringComparison.OrdinalIgnoreCase)
            || (t.NumeroMp?.ToString() ?? "").Contains(q) || t.Prestataire.Contains(q, StringComparison.OrdinalIgnoreCase)
            || t.Notes.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        Rows.Clear();
        foreach (var t in shown) Rows.Add(new MpRow(t));
        CountText = q.Length == 0 ? $"{all.Count} MP" : $"{shown.Count} sur {all.Count} MP";
    }

    [RelayCommand]
    private void EditRow(MpRow row)
    {
        if (!App.GuardWritable()) return;
        var t = App.Db.MaintenanceTasks.First(x => x.Id == row.Task.Id);
        var ids = App.Db.TechnicianTrades.AsNoTracking().Where(l => l.TradeId == _tradeId).Select(l => l.TechnicianId).ToList();
        var technicians = App.Db.Technicians.AsNoTracking().Where(x => ids.Contains(x.Id) || x.Id == t.TechnicianId).OrderBy(x => x.Nom).ToList();
        var names = new[] { "(non affectée)" }.Concat(technicians.Select(x => x.Nom)).ToList();
        var titre = t.Titre; var notes = t.Notes; var requis = t.TechniciensRequis; var freq = t.FrequenceJours; var tol = t.ToleranceJours;
        var tech = Math.Max(0, technicians.FindIndex(x => x.Id == t.TechnicianId) + 1);
        var ok = App.Dialogs.EditFields(t.NumeroMp is { } n ? $"MP n° {n}" : "Modifier la MP", new List<EditField>
        {
            EditField.Text("Intitulé", () => titre, x => titre = x, required: true),
            EditField.IntField("Techniciens requis", () => requis, x => requis = x, required: true),
            EditField.ComboField("Technicien", names, () => tech, x => tech = x),
            EditField.IntField("Fréquence (jours, 0 = aucune)", () => freq, x => freq = x),
            EditField.IntField("Tolérance (jours)", () => tol, x => tol = x),
            EditField.Multiline("Notes", () => notes, x => notes = x ?? "")
        });
        if (!ok || string.IsNullOrWhiteSpace(titre)) { App.Db.Entry(t).Reload(); return; }
        t.Titre = titre.Trim(); t.Notes = notes.Trim();
        t.TechniciensRequis = Math.Max(1, requis);
        t.TechnicianId = tech > 0 ? technicians[tech - 1].Id : null;
        t.FrequenceJours = Math.Max(0, freq); t.ToleranceJours = Math.Max(0, tol);
        App.Db.SaveChanges();
        Load();
    }

    [RelayCommand]
    private void Delete(MpRow row)
    {
        if (!App.GuardWritable()) return;
        if (!App.Dialogs.ShowConfirm("Supprimer la MP", $"Supprimer « {row.Titre} » ?")) return;
        App.Db.MaintenanceTasks.Remove(App.Db.MaintenanceTasks.First(x => x.Id == row.Task.Id));
        App.Db.SaveChanges();
        Load();
    }
}
