using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Planeo.Core.Models;
using Planeo.Core.Services;
using Planeo.Services;
using Planeo.Core.Services.Licensing;

namespace Planeo.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    public ObservableCollection<NavigationItem> NavigationItems { get; } = new();

    public NavigationItem TechniciansItem { get; }
    public NavigationItem TradesItem { get; }
    public NavigationItem HelpItem { get; } = new("Aide", "❓", () => new HelpViewModel());
    public NavigationItem SettingsItem { get; }

    public IReadOnlyList<Site> Sites => App.Sites;
    public bool ShowSiteSelector => App.MultiSiteAvailable;

    public Site? SelectedSite
    {
        get => App.Sites.FirstOrDefault(s => s.Id == App.CurrentSite.Id);
        set
        {
            if (value is null || value.Id == App.CurrentSite.Id) return;
            // Différé : la fenêtre change de modèle de vue, ce qui ne doit pas se faire pendant la mise à jour de la liaison.
            var id = value.Id;
            System.Windows.Application.Current.Dispatcher.BeginInvoke(() => App.SwitchSite(id));
        }
    }

    [ObservableProperty] private NavigationItem? _selectedItem;
    [ObservableProperty] private object? _currentViewModel;

    /// <summary>Logo de l'entreprise en haut de la barre latérale (null si aucun).</summary>
    public System.Windows.Media.ImageSource? LogoImage => App.CompanyLogoImage;

    private readonly Action _onLogoChanged, _onSitesChanged, _onModulesChanged, _onLicenseChanged;

    public MainViewModel()
    {
        TechniciansItem = new NavigationItem("Techniciens", "👷", () => new TechniciansViewModel());
        TradesItem = new NavigationItem("Corps de métier", "🛠", () => new TradesViewModel(this));
        SettingsItem = new NavigationItem("Paramètres", "⚙", () => new SettingsViewModel(this));

        NavigationItems.Add(TechniciansItem);
        NavigationItems.Add(TradesItem);
        RefreshTradeItems();

        _onLogoChanged = () => OnPropertyChanged(nameof(LogoImage));
        _onSitesChanged = () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            OnPropertyChanged(nameof(Sites));
            OnPropertyChanged(nameof(SelectedSite));
            OnPropertyChanged(nameof(ShowSiteSelector));
        });
        _onModulesChanged = () => OnPropertyChanged(nameof(ShowSiteSelector));
        _onLicenseChanged = () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            OnPropertyChanged(nameof(LicenseFooter));
            OnPropertyChanged(nameof(LicenseFooterBrush));
            OnPropertyChanged(nameof(ShowSiteSelector));
        });
        App.CompanyLogoChanged += _onLogoChanged;
        App.SitesChanged += _onSitesChanged;
        App.ModuleVisibilityChanged += _onModulesChanged;
        LicenseManager.Changed += _onLicenseChanged;

        SelectedItem = _tradeItems.FirstOrDefault() ?? TechniciansItem;
    }

    private readonly List<NavigationItem> _tradeItems = new();

    /// <summary>Une entrée de menu par corps de métier (en tête du menu, ouvre la liste des MP), relue après chaque création, renommage ou suppression.</summary>
    public void RefreshTradeItems()
    {
        foreach (var i in _tradeItems) NavigationItems.Remove(i);
        _tradeItems.Clear();
        var at = 0;
        foreach (var t in App.Db.Trades.AsNoTracking().OrderBy(t => t.Nom).ToList())
        {
            var id = t.Id;
            var item = new NavigationItem(t.Nom, "🔧", () => new MpListViewModel(id));
            _tradeItems.Add(item);
            NavigationItems.Insert(at++, item);
        }
    }

    /// <summary>Se détache des événements globaux : à appeler quand ce modèle de vue est remplacé (changement de site).</summary>
    public void Dispose()
    {
        App.CompanyLogoChanged -= _onLogoChanged;
        App.SitesChanged -= _onSitesChanged;
        App.ModuleVisibilityChanged -= _onModulesChanged;
        LicenseManager.Changed -= _onLicenseChanged;
    }

    public string LicenseFooter => LicenseManager.FooterTextWithPosts;

    public System.Windows.Media.Brush LicenseFooterBrush => LicenseManager.FooterIsAlert
        ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF8, 0x71, 0x71))
        : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x64, 0x74, 0x8B));

    /// <summary>Oublie les écrans déjà construits (sauf l'écran affiché) pour qu'ils relisent la base à la prochaine ouverture.</summary>
    public void ResetOtherScreens()
    {
        foreach (var item in NavigationItems)
            if (item != SelectedItem) item.Reset();
    }

    partial void OnSelectedItemChanged(NavigationItem? value)
    {
        foreach (var item in NavigationItems) item.IsSelected = item == value;
        HelpItem.IsSelected = value == HelpItem;
        SettingsItem.IsSelected = value == SettingsItem;

        // Serveur de base de données : d'autres postes écrivent en même temps. On oublie les lignes déjà lues
        // (rien n'est en attente, les modifications sont enregistrées tout de suite) pour relire le serveur.
        if (App.DbFactory.IsServer && !App.Db.ChangeTracker.HasChanges()) App.Db.ChangeTracker.Clear();

        value?.Reset(); // écran reconstruit à chaque sélection : données toujours à jour (autre poste)
        CurrentViewModel = value?.GetOrCreateViewModel();
    }

    /// <summary>Bouton « Générer les plannings » : demande l'année puis répartit les MP entre les techniciens de chaque corps de métier
    /// (voir PlanningGenerator).</summary>
    [RelayCommand]
    private void GeneratePlannings()
    {
        if (!App.GuardWritable()) return;
        var year = DateTime.Today.Year;
        if (!App.Dialogs.EditFields("Générer les plannings de charge", new List<EditField>
            { EditField.IntField("Année du planning", () => year, x => year = x, required: true) })) return;
        if (year is < 2000 or > 2100) { App.Dialogs.ShowMessage("Planning de charge", "Année invalide."); return; }

        // Informations manquantes (mois, durée) : fenêtre de saisie avant de générer.
        var missing = MpCompleteness.Missing(App.Db);
        if (missing.Count > 0)
        {
            var window = new Views.Dialogs.MissingInfoWindow(missing) { Owner = System.Windows.Application.Current.MainWindow };
            window.ShowDialog();
            if (window.Outcome == Views.Dialogs.MissingInfoOutcome.Cancel) return;
            if (window.Outcome == Views.Dialogs.MissingInfoOutcome.Fill) MpCompleteness.Apply(App.Db, window.Rows);
        }

        // MP hors planification automatique : technicien de chaque passage saisi à la main (obligatoire).
        Dictionary<(int Task, int Month, int Slot), int>? manual = null;
        var manualSlots = PlanningGenerator.ManualSlots(App.Db, year);
        if (manualSlots.Count > 0)
        {
            var manualWindow = new Views.Dialogs.ManualPlanningWindow(manualSlots) { Owner = System.Windows.Application.Current.MainWindow };
            if (manualWindow.ShowDialog() != true) return;
            manual = manualWindow.Result;
        }

        var results = PlanningGenerator.Generate(App.Db, year, DateTime.Today, manual);
        var lines = results.Select(r => r.Technicians == 0
            ? $"{r.TradeName} : aucun technicien actif rattaché, ignoré."
            : $"{r.TradeName} : {r.Occurrences} affectations pour {r.Technicians} technicien(s)" + (r.MpIgnored > 0 ? $" ({r.MpIgnored} MP sans mois ignorées)." : "."));
        App.Dialogs.ShowMessage("Planning de charge " + year, results.Count == 0 ? "Aucun corps de métier." : string.Join("\n", lines));

        SelectedItem?.Reset();
        CurrentViewModel = SelectedItem?.GetOrCreateViewModel();
    }

    [RelayCommand] private void ShowHelp() => SelectedItem = HelpItem;
    [RelayCommand] private void ShowSettings() => SelectedItem = SettingsItem;
}
