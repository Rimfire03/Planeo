using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Planeo.Core.Models;
using Planeo.Services;

namespace Planeo.ViewModels;

public sealed record TechnicianRow(Technician Technician, int OpenTasks)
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
        foreach (var t in App.Db.Technicians.AsNoTracking().OrderBy(t => t.Inactif).ThenBy(t => t.Ordre).ThenBy(t => t.Nom).ToList())
            Rows.Add(new TechnicianRow(t, open.GetValueOrDefault(t.Id)));
    }

    private static bool Edit(string title, Technician t)
    {
        var nom = t.Nom; var couleur = t.Couleur;
        var ok = App.Dialogs.EditFields(title, new List<EditField>
        {
            EditField.Text("Nom", () => nom, x => nom = x, required: true),
            EditField.Text("Couleur (#RRGGBB)", () => couleur, x => couleur = x, required: true)
        });
        if (!ok || string.IsNullOrWhiteSpace(nom)) return false;
        if (!HexColor.IsMatch(couleur.Trim())) { App.Dialogs.ShowMessage("Couleur invalide", "Format attendu : #RRGGBB (ex. #2563EB)."); return false; }
        t.Nom = nom.Trim(); t.Couleur = couleur.Trim();
        return true;
    }

    [RelayCommand]
    private void Add()
    {
        if (!App.GuardWritable()) return;
        var t = new Technician { Ordre = (App.Db.Technicians.Max(x => (int?)x.Ordre) ?? -1) + 1 };
        if (!Edit("Nouveau technicien", t)) return;
        App.Db.Technicians.Add(t);
        App.Db.SaveChanges();
        Load();
    }

    [RelayCommand]
    private void EditRow(TechnicianRow row)
    {
        if (!App.GuardWritable()) return;
        var t = App.Db.Technicians.First(x => x.Id == row.Technician.Id);
        if (!Edit("Modifier le technicien", t)) { App.Db.Entry(t).Reload(); return; }
        App.Db.SaveChanges();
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
