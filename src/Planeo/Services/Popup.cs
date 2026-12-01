using System.Windows;
using System.Windows.Controls;

namespace Planeo.Services;

/// <summary>Fenêtre de message unique de l'application (même apparence que la boîte « Anomalie de saisie ») : remplace MessageBox.</summary>
public static class Popup
{
    /// <summary>Une page du <see cref="Flow"/> : titre, texte et boutons (empilés ; le premier est le bouton par défaut, le dernier répond à Échap).</summary>
    public sealed record Page(string Title, string Message, string[] Buttons, string[]? Inputs = null);

    /// <summary>Message à plusieurs boutons : retourne l'index du bouton choisi, ou -1 si fermée sans choix.</summary>
    public static int Choice(Window? owner, string title, string message, params string[] buttons) =>
        Flow(owner, ans => ans.Count == 0 ? (new Page(title, message, buttons), 1) : null) is { } r ? r[0] : -1;

    /// <summary>Enchaîne plusieurs pages dans la même fenêtre, sans la fermer (« Page 1/2 » si plusieurs). <paramref name="next"/> reçoit
    /// les réponses déjà données et retourne la page suivante avec le nombre total de pages prévu, ou null quand c'est fini.
    /// Retourne les réponses (index de bouton par page), ou null si la fenêtre est fermée avant la fin.</summary>
    public static List<int>? Flow(Window? owner, Func<IReadOnlyList<int>, (Page Page, int Total)?> next, List<string[]?>? inputs = null)
    {
        owner ??= Application.Current?.MainWindow is { IsVisible: true } mw ? mw : null;
        var answers = new List<int>();
        if (next(answers) is not { } first) return answers;
        var finished = false;
        var window = new Window
        {
            Owner = owner, WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight, MinWidth = 340, MaxWidth = 560, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = owner is null
        };

        void Render((Page Page, int Total) step)
        {
            window.Title = step.Page.Title;
            var panel = new StackPanel { Margin = new Thickness(20) };
            if (step.Total > 1)
                panel.Children.Add(new TextBlock { Text = $"Page {answers.Count + 1}/{step.Total}", Opacity = 0.6, Margin = new Thickness(0, 0, 0, 6) });
            // shortcut: texte long (ex. détail d'erreur) : défilement au-delà de 480 px de haut
            panel.Children.Add(new ScrollViewer
            {
                MaxHeight = 480, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 14),
                Content = new TextBlock { Text = step.Page.Message, TextWrapping = TextWrapping.Wrap }
            });
            var boxes = new List<TextBox>();
            foreach (var label in step.Page.Inputs ?? Array.Empty<string>())
            {
                panel.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 3) });
                var box = new TextBox { Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 10), HorizontalContentAlignment = HorizontalAlignment.Right };
                boxes.Add(box); panel.Children.Add(box);
            }
            if (boxes.Count > 0) window.Loaded += (_, _) => boxes[0].Focus();
            var buttons = step.Page.Buttons;
            for (var i = 0; i < buttons.Length; i++)
            {
                var index = i;
                var b = new Button { Content = buttons[i], Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 0, 6), IsDefault = i == 0, IsCancel = i == buttons.Length - 1 };
                if (Application.Current?.TryFindResource(i == 0 ? "PrimaryButton" : "SecondaryButton") is Style style) b.Style = style;
                b.Click += (_, _) =>
                {
                    inputs?.Add(boxes.Count == 0 ? null : boxes.Select(t => t.Text).ToArray());
                    answers.Add(index);
                    if (next(answers) is { } following) Render(following);
                    else { finished = true; window.Close(); }
                };
                panel.Children.Add(b);
            }
            window.Content = panel;
        }

        Render(first);
        window.ShowDialog();
        return finished ? answers : null;
    }

    /// <summary>Remplace <see cref="MessageBox.Show(string, string, MessageBoxButton, MessageBoxImage)"/> avec l'apparence de l'application.</summary>
    public static MessageBoxResult Show(Window? owner, string message, string title, MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.None)
    {
        var (labels, results) = buttons switch
        {
            MessageBoxButton.YesNo => (new[] { "Oui", "Non" }, new[] { MessageBoxResult.Yes, MessageBoxResult.No }),
            MessageBoxButton.YesNoCancel => (new[] { "Oui", "Non", "Annuler" }, new[] { MessageBoxResult.Yes, MessageBoxResult.No, MessageBoxResult.Cancel }),
            MessageBoxButton.OKCancel => (new[] { "OK", "Annuler" }, new[] { MessageBoxResult.OK, MessageBoxResult.Cancel }),
            _ => (new[] { "OK" }, new[] { MessageBoxResult.OK })
        };
        var i = Choice(owner, title, message, labels);
        return i < 0 ? results[^1] : results[i]; // fermée sans choix : dernier bouton (Non / Annuler / OK)
    }

    public static MessageBoxResult Show(string message, string title, MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None) =>
        Show(null, message, title, buttons, image);
}
