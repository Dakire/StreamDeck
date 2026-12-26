using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using StreamDak.SettingsSections;
using StreamDak.ViewModels;

namespace StreamDak;

/// <summary>Fenêtre des paramètres : la logique vit dans <see cref="SettingsViewModel"/>, ici seulement les dialogues.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "Le ViewModel est libéré à la fermeture de la fenêtre (Closed), fin de vie d'une Window WPF.")]
public partial class SettingsWindow : Wpf.Ui.Controls.FluentWindow, ISettingsShell
{
    readonly SettingsViewModel _vm;

    /// <summary>Paramètres sur le document partagé ; le ViewModel est libéré à la fermeture.</summary>
    public SettingsWindow(IServiceProvider services)
    {
        _vm = ActivatorUtilities.CreateInstance<SettingsViewModel>(services, this);   // la fenêtre est le « shell » du ViewModel
        DataContext = _vm;
        Resources.MergedDictionaries.Add(SettingsSectionView.CommonStyles());   // avant la lecture du XAML, qui s'en sert
        InitializeComponent();
        AddSectionCards();
        Icon = Application.Current.MainWindow?.Icon;
        if (_vm.SavedWindowSize is { } size)
        {
            // Jamais plus grande que la zone de travail : un écran débranché depuis ne doit pas laisser une fenêtre hors de portée
            Width = Math.Min(size.Width, SystemParameters.WorkArea.Width);
            Height = Math.Min(size.Height, SystemParameters.WorkArea.Height);
        }
        ((FrameworkElement)Content).SizeChanged += (_, e) => _vm.ShowSidePreview = e.NewSize.Width >= SidePreviewMinWidth;
        Closing += (_, _) => { if (WindowState == WindowState.Normal) _vm.RememberWindowSize(ActualWidth, ActualHeight); };
        Activated += (_, _) => _vm.OnWindowActivated();
        Closed += (_, _) => OnClosed();
    }

    /// <summary>Largeur à partir de laquelle l'aperçu du deck tient à côté des réglages.</summary>
    const double SidePreviewMinWidth = 1100;

    /// <summary>
    /// Libération à la fermeture, une seule fois, chronométrée étape par étape : une ligne dans le journal, en avertissement au-delà de 100 ms
    /// (la fermeture gelait l'interface 6 s avant la correction du parcours de <see cref="WindowCleanup"/>).
    /// </summary>
    void OnClosed()
    {
        if (_closed) return;
        _closed = true;
        var total = System.Diagnostics.Stopwatch.StartNew();
        foreach (var (section, _) in _cards) section.PropertyChanged -= OnSectionChanged;   // la liste liée garde les sections un moment : elles retiendraient la fenêtre
        _vm.Dispose();
        long vm = total.ElapsedMilliseconds;
        WindowCleanup.ReleaseTitleBars(this);
        long bars = total.ElapsedMilliseconds - vm;
        var line = Loc.F($"Fermeture des paramètres : {total.ElapsedMilliseconds} ms (réglages en attente et abonnements {vm} ms, barres de titre {bars} ms)");
        if (total.ElapsedMilliseconds > 100) Log.Warn(line); else Log.Info(line);
    }

    bool _closed;

    /// <inheritdoc/>
    public async Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false)
    {
        // Dans la fenêtre (AUDIT-3 3.5) : plus de fenêtre modale séparée ; le bouton de validation reçoit le focus clavier
        var answer = _vm.ConfirmInWindowAsync(title, message, confirmText, danger);
        await Dispatcher.InvokeAsync(() => DialogOk.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
        return await answer;
    }

    /// <inheritdoc/>
    public async Task<bool> ConfirmWithPreviewAsync(DeckDialogViewModel box)
    {
        var answer = _vm.ShowInWindowAsync(box);
        await Dispatcher.InvokeAsync(() => DialogOk.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
        return await answer;
    }

    // ---------- cartes des sections : une vue n'est construite qu'à son premier affichage, puis gardée (TODO 5.1) ----------

    readonly List<(SettingsSectionViewModel Section, Border Card)> _cards = new();
    bool _fillQueued;

    void AddSectionCards()
    {
        var style = (Style)FindResource("SettingsSection");
        foreach (var section in _vm.Sections)
        {
            var card = new Border { Style = style, Tag = section.Id };
            _cards.Add((section, card));
            CardsPanel.Children.Add(card);
            section.PropertyChanged += OnSectionChanged;
            ShowCard(section, card);
        }
    }

    void OnSectionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsSectionViewModel.IsShown) && _cards.FirstOrDefault(c => c.Section == sender) is { Card: { } card } shown) ShowCard(shown.Section, card);
    }

    void ShowCard(SettingsSectionViewModel section, Border card)
    {
        card.Visibility = section.IsShown ? Visibility.Visible : Visibility.Collapsed;
        if (!section.IsShown || card.Child != null) return;
        if (!_vm.IsSearching) { card.Child = SettingsSectionView.Create(section.Id); return; }
        // Une recherche peut montrer toutes les sections dès la première lettre : construites une par une, la frappe ne se fige pas
        if (_fillQueued) return;
        _fillQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, FillNextCard);
    }

    void FillNextCard()
    {
        _fillQueued = false;
        if (_closed || Unfilled().FirstOrDefault() is not { Card: { } card } next) return;
        card.Child = SettingsSectionView.Create(next.Section.Id);
        if (!Unfilled().Any()) return;
        _fillQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, FillNextCard);
    }

    IEnumerable<(SettingsSectionViewModel Section, Border Card)> Unfilled() => _cards.Where(c => c.Section.IsShown && c.Card.Child == null);

    /// <summary>Construit tout de suite les sections affichées qu'une recherche n'a pas encore remplies.</summary>
    internal void FillShownSections()
    {
        foreach (var (section, card) in Unfilled().ToList()) card.Child = SettingsSectionView.Create(section.Id);
    }

    /// <summary>Une section choisie dans la liste : hors recherche elle remplace la précédente, pendant une recherche la page défile jusqu'à elle.</summary>
    void OnSectionSelected(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!IsInitialized || _vm.SelectedSection is not { } section) return;   // premier choix posé par la liaison pendant le chargement du XAML
        if (_vm.IsSearching) ScrollToSection(section.Id); else Scroller.ScrollToTop();
    }

    /// <summary>Montre une section (ouverture depuis le deck : mise à jour, intégration à régler, diagnostic) ; une recherche en cours est effacée.</summary>
    internal void ShowSection(string id)
    {
        if (_vm.Sections.FirstOrDefault(s => s.Id == id && s.Available) is not { } section) return;
        _vm.SettingsSearch = "";
        _vm.SelectedSection = section;
    }

    /// <summary>Ctrl + F : recherche d'un réglage.</summary>
    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.F && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control && !_vm.HasDialog)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        base.OnPreviewKeyDown(e);
    }

    /// <summary>Fait défiler jusqu'à la carte d'une section ; false si elle est masquée ou introuvable.</summary>
    internal bool ScrollToSection(string id)
    {
        var card = CardsPanel.Children.OfType<FrameworkElement>().FirstOrDefault(c => Equals(c.Tag, id));
        if (card is not { Visibility: Visibility.Visible }) return false;
        FillShownSections();       // celles qui la précèdent la décalent
        CardsPanel.UpdateLayout();
        var top = card.TransformToAncestor(CardsPanel).Transform(new Point()).Y;
        Scroller.ScrollToVerticalOffset(Math.Max(0, top - 8));
        return true;
    }

    /// <inheritdoc/>
    public string? PickOpenFile(string title, string filter)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter };
        return dlg.ShowDialog(this) == true ? dlg.FileName : null;
    }

    /// <inheritdoc/>
    public string? PickSaveFile(string title, string filter, string defaultName)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = title, Filter = filter, FileName = defaultName, OverwritePrompt = true };
        return dlg.ShowDialog(this) == true ? dlg.FileName : null;
    }
}
