using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using Wpf.Ui.Appearance;

namespace StreamDak;

/// <summary>Jeu de couleurs (hexadécimal) d'un thème. Séparé des brushes pour pouvoir vérifier les contrastes dans les tests.</summary>
public sealed record Palette(
    string Window, string Bar, string TopBar, string Panel, string Surface, string SurfaceHi, string Line, string Grip,
    string Dim, string Text, string TextSoft, string Placeholder, string Accent, string AccentText, string Danger, string Scrim,
    string Input, string EditorBg, string Focus, string Success, string StatusBg, string StatusLine, string StatusText,
    string OnAccent, string AccentContainer, string OnAccentContainer, string SecondaryContainer, string OnSecondaryContainer,
    string TileTop, string TileBottom, string Badge, string OnBadge,
    string Hover = "#14FFFFFF", string Pressed = "#24FFFFFF", string SuccessContainer = "#173D2E")
{
    /// <summary>Couleurs des menus, qui se détachent du deck par le contraste ; null : celles des panneaux (contraste élevé, couleurs choisies par l'utilisateur).</summary>
    public MenuColors? Menu { get; init; }
}

/// <summary>Feuille de menu : fond, entrée survolée, texte, texte atténué, filet, repère (valeur en cours) et action dangereuse.</summary>
public sealed record MenuColors(string Background, string Hover, string Text, string Dim, string Line, string Mark, string Danger)
{
    /// <summary>Feuille crème des thèmes sombres.</summary>
    public static readonly MenuColors Cream = new("#EDE8DF", "#FFFFFF", "#1A1814", "#5A554C", "#D3CCBF", "#9C2A14", "#B3182A");
    /// <summary>Feuille blanche du thème clair.</summary>
    public static readonly MenuColors White = new("#FFFFFF", "#F1EDE6", "#1A1814", "#5A554C", "#E2DCD1", "#A32A14", "#B3182A");
    /// <summary>Feuille presque noire du thème AMOLED : pas de grande surface claire sur un écran éteint.</summary>
    public static readonly MenuColors Night = new("#1C1B19", "#33312D", "#F7F5F1", "#BDB8AE", "#3A3834", "#FF8A70", "#FFB4AB");
}

/// <summary>Palette claire / sombre de l'application ; sombre par défaut pour les nouvelles configurations, « système » suit Windows.</summary>
public static class Theme
{
    /// <summary>
    /// Couleur source du thème Material Design 3 : toutes les couleurs de l'interface en sont tirées (palettes tonales, voir <see cref="MaterialColor"/>).
    /// Un seul accent, l'orange vif du logo ; les neutres (surfaces, textes) sont des gris chauds écrits à la main, et la couleur vient des touches (ADR 0055).
    /// </summary>
    public const string Seed = "#FF5A3C";

    // Thème MD3 : surfaces tonales (l'élévation se lit par le ton, pas par une ombre), accent « primary » (clair en sombre, foncé en clair)
    // avec la couleur à poser dessus (OnAccent), conteneurs primaire et secondaire pour les éléments sélectionnés.
    // AccentText : l'accent utilisé comme texte ou contour sur un fond de panneau.
    /// <summary>Palette sombre (thème par défaut des nouvelles configurations).</summary>
    public static readonly Palette DarkPalette = Layered(Build(MaterialScheme.Create(Seed, dark: true), dark: true, amoled: false), dark: true, amoled: false);

    /// <summary>Palette AMOLED : fond noir pur (pixels éteints sur un écran OLED), surfaces à peine plus claires.</summary>
    public static readonly Palette AmoledPalette = Layered(Build(MaterialScheme.Create(Seed, dark: true, amoled: true), dark: true, amoled: true), dark: true, amoled: true);

    /// <summary>Palette claire.</summary>
    public static readonly Palette LightPalette = Layered(Build(MaterialScheme.Create(Seed, dark: false), dark: false, amoled: false), dark: false, amoled: false);

    /// <summary>
    /// Palette « TIXIA » : orange en accent, fonds sombres chauds (bruns), texte crème. Le texte posé sur l'orange est brun presque noir (contraste 7 : 1).
    /// Valeurs écrites à la main (pas dérivées d'une couleur source) ; contrastes vérifiés par les tests de thème.
    /// </summary>
    public static readonly Palette TixiaPalette = new(
        Window: "#1A120C", Bar: "#231913", TopBar: "#00000000", Panel: "#231913", Surface: "#2D211A", SurfaceHi: "#382A21",
        Line: "#4A3A2F", Grip: "#6B584A", Dim: "#C9B5A3", Text: "#F7EDE4", TextSoft: "#E0D0C2", Placeholder: "#99826F",
        Accent: "#FF7A1A", AccentText: "#FF8F3D", Danger: "#FF8A80", Scrim: "#B3000000",
        Input: "#140D08", EditorBg: "#1A120C", Focus: "#FFF3E8", Success: "#5CD6A0", StatusBg: "#4A1F1A", StatusLine: "#8A4A40", StatusText: "#FFDAD4",
        OnAccent: "#2B1100", AccentContainer: "#5A2A0A", OnAccentContainer: "#FFDCC2", SecondaryContainer: "#4A3426", OnSecondaryContainer: "#F5DCC8",
        TileTop: "#382A21", TileBottom: "#2D211A", Badge: "#D13438", OnBadge: "#FFFFFF",
        Hover: "#14F7EDE4", Pressed: "#24F7EDE4", SuccessContainer: "#1F3A2E")
    { Menu = MenuColors.Cream };

    /// <summary>Associe les rôles Material Design 3 aux couleurs nommées de l'application.</summary>
    static Palette Build(MaterialScheme m, bool dark, bool amoled) => new(
        Window: m.Surface, Bar: m.SurfaceContainer, TopBar: dark ? "#00000000" : "#00FFFFFF", Panel: m.SurfaceContainer,
        Surface: m.SurfaceContainerHigh, SurfaceHi: m.SurfaceContainerHighest,
        Line: m.OutlineVariant, Grip: Mix(m.OutlineVariant, m.Outline, 0.5),
        Dim: m.OnSurfaceVariant, Text: m.OnSurface, TextSoft: Mix(m.OnSurface, m.OnSurfaceVariant, 0.5), Placeholder: m.Outline,
        Accent: m.Primary, AccentText: dark ? m.Primary : Mix(m.Primary, m.OnPrimaryContainer, 0.25), Danger: m.Error,
        Scrim: amoled ? "#B3000000" : dark ? "#A6000000" : "#52000000",
        Input: m.SurfaceContainerLowest, EditorBg: m.Surface, Focus: m.OnSurface, Success: dark ? "#5CD6A0" : "#0F7A52",
        StatusBg: m.ErrorContainer, StatusLine: Mix(m.ErrorContainer, m.Error, 0.5), StatusText: m.OnErrorContainer,
        OnAccent: m.OnPrimary, AccentContainer: m.PrimaryContainer, OnAccentContainer: m.OnPrimaryContainer,
        SecondaryContainer: m.SecondaryContainer, OnSecondaryContainer: m.OnSecondaryContainer,
        TileTop: dark ? m.SurfaceContainerHighest : m.SurfaceContainerLowest, TileBottom: dark ? m.SurfaceContainerHigh : m.SurfaceContainerLow,
        // Pastille de notifications : un rouge franc dans les deux thèmes (l'erreur Material est rose en sombre) avec du blanc dessus, contraste testé
        Badge: dark ? "#D13438" : "#B42318", OnBadge: "#FFFFFF");

    /// <summary>
    /// Neutres écrits à la main (ADR 0055) : presque noir chaud, noir pur ou papier, et des surfaces séparées par des marches régulières (≥ 1,08 : 1 de contraste)
    /// pour que chaque niveau se distingue à l'écran. L'accent orange est le même dans les trois thèmes, avec un texte brun presque noir dessus ; l'onglet actif est
    /// inversé (blanc sur sombre, noir sur clair). Survol et appui sont des voiles de la couleur du texte.
    /// </summary>
    static Palette Layered(Palette p, bool dark, bool amoled)
    {
        var text = dark ? "#F7F5F1" : "#1A1814";
        var window = amoled ? "#000000" : dark ? "#121211" : "#F6F3EE";
        var (a, b, c) = amoled ? (0.075, 0.13, 0.185) : dark ? (0.055, 0.105, 0.155) : (0.05, 0.095, 0.14);
        var panel = Mix(window, text, a);
        var surface = Mix(window, text, b);
        var hi = Mix(window, text, c);
        string veil(int alpha) => $"#{alpha:X2}{text[1..]}";
        return p with
        {
            Text = text, Focus = text, TextSoft = dark ? "#D9D5CC" : "#3B3730", Dim = dark ? "#BDB8AE" : "#5A554C",
            Placeholder = dark ? "#8C877D" : "#7D776C", Line = dark ? "#3A3834" : "#D5CFC4", Grip = dark ? "#6E6A62" : "#A8A196",
            Accent = Seed, OnAccent = "#2A0D07", AccentText = dark ? "#FF8A70" : "#A32A14",
            AccentContainer = dark ? "#5C2014" : "#FFD9D0", OnAccentContainer = dark ? "#FFDAD2" : "#4A1206",
            SecondaryContainer = dark ? "#F7F5F1" : "#1A1814", OnSecondaryContainer = dark ? "#121211" : "#FFFFFF",
            Danger = dark ? p.Danger : Mix(p.Danger, "#000000", 0.22),   // en clair, les surfaces plus marquées demandent un rouge plus profond pour garder 4,5 : 1
            Window = window, EditorBg = window, Bar = panel, Panel = panel, Surface = surface, SurfaceHi = hi,
            Input = dark ? Mix(window, "#000000", 0.35) : "#FFFFFF",
            TileTop = dark ? hi : "#FFFFFF", TileBottom = dark ? surface : Mix("#FFFFFF", window, 0.5),
            Hover = veil(dark ? 0x14 : 0x0F), Pressed = veil(dark ? 0x24 : 0x1C),
            SuccessContainer = Mix(window, p.Success, dark ? 0.2 : 0.14),
            Menu = amoled ? MenuColors.Night : dark ? MenuColors.Cream : MenuColors.White,
        };
    }

    /// <summary>Fond des touches avant teinte : un cran au-dessus des surfaces pour détacher la grille du fond.</summary>
    static string TileBase => Mix(Current.TileTop, Current.TileBottom, 0.35);
    /// <summary>Part de la couleur du bouton dans une touche calme (sombre, clair).</summary>
    public const double TintDark = 0.27, TintLight = 0.17;

    /// <summary>true si le thème sombre est appliqué.</summary>
    public static bool Dark { get; private set; } = true;
    /// <summary>Palette du thème appliqué.</summary>
    public static Palette Current => HighContrastPalette ?? _custom ?? BasePalette;

    /// <summary>Palette du thème choisi, sans les couleurs personnalisées.</summary>
    public static Palette BasePalette => Tixia ? TixiaPalette : Amoled ? AmoledPalette : Dark ? DarkPalette : LightPalette;

    static Palette? _custom;
    static IReadOnlyDictionary<string, string>? _overrides;

    /// <summary>true pour le thème TIXIA (sombre, accent orange). Applicable par <c>Apply("tixia")</c> ; non proposé dans les paramètres tant que le schéma de thème n'est pas validé.</summary>
    public static bool Tixia { get; private set; }

    /// <summary>true si Windows est en mode contraste élevé : les brushes <c>Deck*</c> viennent alors de <see cref="System.Windows.SystemColors"/> (ADR 0031).</summary>
    public static bool HighContrast => HighContrastPalette != null;

    /// <summary>Palette tirée des couleurs système du contraste élevé (null hors contraste élevé).</summary>
    public static Palette? HighContrastPalette { get; private set; }

    /// <summary>Surcharge pour les tests : force le contraste élevé avec cette palette (null pour suivre le réglage de Windows).</summary>
    public static Palette? ForcedHighContrast { get; set; }

    static string _mode = "system";
    static bool _watching;

    static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Palette de contraste élevé à partir des couleurs système (texte, fond, sélection, texte désactivé, lien).</summary>
    public static Palette BuildHighContrast(string windowText, string window, string highlight, string highlightText, string grayText, string hotTrack) => new(
        Window: window, Bar: window, TopBar: window, Panel: window, Surface: window, SurfaceHi: window,
        Line: windowText, Grip: windowText, Dim: windowText, Text: windowText, TextSoft: windowText, Placeholder: grayText,
        Accent: highlight, AccentText: hotTrack, Danger: windowText, Scrim: "#CC000000",
        Input: window, EditorBg: window, Focus: windowText, Success: hotTrack, StatusBg: window, StatusLine: windowText, StatusText: windowText,
        OnAccent: highlightText, AccentContainer: highlight, OnAccentContainer: highlightText, SecondaryContainer: highlight, OnSecondaryContainer: highlightText,
        TileTop: window, TileBottom: window, Badge: highlight, OnBadge: highlightText);

    static Palette SystemHighContrast() => BuildHighContrast(Hex(System.Windows.SystemColors.WindowTextColor), Hex(System.Windows.SystemColors.WindowColor),
        Hex(System.Windows.SystemColors.HighlightColor), Hex(System.Windows.SystemColors.HighlightTextColor), Hex(System.Windows.SystemColors.GrayTextColor),
        Hex(System.Windows.SystemColors.HotTrackColor));
    /// <summary>true pour le thème AMOLED (sombre à fond noir).</summary>
    public static bool Amoled { get; private set; }

    // Raccourcis conservés pour le code existant
    /// <summary>Surface du thème appliqué (raccourci).</summary>
    public static string Surface => Current.Surface;
    /// <summary>Surface surélevée du thème appliqué (raccourci).</summary>
    public static string SurfaceHi => Current.SurfaceHi;
    /// <summary>Accent du thème appliqué (raccourci).</summary>
    public static string Accent => Current.Accent;

    /// <summary>Teinte de fond Mica de repli : la couleur de config par défaut laisse Mica visible.</summary>
    public const string DefaultBackground = ConfigNormalizer.DefaultBackground;

    /// <summary>Le thème ou le style des icônes a changé : les vues qui ne passent pas par DynamicResource se redessinent.</summary>
    public static event Action? Changed;

    /// <summary>Signale un changement d'apparence qui n'est pas un changement de thème (style des icônes).</summary>
    public static void RaiseChanged() => Changed?.Invoke();

    /// <summary>mode : "system" | "dark" | "light" | "amoled".</summary>
    public static void Apply(string mode, IReadOnlyDictionary<string, string>? overrides = null)
    {
        _mode = mode;
        _overrides = overrides;
        if (!_watching)
        {
            _watching = true;
            // Windows entre en contraste élevé (ou en sort) pendant l'exécution : les brushes suivent sans redémarrage
            System.Windows.SystemParameters.StaticPropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(System.Windows.SystemParameters.HighContrast) or null)
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Apply(_mode, _overrides));
            };
        }
        HighContrastPalette = ForcedHighContrast ?? (System.Windows.SystemParameters.HighContrast ? SystemHighContrast() : null);
        bool dark = mode.ToLowerInvariant() switch
        {
            "dark" or "amoled" or "tixia" => true,
            "light" => false,
            _ => SystemUsesDark(),
        };
        if (HighContrastPalette != null) dark = Luminance(HighContrastPalette.Window) < 0.5;
        Dark = dark;
        Amoled = !HighContrast && dark && mode.Equals("amoled", StringComparison.OrdinalIgnoreCase);
        Tixia = !HighContrast && mode.Equals("tixia", StringComparison.OrdinalIgnoreCase);
        _custom = HighContrast ? null : ThemeCustom.Apply(BasePalette, overrides) is var custom && !ReferenceEquals(custom, BasePalette) ? custom : null;
        var accent = (Color)ColorConverter.ConvertFromString(Current.Accent);
        ApplicationThemeManager.Apply(dark ? ApplicationTheme.Dark : ApplicationTheme.Light);
        // Notre accent en clair comme en sombre (WPF-UI l'éclaircit en sombre par défaut)
        ApplicationAccentColorManager.Apply(accent, accent,
            (Color)ColorConverter.ConvertFromString(Mix(Current.Accent, Current.AccentContainer, 0.35)), (Color)ColorConverter.ConvertFromString(Mix(Current.Accent, Current.AccentContainer, 0.6)));
        Fills.Clear();
        PublishResources();
        Changed?.Invoke();
    }

    /// <summary>Expose la palette au XAML (DynamicResource) : les vues suivent le thème sans reconstruction.</summary>
    static void PublishResources()
    {
        var p = Current;
        var r = System.Windows.Application.Current.Resources;
        // Les boutons « Primary » de WPF-UI suivent notre accent (en sombre, WPF-UI l'éclaircit par défaut)
        r["AccentFillColorDefaultBrush"] = B(p.Accent);
        r["AccentFillColorSecondaryBrush"] = B("#E6" + p.Accent[1..]);
        r["AccentFillColorTertiaryBrush"] = B("#CC" + p.Accent[1..]);
        r["TextOnAccentFillColorPrimaryBrush"] = B(p.OnAccent);
        r["TextOnAccentFillColorSecondaryBrush"] = B("#CC" + p.OnAccent[1..]);
        // Le texte posé sur l'accent est celui du thème (MD3 « on primary ») : foncé sur l'accent clair du thème sombre, blanc sur l'accent foncé du thème clair
        foreach (var key in new[] { "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed" })
            r[key] = B(p.OnAccent);
        r["DeckOnAccent"] = B(p.OnAccent);
        r["DeckAccentContainer"] = B(p.AccentContainer);
        r["DeckOnAccentContainer"] = B(p.OnAccentContainer);
        r["DeckSecondaryContainer"] = B(p.SecondaryContainer);
        r["DeckOnSecondaryContainer"] = B(p.OnSecondaryContainer);
        r["DeckWindow"] = B(p.Window);
        r["DeckBar"] = B(p.Bar);
        r["DeckTopBar"] = B(p.TopBar);
        r["DeckPanel"] = B(p.Panel);
        r["DeckCard"] = B(Dark ? p.Panel : p.Input);   // cartes des paramètres : posées sur le fond, claires en thème clair (fond du système en contraste élevé)
        r["DeckSurface"] = B(p.Surface);
        r["DeckSurfaceHi"] = B(p.SurfaceHi);
        r["DeckLine"] = B(p.Line);
        r["DeckEdge"] = Edge;
        r["DeckGrip"] = B(p.Grip);
        r["DeckDim"] = B(p.Dim);
        r["DeckText"] = B(p.Text);
        r["DeckTextSoft"] = B(p.TextSoft);
        r["DeckPlaceholder"] = B(p.Placeholder);
        r["DeckAccent"] = B(p.Accent);
        r["DeckAccentText"] = B(p.AccentText);
        r["DeckDanger"] = B(p.Danger);
        r["DeckBadge"] = B(p.Badge);
        r["InfoBadgeCriticalSeverityBackgroundBrush"] = B(p.Badge);   // l'InfoBadge de WPF-UI (onglets) : rouge franc, chiffre blanc, dans les deux thèmes
        r["InfoBadgeValueForeground"] = B(p.OnBadge);
        r["DeckOnBadge"] = B(p.OnBadge);
        r["DeckScrim"] = B(p.Scrim);
        r["DeckInput"] = B(p.Input);
        r["DeckFocus"] = B(p.Focus);
        r["DeckSuccess"] = B(p.Success);
        r["DeckSuccessContainer"] = B(p.SuccessContainer);
        r["DeckHover"] = B(p.Hover);
        r["DeckPressed"] = B(p.Pressed);
        r["DeckStatusBg"] = B(p.StatusBg);
        r["DeckStatusLine"] = B(p.StatusLine);
        r["DeckStatusText"] = B(p.StatusText);
        r["DeckAccentSoft"] = B((Dark ? "#33" : "#22") + p.Accent[1..]);
        r["DeckDock"] = B(p.Surface);
        var menu = CurrentMenu;
        r["DeckMenu"] = B(menu.Background);
        r["DeckMenuHover"] = B(menu.Hover);
        r["DeckMenuText"] = B(menu.Text);
        r["DeckMenuDim"] = B(menu.Dim);
        r["DeckMenuLine"] = B(menu.Line);
        r["DeckMenuMark"] = B(menu.Mark);
        r["DeckMenuDanger"] = B(menu.Danger);
        r["DeckBackdrop"] = B(p.Window);   // fond uni : la couleur vient des touches

        // Repères posés sur la face des touches (voiles d'état, badges, liseré, reflet) : mêmes valeurs dans les deux thèmes,
        // car ils s'affichent sur la couleur de la touche ou sur un voile sombre, jamais directement sur le fond de l'application
        r["DeckTileRunningVeil"] = B(OnTile.RunningVeil);
        r["DeckTileDoneVeil"] = B(OnTile.DoneVeil);
        r["DeckTileErrorVeil"] = B(OnTile.ErrorVeil);
        r["DeckTileSuccessMark"] = B(OnTile.SuccessMark);
        r["DeckTileErrorLine"] = B(OnTile.ErrorLine);
        r["DeckTileWarningMark"] = B(OnTile.WarningMark);
        r["DeckTileBadge"] = B(OnTile.Badge);
        r["DeckTileNotify"] = B(OnTile.Notify);
        r["DeckTileTrack"] = B(OnTile.Track);
        r["DeckTileLine"] = B(OnTile.Line);
        r["DeckImageScrim"] = Vertical("#00000000", OnTile.ImageScrim, 1);
        // Pastille « Simulation » de la barre du haut, éditeur (case de dépôt) et nuancier
        r["DeckSimulation"] = B(SimulationColor(Dark));
        r["DeckWarning"] = B(SimulationColor(Dark));   // widgets de données : valeur « à surveiller »
        r["DeckDropFill"] = B("#2600FF99");
        r["DeckSwatchRing"] = B("#80808080");
    }

    /// <summary>Couleurs des repères posés sur les touches (voir <see cref="PublishResources"/>).</summary>
    public static class OnTile
    {
        /// <summary>Fond de la pastille « en cours » (anneau de progression).</summary>
        public const string RunningVeil = "#B3000000";
        /// <summary>Voile de la touche après une action réussie.</summary>
        public const string DoneVeil = "#99000000";
        /// <summary>Voile de la touche après un échec.</summary>
        public const string ErrorVeil = "#FA0B0D12";
        /// <summary>Coche de réussite.</summary>
        public const string SuccessMark = "#FF5CD6A0";
        /// <summary>Contour de la touche en échec.</summary>
        public const string ErrorLine = "#FFFF8A97";
        /// <summary>Icône d'alerte (échec, mode simulation).</summary>
        public const string WarningMark = "#FFFCD34D";
        /// <summary>Badge rouge de notifications, texte blanc (contraste 5,2 : 1).</summary>
        public const string Notify = "#FFD92D20";
        /// <summary>Fond des badges (dossier, nombre d'étapes).</summary>
        public const string Badge = "#66000000";
        /// <summary>Rail de la barre de progression du minuteur.</summary>
        public const string Track = "#33FFFFFF";
        /// <summary>Liseré par défaut d'une touche (remplacé par la couleur du bouton).</summary>
        public const string Line = "#33FFFFFF";
        /// <summary>Bas du dégradé qui rend le titre lisible sur une image.</summary>
        public const string ImageScrim = "#C0000000";
    }

    /// <summary>Couleur de la pastille « Simulation » : posée sur la barre du haut (pas sur une touche), donc ambre clair en sombre et brun foncé en clair pour rester lisible.</summary>
    public static string SimulationColor(bool dark) => dark ? OnTile.WarningMark : "#FF92400E";

    /// <summary>Dégradé vertical figé : <paramref name="top"/> en haut, <paramref name="bottom"/> à la hauteur relative <paramref name="end"/>.</summary>
    static LinearGradientBrush Vertical(string top, string bottom, double end)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(0, 1),
            GradientStops =
            {
                new GradientStop((Color)ColorConverter.ConvertFromString(top), 0),
                new GradientStop((Color)ColorConverter.ConvertFromString(bottom), end),
            },
        };
        brush.Freeze();
        return brush;
    }

    /// <summary>Menu du thème appliqué ; avec un fond, une surface ou un texte choisis par l'utilisateur, le menu reprend ses couleurs.</summary>
    public static MenuColors CurrentMenu => MenuOf(Current, _overrides);

    internal static MenuColors MenuOf(Palette p, IReadOnlyDictionary<string, string>? overrides) =>
        p.Menu is { } menu && !(overrides?.Keys.Any(k => k.ToLowerInvariant() is "background" or "surface" or "text") ?? false) ? menu
            : new(p.Panel, p.SurfaceHi, p.Text, p.Dim, p.Line, p.AccentText, p.Danger);

    // ---------- touches ----------

    /// <summary>Mélange linéaire de deux couleurs opaques (part de b : 0 à 1), en hexadécimal #RRGGBB.</summary>
    public static string Mix(string a, string b, double amount)
    {
        var x = (Color)ColorConverter.ConvertFromString(a);
        var y = (Color)ColorConverter.ConvertFromString(b);
        byte M(byte p, byte q) => (byte)Math.Round(p + (q - p) * amount);
        return $"#{M(x.R, y.R):X2}{M(x.G, y.G):X2}{M(x.B, y.B):X2}";
    }

    /// <summary>
    /// Corps d'une touche dans le thème courant (ADR 0055) : la couleur exacte du bouton, en aplat. Avec <paramref name="calm"/>, une surface à peine teintée :
    /// widgets, icônes d'application, touche sans action et commande inactive. En contraste élevé, la surface du système.
    /// </summary>
    public static string TileFillColor(string hex, bool calm = false)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex.Trim());
        var opaque = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        if (HighContrast) return Current.Surface;
        if (!calm) return opaque;
        double chroma = (Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B))) / 255.0;
        return Mix(TileBase, opaque, (Dark ? TintDark : TintLight) * Math.Clamp(chroma / 0.4, 0.2, 1));
    }

    /// <summary>Encre posée sur la couleur d'une touche : blanche si elle y est lisible (4,5 : 1), sinon la plus contrastée du blanc et du brun presque noir.</summary>
    public static string InkOn(string background)
    {
        double white = Contrast("#FFFFFF", background);
        return white >= 4.5 || white >= Contrast(DarkInk, background) ? "#FFFFFF" : DarkInk;
    }

    const string DarkInk = "#1A1814";

    static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, bool), Brush> Fills = new();

    /// <summary>Pinceau du corps d'une touche (voir <see cref="TileFillColor"/>), gardé par couleur.</summary>
    public static Brush TileFill(string hex, bool calm = false) => Fills.GetOrAdd((hex.Trim().ToUpperInvariant(), calm), key =>
    {
        return B(TileFillColor(key.Item1, key.Item2));
    });

    /// <summary>
    /// Liseré des touches et des panneaux : à peine visible, le ton suffit à séparer les surfaces. En contraste élevé, où toutes les surfaces ont la même
    /// couleur, c'est un trait franc.
    /// </summary>
    public static Brush Edge => HighContrast ? B(Current.Line) : B((Dark ? "#0D" : "#14") + Current.Text[1..]);

    static bool SystemUsesDark()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not int v || v == 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            Log.Warn("Thème de Windows illisible, thème sombre utilisé : " + ex.Message);
            return true;
        }
    }

    static readonly BrushConverter Converter = new();

    /// <summary>Brush figé à partir d'un hexadécimal (#RGB, #RRGGBB ou #AARRGGBB).</summary>
    public static Brush B(string hex)
    {
        var b = (Brush)Converter.ConvertFromString(hex)!;
        if (b.CanFreeze) b.Freeze();
        return b;
    }

    /// <summary>Brush figé pour une couleur saisie ; false si elle est vide ou mal formée (validation, sans exception).</summary>
    public static bool TryBrush(string? hex, out Brush brush)
    {
        brush = Brushes.Transparent;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        try { brush = B(hex.Trim()); return true; }
        catch (Exception ex) when (ex is FormatException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            return false;   // validation de saisie : une couleur mal formée n'est pas une erreur à consigner
        }
    }

    // ---------- contraste (WCAG) ----------

    /// <summary>Rapport de contraste WCAG entre deux couleurs opaques (de 1 à 21).</summary>
    public static double Contrast(string fg, string bg)
    {
        double a = Luminance(fg), b = Luminance(bg);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>Luminance relative WCAG d'une couleur (0 : noir, 1 : blanc).</summary>
    public static double Luminance(string hex)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        static double Lin(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }
}
