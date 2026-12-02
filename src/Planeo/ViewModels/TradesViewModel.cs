using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Planeo.Core.Models;
using Planeo.Core.Services;
using Planeo.Services;

namespace Planeo.ViewModels;

public sealed record TradeRow(Trade Trade, int Technicians, int Mp)
{
    public string Nom => Trade.Nom;
}

/// <summary>Page « Corps de métier » : création, renommage et suppression.</summary>
public partial class TradesViewModel : ObservableObject
{
    public ObservableCollection<TradeRow> Rows { get; } = new();

    private readonly MainViewModel _main;

    public TradesViewModel(MainViewModel main)
    {
        _main = main;
        Load();
    }

    private void Reload()
    {
        Load();
        _main.RefreshTradeItems();
    }

    private void Load()
    {
        Rows.Clear();
        var counts = App.Db.TechnicianTrades.AsNoTracking().GroupBy(l => l.TradeId).Select(g => new { Id = g.Key, N = g.Count() })
            .ToDictionary(x => x.Id, x => x.N);
        var mp = App.Db.MaintenanceTasks.AsNoTracking().Where(m => m.TradeId != null).GroupBy(m => m.TradeId!.Value).Select(g => new { Id = g.Key, N = g.Count() }).ToDictionary(x => x.Id, x => x.N);
        foreach (var t in App.Db.Trades.AsNoTracking().OrderBy(t => t.Nom).ToList())
            Rows.Add(new TradeRow(t, counts.GetValueOrDefault(t.Id), mp.GetValueOrDefault(t.Id)));
    }

    private static bool Edit(string title, Trade t)
    {
        var nom = t.Nom;
        if (!App.Dialogs.EditFields(title, new List<EditField> { EditField.Text("Corps de métier", () => nom, x => nom = x, required: true) })
            || string.IsNullOrWhiteSpace(nom)) return false;
        nom = nom.Trim();
        if (App.Db.Trades.Any(x => x.Id != t.Id && x.Nom.ToLower() == nom.ToLower()))
        {
            App.Dialogs.ShowMessage("Corps de métier", $"« {nom} » existe déjà.");
            return false;
        }
        t.Nom = nom;
        return true;
    }

    [RelayCommand]
    private void Add()
    {
        if (!App.GuardWritable()) return;
        var t = new Trade();
        if (!Edit("Nouveau corps de métier", t)) return;
        App.Db.Trades.Add(t);
        App.Db.SaveChanges();
        Reload();
    }

    /// <summary>Import des MP de l'ancienne GMAO (export tabulé) : chaque ligne va dans le corps de métier de sa colonne.</summary>
    [RelayCommand]
    private void ImportMp()
    {
        if (!App.GuardWritable()) return;
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Importer des MP", Filter = "Export texte (*.txt;*.tsv;*.csv)|*.txt;*.tsv;*.csv|Tous les fichiers|*.*" };
        if (dlg.ShowDialog() != true) return;
        string text;
        try
        {
            var bytes = System.IO.File.ReadAllBytes(dlg.FileName);
            try { text = new System.Text.UTF8Encoding(false, true).GetString(bytes); }
            catch (System.Text.DecoderFallbackException) { text = System.Text.Encoding.Latin1.GetString(bytes); }
        }
        catch (Exception ex) { App.Dialogs.ShowMessage("Import des MP", "Lecture impossible : " + ex.Message); return; }

        var records = MpImportService.Parse(text);
        if (records.Count == 0) { App.Dialogs.ShowMessage("Import des MP", "Aucune ligne de MP reconnue dans ce fichier."); return; }
        if (!App.Dialogs.ShowConfirm("Importer les MP",
                $"{records.Count} MP trouvées. Les MP déjà importées (même n°) sont ignorées. Sans date dans l'export, la date prévue est aujourd'hui : à replanifier ensuite.")) return;

        var r = MpImportService.Import(App.Db, records, DateTime.Today);
        var msg = $"{r.Added} MP importées, {r.Skipped} déjà présentes.";
        if (r.Unmatched.Count > 0) msg += $"\n\n{r.Unmatched.Count} ignorées :\n" + string.Join("\n", r.Unmatched.Take(10));
        App.Dialogs.ShowMessage("Import des MP", msg);
        Reload();
    }

    [RelayCommand]
    private void EditRow(TradeRow row)
    {
        if (!App.GuardWritable()) return;
        var t = App.Db.Trades.First(x => x.Id == row.Trade.Id);
        if (!Edit("Renommer le corps de métier", t)) { App.Db.Entry(t).Reload(); return; }
        App.Db.SaveChanges();
        Reload();
    }

    [RelayCommand]
    private void Delete(TradeRow row)
    {
        if (!App.GuardWritable()) return;
        if (!App.Dialogs.ShowConfirm("Supprimer le corps de métier",
                $"Supprimer « {row.Nom} » ? Il sera retiré des {row.Technicians} technicien(s) concerné(s) ; ses interventions sont conservées, sans corps de métier.")) return;
        App.Db.MaintenanceTasks.Where(x => x.TradeId == row.Trade.Id).ExecuteUpdate(s => s.SetProperty(x => x.TradeId, (int?)null));
        App.Db.Trades.Remove(App.Db.Trades.First(x => x.Id == row.Trade.Id));
        App.Db.SaveChanges();
        Reload();
    }
}
