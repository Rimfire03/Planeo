using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Planeo.Core.Models;
using Planeo.Services;

namespace Planeo.ViewModels;

public sealed record TradeRow(Trade Trade, int Technicians)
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
        foreach (var t in App.Db.Trades.AsNoTracking().OrderBy(t => t.Nom).ToList())
            Rows.Add(new TradeRow(t, counts.GetValueOrDefault(t.Id)));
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
