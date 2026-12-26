using System.Linq;
using CommunityToolkit.Mvvm.Input;

namespace StreamDak.ViewModels;

/// <summary>Page web plein cadre : une seule tuile, gardée tant que la page et son adresse ne changent pas.</summary>
public partial class MainViewModel
{
    /// <summary>Emprise d'une page web : « toute la grille » (la grille ramène l'emprise à ses colonnes et à ses lignes).</summary>
    const int WholeGrid = 64;

    /// <summary>
    /// Page web : une seule tuile, le widget web, sur toute la grille (100 % de la largeur et de la hauteur de l'espace central).
    /// Tant que la page et son adresse ne changent pas, la tuile (donc le cadre WebView2 et la page chargée) est gardée.
    /// </summary>
    void BuildWebPageTile(DeckPage page)
    {
        var key = new TileKey("webpage", CurrentPlace, -1, null, page.Name, false, IsEdit, Options: page.Url);
        if (Tiles.Count != 1 || _tileKeys.Count != 1 || _tileKeys[0] != key)
        {
            Tiles.Clear();
            _tileKeys.Clear();
            Tiles.Add(CreateWebPageTile(page));
            _tileKeys.Add(key);
        }
        if (_typing && !Tiles.OfType<WebWidgetViewModel>().Any(w => w.IsTyping)) StopTyping();
        UpdateLiveTimer();
        ApplySelection();
    }

    WebWidgetViewModel CreateWebPageTile(DeckPage page)
    {
        // Bouton de passage, jamais écrit dans le document : il donne au widget web sa couleur, son adresse et son titre
        var button = new DeckButton { Label = page.Name, Widget = WidgetTypes.Web, Color = "#0E7490" };
        button.SetOption(WidgetOptionKeys.Url, page.Url);
        WidgetTypes.IsWebAddress(page.Url, out var uri);
        var web = new WebWidgetViewModel
        {
            Button = button, Edit = new RelayCommand(OpenPageMenu), AccessibleName = Loc.F($"Page web {page.Name}"), Source = uri,
            FrameKey = uri == null ? null : $"page|{CurrentProfile.Name}|{page.Name}|{uri.AbsoluteUri}",
            Suspended = WebSuspended,
            MissingAddressMessage = Loc.T("Cette page web n'a pas d'adresse valide : mode édition › Page › Adresse de la page web"),
            Cell = 0, ColSpan = WholeGrid, RowSpan = WholeGrid,
            ZoomPercent = page.Zoom == 0 ? WebZoom.Normal : WebZoom.Clamp(page.Zoom),
            IdleExit = ThemeOverrideKeys.WebIdle(_doc.Config),
            InputMode = IsEdit ? WebInputModes.Passive : WebInputModes.Normalize(page.WebInput),   // en édition, le cadre ne capte jamais la souris
        };
        string profileName = CurrentProfile.Name;
        int pageIndex = _page;
        web.ZoomChanged = z => _doc.UpdateSettings(c =>
        {
            if (ConfigNormalizer.FindProfile(c, profileName) is { } p && pageIndex < p.Pages.Count && p.Pages[pageIndex].IsWeb)
                p.Pages[pageIndex].Zoom = WebZoom.ForStorage(z);
        }, Loc.T("Zoom de la page web"));
        web.Face = TileFaceData.From(button);
        web.TypingRequested = on => SetTyping(on ? web : null, on);
        web.BrowserRequested = OpenInBrowser;
        web.DialogRequested = ShowDialogAsync;          // boîtes de la page et identifiants : dans le deck, jamais une fenêtre (AUDIT-3 7.1, 7.3)
        web.ExternalLaunchRequested = OpenInBrowser;    // programme autorisé et confirmé (Q3)
        return web;
    }
}
