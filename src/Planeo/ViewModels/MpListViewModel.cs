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
    public string Frequence => Task.FrequenceJours > 0 ? $"{Task.FrequenceJours} j" : "";
    public string Requis => Task.TechniciensRequis.ToString();
    public string Notes => Task.Notes;
}

/// <summary>Liste des maintenances préventives (MP) d'un corps de métier : consultation, ajustement (techniciens requis…),
/// suppression. Les MP arrivent par l'import (page « Corps de métier »), il n'y a pas de saisie d'intervention.</summary>
public partial class MpListViewModel : ObservableObject
{
    private readonly int _tradeId;

    public string Title { get; }

    /// <summary>Familles existantes du corps de métier (celles de ses MP).</summary>
    public List<string> Familles { get; private set; } = new();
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
        var all = App.Db.MaintenanceTasks.AsNoTracking().Where(t => t.TradeId == _tradeId)
            .OrderBy(t => t.NumeroMp).ThenBy(t => t.Titre).ToList();
        var q = Search.Trim();
        var shown = q.Length == 0 ? all : all.Where(t => t.Titre.Contains(q, StringComparison.OrdinalIgnoreCase)
            || (t.NumeroMp?.ToString() ?? "").Contains(q)
            || t.Famille.Contains(q, StringComparison.OrdinalIgnoreCase) || t.Notes.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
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

    [RelayCommand]
    private void EditRow(MpRow row)
    {
        if (!App.GuardWritable()) return;
        var t = App.Db.MaintenanceTasks.First(x => x.Id == row.Task.Id);
        var titre = t.Titre; var notes = t.Notes; var requis = t.TechniciensRequis; var freq = t.FrequenceJours;
        var ok = App.Dialogs.EditFields(t.NumeroMp is { } n ? $"MP n° {n}" : "Modifier la MP", new List<EditField>
        {
            EditField.Text("Intitulé", () => titre, x => titre = x, required: true),
            EditField.IntField("Techniciens requis", () => requis, x => requis = x, required: true),
            EditField.IntField("Fréquence (jours, 0 = aucune)", () => freq, x => freq = x),
            EditField.Multiline("Notes", () => notes, x => notes = x ?? "")
        });
        if (!ok || string.IsNullOrWhiteSpace(titre)) { App.Db.Entry(t).Reload(); return; }
        t.Titre = titre.Trim(); t.Notes = notes.Trim();
        t.TechniciensRequis = Math.Max(1, requis);
        t.FrequenceJours = Math.Max(0, freq);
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
