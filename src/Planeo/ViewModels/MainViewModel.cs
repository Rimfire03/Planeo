using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Planeo.Core.Models;
using Planeo.Core.Services;
using Planeo.Core.Services.Licensing;

namespace Planeo.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    public ObservableCollection<NavigationItem> NavigationItems { get; } = new();

    public NavigationItem PlanningItem { get; }
    public NavigationItem TechniciansItem { get; }
    public NavigationItem TradesItem { get; }
    public NavigationItem HelpItem { get; } = new("Aide", "❓", () => new HelpViewModel());
    public NavigationItem SettingsItem { get; }
    public NavigationItem NotificationsItem { get; }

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
    [ObservableProperty] private int _notificationBadge;

    public bool HasNotificationBadge => NotificationBadge > 0;
    partial void OnNotificationBadgeChanged(int value) => OnPropertyChanged(nameof(HasNotificationBadge));

    /// <summary>Logo de l'entreprise en haut de la barre latérale (null si aucun).</summary>
    public System.Windows.Media.ImageSource? LogoImage => App.CompanyLogoImage;

    private readonly Action _onLogoChanged, _onSitesChanged, _onModulesChanged, _onLicenseChanged;

    public MainViewModel()
    {
        PlanningItem = new NavigationItem("Planning", "📅", () => new PlanningViewModel());
        TechniciansItem = new NavigationItem("Techniciens", "👷", () => new TechniciansViewModel());
        TradesItem = new NavigationItem("Corps de métier", "🛠", () => new TradesViewModel(this));
        SettingsItem = new NavigationItem("Paramètres", "⚙", () => new SettingsViewModel(this));
        NotificationsItem = new NavigationItem("Notifications", "🔔", () => new TomLine.UI.Wpf.Controls.NotificationCenterView(CenterNotifications, _ => { },
            "Interventions en retard et interventions du jour."));

        NavigationItems.Add(PlanningItem);
        NavigationItems.Add(TechniciansItem);
        NavigationItems.Add(TradesItem);
        RefreshTradeItems();
        RefreshNotificationBadge();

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

        SelectedItem = PlanningItem;
    }

    private readonly List<NavigationItem> _tradeItems = new();

    /// <summary>Une entrée de menu par corps de métier (sous « Planning »), relue après chaque création, renommage ou suppression.</summary>
    public void RefreshTradeItems()
    {
        foreach (var i in _tradeItems) NavigationItems.Remove(i);
        _tradeItems.Clear();
        var at = NavigationItems.IndexOf(PlanningItem) + 1;
        foreach (var t in App.Db.Trades.AsNoTracking().OrderBy(t => t.Nom).ToList())
        {
            var id = t.Id;
            var item = new NavigationItem(t.Nom, "🔧", () => new PlanningViewModel(id));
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

    /// <summary>Recalcule le nombre d'interventions en retard affiché à côté de « Notifications ».</summary>
    public void RefreshNotificationBadge()
    {
        try { NotificationBadge = NotificationService.LateCount(App.Db, DateTime.Today); }
        catch { NotificationBadge = 0; }
    }

    /// <summary>Oublie les écrans déjà construits (sauf l'écran affiché) pour qu'ils relisent la base à la prochaine ouverture.</summary>
    public void ResetOtherScreens()
    {
        foreach (var item in NavigationItems)
            if (item != SelectedItem) item.Reset();
    }

    public void ShowNotifications() => SelectedItem = NotificationsItem;

    /// <summary>Alertes au format du centre de notifications commun (TomLine.Notifications) : seules les interventions en
    /// retard comptent dans la cloche ; celles du jour sont des informations.</summary>
    private IReadOnlyList<TomLine.Notifications.AppNotification> CenterNotifications()
    {
        var items = NotificationService.Build(App.Db, DateTime.Today).Select(n => new TomLine.Notifications.AppNotification(
            $"{n.Level}:{n.Date:yyyyMMdd}:{n.Title}",
            n.Level == Core.Services.NotificationLevel.Late ? TomLine.Notifications.NotificationLevel.Alert : TomLine.Notifications.NotificationLevel.Info,
            n.Title, n.Detail, "",
            CountsInBadge: n.Level == Core.Services.NotificationLevel.Late));
        return TomLine.Notifications.NotificationCenter.Sort(items);
    }

    partial void OnSelectedItemChanged(NavigationItem? value)
    {
        foreach (var item in NavigationItems) item.IsSelected = item == value;
        HelpItem.IsSelected = value == HelpItem;
        SettingsItem.IsSelected = value == SettingsItem;
        NotificationsItem.IsSelected = value == NotificationsItem;

        // Serveur de base de données : d'autres postes écrivent en même temps. On oublie les lignes déjà lues
        // (rien n'est en attente, les modifications sont enregistrées tout de suite) pour relire le serveur.
        if (App.DbFactory.IsServer && !App.Db.ChangeTracker.HasChanges()) App.Db.ChangeTracker.Clear();

        value?.Reset(); // écran reconstruit à chaque sélection : données toujours à jour (autre poste)
        CurrentViewModel = value?.GetOrCreateViewModel();
        RefreshNotificationBadge();
    }

    [RelayCommand] private void ShowHelp() => SelectedItem = HelpItem;
    [RelayCommand] private void ShowSettings() => SelectedItem = SettingsItem;
    [RelayCommand] private void ShowNotificationsPage() => ShowNotifications();
}
