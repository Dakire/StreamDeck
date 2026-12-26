using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamDak.ViewModels;

namespace StreamDak.Controls;

/// <summary>Dessine la face d'un bouton à partir d'un <see cref="TileFaceData"/>, avec des tailles proportionnelles à la case.</summary>
public partial class TileFace : UserControl
{
    /// <summary>Propriété de dépendance de <see cref="Face"/>.</summary>
    public static readonly DependencyProperty FaceProperty = DependencyProperty.Register(
        nameof(Face), typeof(TileFaceData), typeof(TileFace), new PropertyMetadata(null, (d, _) => ((TileFace)d).Render()));

    /// <summary>Propriété de dépendance de <see cref="CornerRadius"/>.</summary>
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(CornerRadius), typeof(TileFace), new PropertyMetadata(new CornerRadius(12), (d, _) => ((TileFace)d).Render()));

    /// <summary>Contenu à dessiner ; null ou vide : rien n'est affiché.</summary>
    public TileFaceData? Face { get => (TileFaceData?)GetValue(FaceProperty); set => SetValue(FaceProperty, value); }
    /// <summary>Rayon des coins (celui de la touche), repris par l'image et le dégradé du titre.</summary>
    public CornerRadius CornerRadius { get => (CornerRadius)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }


    /// <summary>Ombre du titre posé sur une image : partagée et figée plutôt que recréée à chaque dessin de la face.</summary>
    static readonly System.Windows.Media.Effects.Effect TitleShadow = FreezeEffect(new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.9 });

    static System.Windows.Media.Effects.Effect FreezeEffect(System.Windows.Media.Effects.Effect e) { e.Freeze(); return e; }

    /// <summary>Redessine la face à chaque changement de taille : toutes les dimensions sont proportionnelles à la case.</summary>
    public TileFace()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Render();
    }

    void Render()
    {
        // Pas encore mesuré : SizeChanged suit toujours la première mise en page et redessine à la bonne taille (évite un dessin à 100 × 100 inutile)
        if (ActualWidth <= 0 && ActualHeight <= 0 && !IsMeasureValid && Face is { IsBlank: false }) return;
        var f = Face;
        if (f == null || f.IsBlank)
        {
            ImageLayer.Visibility = Scrim.Visibility = FaceContent.Visibility = FolderBadge.Visibility =
                StepBadge.Visibility = NotifyBadge.Visibility = StateLed.Visibility = ActiveRing.Visibility = ProgressTrack.Visibility = Visibility.Collapsed;
            return;
        }
        FaceContent.Visibility = Visibility.Visible;
        double w = ActualWidth > 0 ? ActualWidth : 100, h = ActualHeight > 0 ? ActualHeight : 100;
        double s = Math.Min(w, h);
        double pad = Math.Max(4, s * 0.07);

        ImageLayer.CornerRadius = CornerRadius;
        ImageLayer.Background = f.ImageBrush;
        ImageLayer.Visibility = f.HasImage ? Visibility.Visible : Visibility.Collapsed;
        FaceContent.Opacity = f.IsDisabled ? 0.45 : f.Unavailable ? 0.7 : 1;

        bool hasTitle = f.HasTitle;
        // Avec une image, le titre est toujours superposé (en bas par défaut) et l'icône disparaît
        string mode = f.TitleMode;
        if (f.HasImage && mode == "stack") mode = "bottom";
        bool display = f.Kind == TileKind.Display;
        bool iconImage = f.HasIconImage;
        bool stack = mode == "stack" && !display && !iconImage;
        bool overlay = !stack && !display && !iconImage;

        Scrim.Visibility = f.HasImage && hasTitle && mode == "bottom" ? Visibility.Visible : Visibility.Collapsed;
        Scrim.CornerRadius = new CornerRadius(0, 0, CornerRadius.BottomRight, CornerRadius.BottomLeft);
        Scrim.Height = h * 0.5;

        double titleSize = Math.Clamp(s * 0.095, 10, 40);
        StackLayer.Visibility = stack ? Visibility.Visible : Visibility.Collapsed;
        DisplayLayer.Visibility = display ? Visibility.Visible : Visibility.Collapsed;
        OverlayLayer.Visibility = overlay ? Visibility.Visible : Visibility.Collapsed;
        IconLayer.Visibility = iconImage ? Visibility.Visible : Visibility.Collapsed;
        if (!iconImage) IconImage.Source = null;

        if (iconImage) RenderIconImage(f, s, w, h, pad, titleSize, hasTitle, f.TitleMode);
        if (stack) RenderStack(f, s, w, h, titleSize, hasTitle);
        if (display) RenderDisplay(f, s, w, pad, titleSize);
        if (overlay) RenderOverlay(f, s, w, h, pad, titleSize, hasTitle, mode);

        // Badges : discrets, dans les coins, de même taille
        double badge = Math.Clamp(s * 0.17, 14, 30);
        var badgeRadius = new CornerRadius(badge / 2);
        FolderBadge.Visibility = f.IsFolder ? Visibility.Visible : Visibility.Collapsed;
        FolderBadge.Width = FolderBadge.Height = badge;
        FolderBadge.CornerRadius = badgeRadius;
        FolderBadge.Margin = new Thickness(0, pad, pad, 0);
        if (f.TitleMode == "top" && hasTitle) { FolderBadge.VerticalAlignment = VerticalAlignment.Bottom; FolderBadge.Margin = new Thickness(0, 0, pad, pad); }
        else FolderBadge.VerticalAlignment = VerticalAlignment.Top;
        FolderGlyph.FontSize = badge * 0.7;

        // Badge de notifications : rond rouge au coin haut droit, plus large pour « 99+ » ; le badge d'étapes lui laisse la place
        bool notify = f.Badge != null;
        NotifyBadge.Visibility = notify ? Visibility.Visible : Visibility.Collapsed;
        double notifyHeight = Math.Max(badge * 1.15, 18);
        NotifyBadge.Height = notifyHeight;
        NotifyBadge.MinWidth = notifyHeight;
        NotifyBadge.CornerRadius = new CornerRadius(notifyHeight / 2);
        NotifyBadge.Padding = new Thickness(notifyHeight * 0.25, 0, notifyHeight * 0.25, 0);
        NotifyBadge.Margin = new Thickness(0, pad * 0.6, pad * 0.6, 0);
        NotifyText.FontSize = notifyHeight * 0.55;
        NotifyText.Text = f.Badge ?? "";
        NotifyText.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, notify ? f.Badge + Loc.T(" notifications") : string.Empty);

        StepBadge.Visibility = f.Steps > 1 ? Visibility.Visible : Visibility.Collapsed;
        StepBadge.Height = badge;
        StepBadge.CornerRadius = badgeRadius;
        StepBadge.Padding = new Thickness(badge * 0.3, 0, badge * 0.35, 0);
        bool low = hasTitle && f.TitleMode == "top";   // titre en haut : le badge d'étapes passe en bas pour ne pas le couvrir
        StepBadge.VerticalAlignment = low ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        StepBadge.Margin = low ? new Thickness(0, 0, pad, pad) : new Thickness(0, pad, notify ? pad * 1.6 + notifyHeight * (f.Badge!.Length > 2 ? 1.6 : 1.0) : pad, 0);
        StepGlyph.FontSize = badge * 0.6;
        StepText.FontSize = badge * 0.55;
        StepText.Text = f.Steps.ToString(CultureInfo.CurrentCulture);

        // Voyant d'état, au coin haut droit, à gauche des autres badges : plein quand la commande est active, simple anneau quand elle ne l'est pas.
        // La touche active porte en plus un anneau et sa couleur pleine ; l'inactive est sombre (TileFaceData.From).
        StateLed.Visibility = f.State == null && !f.Unavailable ? Visibility.Collapsed : Visibility.Visible;
        StateLed.StrokeDashArray = f.Unavailable ? new DoubleCollection { 1.5, 1.5 } : null;   // pointillés : l'état ne tient pas qu'à la couleur
        bool active = f.State == true && !f.Unavailable;
        ActiveRing.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        if (StateLed.Visibility == Visibility.Visible)
        {
            double led = Math.Max(10, badge * 0.6), right = pad + (active ? 4 : 0);
            if (notify) right += notifyHeight * (f.Badge!.Length > 2 ? 1.9 : 1.2);
            if (f.Steps > 1 && !low) right += badge * 1.7;
            if (f.IsFolder && !low) right += badge * 1.2;
            StateLed.Width = StateLed.Height = led;
            StateLed.Margin = new Thickness(0, pad + (active ? 4 : 0), right, 0);
            StateLed.Stroke = f.Unavailable ? TryFindResource("DeckDanger") as Brush ?? Brushes.IndianRed : f.LabelBrush;
            StateLed.Fill = active ? f.LabelBrush : Brushes.Transparent;
            ActiveRing.BorderBrush = f.LabelBrush;
            ActiveRing.CornerRadius = new CornerRadius(Math.Max(0, CornerRadius.TopLeft - 4));
        }

        // Barre de progression du minuteur, posée au bas de la touche
        ProgressTrack.Visibility = f.Progress != null ? Visibility.Visible : Visibility.Collapsed;
        if (f.Progress is { } p)
        {
            double barH = Math.Max(3, s * 0.03);
            ProgressTrack.Height = barH;
            ProgressTrack.CornerRadius = ProgressFill.CornerRadius = new CornerRadius(barH / 2);
            ProgressTrack.Margin = new Thickness(pad * 1.4, 0, pad * 1.4, pad);
            ProgressFill.Width = Math.Max(0, (w - pad * 2.8) * (1 - p));   // la barre se vide avec le temps restant
            ProgressFill.Background = f.LabelBrush;
        }
    }

    void RenderStack(TileFaceData f, double s, double w, double h, double titleSize, bool hasTitle)
    {
        bool showIcon = f.HasVisual;
        double inset = Math.Max(8, s * 0.1);
        double icon = s * (hasTitle ? 0.34 : 0.46);
        titleSize *= 1.12;
        // Sans titre, l'icône est seule : au milieu et plus grande
        Glyph.HorizontalAlignment = hasTitle ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        Glyph.VerticalAlignment = hasTitle ? VerticalAlignment.Top : VerticalAlignment.Center;
        Glyph.Margin = hasTitle ? new Thickness(inset - icon * 0.08, inset * 0.9, 0, 0) : new Thickness(0);   // l'icône Fluent a 8 % de vide autour du trait
        Glyph.Visibility = showIcon ? Visibility.Visible : Visibility.Collapsed;

        StackSymbol.Symbol = f.Symbol;
        StackSymbol.Foreground = f.Foreground;
        StackSymbol.FontSize = icon;
        StackSymbol.Visibility = f.HasSymbol ? Visibility.Visible : Visibility.Collapsed;
        StackIconText.Text = f.Icon;
        StackIconText.Foreground = f.Foreground;
        double text = f.Icon.Length <= 2 ? icon * 0.86 : icon * 1.9 / Math.Max(2, f.Icon.Length);
        StackIconText.FontSize = Math.Max(8, text);
        StackIconText.Visibility = f.HasIconText ? Visibility.Visible : Visibility.Collapsed;

        StackTitle.Text = f.Label;
        StackTitle.Foreground = f.LabelBrush;
        StackTitle.FontSize = titleSize;
        // Une ou deux lignes entières, jamais sur l'icône ; interligne fixé : une hauteur approchée cacherait la seconde ligne en laissant son vide
        double line = titleSize * 1.25;
        StackTitle.LineHeight = line;
        StackTitle.MaxHeight = line * Math.Clamp(Math.Floor((h - inset * 1.8 - (showIcon ? icon * 1.05 : 0)) / line), 1, 2) + 1;
        StackTitle.MaxWidth = Math.Max(10, w - inset * 2);
        StackTitle.Margin = new Thickness(inset, 0, inset, inset * 0.8);
        StackTitle.Visibility = hasTitle ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Image en icône : zone carrée bornée (<see cref="IconLayout.Zones"/>) au-dessus ou au-dessous du titre mesuré, jamais derrière lui ; image décodée à la taille
    /// d'affichage en pixels physiques (échelle de l'écran comprise), réduite avec lissage ou, si elle est trop petite, montrée à sa taille ou à un multiple entier.
    /// </summary>
    void RenderIconImage(TileFaceData f, double s, double w, double h, double pad, double titleSize, bool hasTitle, string mode)
    {
        double usefulW = Math.Max(1, w - 2 * pad);
        IconTitle.Text = f.Label;
        IconTitle.Foreground = f.LabelBrush;
        IconTitle.FontSize = titleSize;
        IconTitle.Visibility = hasTitle ? Visibility.Visible : Visibility.Collapsed;
        double titleHeight = 0;
        if (hasTitle)
        {
            IconTitle.Width = usefulW;
            IconTitle.MaxHeight = titleSize * 2.7;    // deux lignes au plus
            IconTitle.Measure(new Size(usefulW, IconTitle.MaxHeight));
            titleHeight = IconTitle.DesiredSize.Height;
        }
        var place = !hasTitle ? TitlePlace.None : mode == "top" ? TitlePlace.Above : TitlePlace.Below;
        var (zone, title) = IconLayout.Zones(w, h, pad, titleHeight, s * 0.06, place);
        IconTitle.Margin = new Thickness(title.X, title.Y, 0, 0);

        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (zone.Width <= 0 || IconStore.LoadForDisplay(f.IconImage, (int)Math.Ceiling(zone.Width * dpi)) is not BitmapSource image)
        {
            IconImage.Source = null;
            return;
        }
        var (iw, ih, pixelated) = IconLayout.ImageSize(image.PixelWidth, image.PixelHeight, zone.Width, dpi);
        IconImage.Source = image;
        IconImage.Width = iw;
        IconImage.Height = ih;
        IconImage.Margin = new Thickness(zone.X + (zone.Width - iw) / 2, zone.Y + (zone.Height - ih) / 2, 0, 0);
        RenderOptions.SetBitmapScalingMode(IconImage, pixelated ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
    }

    void RenderDisplay(TileFaceData f, double s, double w, double pad, double titleSize)
    {
        DisplaySymbol.Symbol = f.Symbol;
        DisplaySymbol.Foreground = f.LabelBrush;
        DisplaySymbol.FontSize = s * 0.14;
        DisplaySymbol.Visibility = f.HasSymbol ? Visibility.Visible : Visibility.Collapsed;
        DisplaySymbol.Margin = new Thickness(0, 0, 0, s * 0.03);

        // La valeur occupe la largeur disponible : « 18:37 » en très grand, une date longue plus petite
        double avail = w - 2 * pad;
        double fit = avail / Math.Max(3, f.Label.Length * 0.58);
        DisplayValue.Text = f.Label;
        DisplayValue.Foreground = f.LabelBrush;
        DisplayValue.FontSize = Math.Clamp(Math.Min(s * 0.28, fit), 10, 140);
        DisplayValue.MaxWidth = Math.Max(10, avail);

        DisplayCaption.Text = f.Caption;
        DisplayCaption.Foreground = f.LabelBrush;
        DisplayCaption.FontSize = titleSize * 0.9;
        DisplayCaption.MaxWidth = Math.Max(10, avail);
        DisplayCaption.Visibility = f.Caption.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void RenderOverlay(TileFaceData f, double s, double w, double h, double pad, double titleSize, bool hasTitle, string mode)
    {
        bool showIcon = !f.HasImage && f.HasVisual;
        double icon = s * 0.42;
        OverlaySymbol.Symbol = f.Symbol;
        OverlaySymbol.Foreground = f.Foreground == Brushes.White ? f.LabelBrush : f.Foreground;
        OverlaySymbol.FontSize = icon;
        OverlaySymbol.Visibility = showIcon && f.HasSymbol ? Visibility.Visible : Visibility.Collapsed;
        OverlayIconText.Text = f.Icon;
        OverlayIconText.Foreground = OverlaySymbol.Foreground;
        OverlayIconText.FontSize = icon;
        OverlayIconText.Visibility = showIcon && f.HasIconText ? Visibility.Visible : Visibility.Collapsed;

        OverlayTitle.Text = f.Label;
        OverlayTitle.Foreground = f.LabelBrush;
        OverlayTitle.FontSize = titleSize;
        OverlayTitle.Visibility = hasTitle ? Visibility.Visible : Visibility.Collapsed;
        OverlayTitle.Margin = new Thickness(pad);
        OverlayTitle.MaxWidth = Math.Max(10, w - 2 * pad);
        OverlayTitle.MaxHeight = Math.Max(10, h - 2 * pad);
        OverlayTitle.VerticalAlignment = mode switch { "top" => VerticalAlignment.Top, "middle" => VerticalAlignment.Center, _ => VerticalAlignment.Bottom };
        OverlayTitle.Effect = f.HasImage && hasTitle ? TitleShadow : null;

        // Titre en haut ou en bas : l'icône se tient dans la place qui reste (un titre sur deux lignes ne passe jamais sur elle). Au milieu, la superposition est voulue.
        OverlaySymbol.VerticalAlignment = OverlayIconText.VerticalAlignment = VerticalAlignment.Center;
        OverlaySymbol.Margin = OverlayIconText.Margin = new Thickness(0);
        if (showIcon && hasTitle && mode is "top" or "bottom")
        {
            OverlayTitle.Measure(new Size(OverlayTitle.MaxWidth, OverlayTitle.MaxHeight));
            double titleHeight = OverlayTitle.DesiredSize.Height;   // marges comprises
            double free = Math.Max(0, h - titleHeight - pad);
            double size = Math.Min(icon, free * 0.8);
            OverlaySymbol.FontSize = OverlayIconText.FontSize = Math.Max(1, size);
            var room = mode == "top" ? new Thickness(0, titleHeight, 0, pad) : new Thickness(0, pad, 0, titleHeight);
            OverlaySymbol.Margin = OverlayIconText.Margin = room;
        }
    }
}
