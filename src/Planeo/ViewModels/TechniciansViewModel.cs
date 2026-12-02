using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Planeo.Core.Models;
using Planeo.Services;

namespace Planeo.ViewModels;

public sealed record TechnicianRow(Technician Technician, int OpenTasks, string Trades)
{
    public string Nom => Technician.Nom;
    public string Couleur => Technician.Couleur;
    public string Statut => Technician.Inactif ? "Inactif" : "Actif";
    public string ToggleLabel => Technician.Inactif ? "Réactiver" : "Désactiver";
}

/// <summary>Page « Techniciens » : création, modification, désactivation et suppression.</summary>
public partial class TechniciansViewModel : ObservableObject
{
    private static readonly Regex HexColor = new("^#[0-9A-Fa-f]{6}$");

    public ObservableCollection<TechnicianRow> Rows { get; } = new();

    public TechniciansViewModel() => Load();

    private void Load()
    {
        Rows.Clear();
        var open = App.Db.MaintenanceTasks.AsNoTracking().Where(t => !t.Done && t.TechnicianId != null)
            .GroupBy(t => t.TechnicianId!.Value).Select(g => new { Id = g.Key, N = g.Count() }).ToDictionary(x => x.Id, x => x.N);
        var names = App.Db.Trades.AsNoTracking().ToDictionary(x => x.Id, x => x.Nom);
        var byTech = App.Db.TechnicianTrades.AsNoTracking().ToList().Where(l => names.ContainsKey(l.TradeId))
            .GroupBy(l => l.TechnicianId).ToDictionary(g => g.Key, g => string.Join(", ", g.Select(l => names[l.TradeId]).OrderBy(n => n)));
        foreach (var t in App.Db.Technicians.AsNoTracking().OrderBy(t => t.Inactif).ThenBy(t => t.Ordre).ThenBy(t => t.Nom).ToList())
            Rows.Add(new TechnicianRow(t, open.GetValueOrDefault(t.Id), byTech.GetValueOrDefault(t.Id, "")));
    }

    /// <summary>Saisie d'un technicien ; <paramref name="tradeIds"/> reçoit les corps de métier cochés (null = inchangé).</summary>
    private static bool Edit(string title, Technician t, out List<int>? tradeIds)
    {
        tradeIds = null;
        var nom = t.Nom; var couleur = t.Couleur;
        var trades = App.Db.Trades.AsNoTracking().OrderBy(x => x.Nom).ToList();
        var current = t.Id == 0 ? new List<int>() : App.Db.TechnicianTrades.AsNoTracking().Where(l => l.TechnicianId == t.Id).Select(l => l.TradeId).ToList();
        var checkedIdx = trades.Select((x, i) => (x, i)).Where(p => current.Contains(p.x.Id)).Select(p => p.i).ToList();
        var fields = new List<EditField>
        {
            EditField.Text("Nom", () => nom, x => nom = x, required: true),
            EditField.Text("Couleur (#RRGGBB)", () => couleur, x => couleur = x, required: true)
        };
        if (trades.Count > 0)
            fields.Add(EditField.ChecklistField("Corps de métier", trades.Select(x => x.Nom).ToList(), () => checkedIdx, x => checkedIdx = x));
        var ok = App.Dialogs.EditFields(title, fields);
        if (!ok || string.IsNullOrWhiteSpace(nom)) return false;
        if (!HexColor.IsMatch(couleur.Trim())) { App.Dialogs.ShowMessage("Couleur invalide", "Format attendu : #RRGGBB (ex. #2563EB)."); return false; }
        t.Nom = nom.Trim(); t.Couleur = couleur.Trim();
        if (trades.Count > 0) tradeIds = checkedIdx.Where(i => i >= 0 && i < trades.Count).Select(i => trades[i].Id).ToList();
        return true;
    }

    private static void SaveTrades(int technicianId, List<int>? tradeIds)
    {
        if (tradeIds is null) return;
        App.Db.TechnicianTrades.RemoveRange(App.Db.TechnicianTrades.Where(l => l.TechnicianId == technicianId));
        foreach (var id in tradeIds.Distinct()) App.Db.TechnicianTrades.Add(new TechnicianTrade { TechnicianId = technicianId, TradeId = id });
        App.Db.SaveChanges();
    }

    [RelayCommand]
    private void Add()
    {
        if (!App.GuardWritable()) return;
        var t = new Technician { Ordre = (App.Db.Technicians.Max(x => (int?)x.Ordre) ?? -1) + 1 };
        if (!Edit("Nouveau technicien", t, out var tradeIds)) return;
        App.Db.Technicians.Add(t);
        App.Db.SaveChanges();
        SaveTrades(t.Id, tradeIds);
        Load();
    }

    [RelayCommand]
    private void EditRow(TechnicianRow row)
    {
        if (!App.GuardWritable()) return;
        var t = App.Db.Technicians.First(x => x.Id == row.Technician.Id);
        if (!Edit("Modifier le technicien", t, out var tradeIds)) { App.Db.Entry(t).Reload(); return; }
        App.Db.SaveChanges();
        SaveTrades(t.Id, tradeIds);
        Load();
    }

    [RelayCommand]
    private void ToggleActive(TechnicianRow row)
    {
        if (!App.GuardWritable()) return;
        var t = App.Db.Technicians.First(x => x.Id == row.Technician.Id);
        t.Inactif = !t.Inactif;
        App.Db.SaveChanges();
        Load();
    }

    [RelayCommand]
    private void Delete(TechnicianRow row)
    {
        if (!App.GuardWritable()) return;
        if (!App.Dialogs.ShowConfirm("Supprimer le technicien",
                $"Supprimer « {row.Nom} » ? Ses interventions sont conservées mais deviennent non affectées. Pour garder l'historique, préférez « Désactiver »."))
            return;
        App.Db.Technicians.Remove(App.Db.Technicians.First(x => x.Id == row.Technician.Id));
        App.Db.SaveChanges();
        Load();
    }
}
