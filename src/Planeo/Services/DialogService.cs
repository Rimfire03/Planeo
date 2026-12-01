using System.Windows;
using Planeo.Views.Dialogs;

namespace Planeo.Services;

public interface IDialogService
{
    void ShowMessage(string title, string message);
    bool ShowConfirm(string title, string message);
    bool EditFields(string title, List<EditField> fields);
    /// <summary>Boîte à plusieurs boutons : retourne l'index du bouton choisi, ou -1 si la boîte est fermée sans choix.</summary>
    int ShowChoice(string title, string message, params string[] buttons);
}

public class DialogService : IDialogService
{
    public void ShowMessage(string title, string message) =>
        Popup.Show(null, message, title);

    public bool ShowConfirm(string title, string message) =>
        Popup.Show(null, message, title, MessageBoxButton.YesNo) == MessageBoxResult.Yes;

    public int ShowChoice(string title, string message, params string[] buttons) => Popup.Choice(null, title, message, buttons);

    public bool EditFields(string title, List<EditField> fields)
    {
        var window = new DynamicEditWindow(title, fields) { Owner = Application.Current.MainWindow };
        return window.ShowDialog() == true;
    }
}
