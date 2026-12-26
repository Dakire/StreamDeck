using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace StreamDak.ViewModels;

/// <summary>Retour visuel d'un bouton du deck : en cours (après un court délai), réussi ou en erreur, puis retour au repos.</summary>
public enum TileRunState
{
    /// <summary>Au repos.</summary>
    Idle,
    /// <summary>Exécution qui dure plus de <see cref="MainViewModel.RunningDelay"/> : anneau de progression.</summary>
    Running,
    /// <summary>Réussite : coche pendant un instant.</summary>
    Success,
    /// <summary>Échec : alerte, le message est dans la barre d'état.</summary>
    Error,
    /// <summary>Macro arrêtée par un second appui : signe d'arrêt pendant un instant.</summary>
    Stopped,
}

/// <summary>Case du deck qui a son propre menu (clic droit, appui long) : bouton, case vide ou emplacement « + ».</summary>
public interface IEditableTile
{
    /// <summary>Ouvre le menu de cette case (créer, modifier, dupliquer…) ; null pour une case sans menu (flèche « retour »).</summary>
    ICommand? Edit { get; }
}

/// <summary>
/// Place d'une case dans la grille affichée : numéro de case (ligne par ligne, 0 = en haut à gauche) et emprise en cases. Un widget
/// peut en occuper plusieurs ; les cases qu'il recouvre n'ont alors pas de tuile. Lue par <c>TileGridPanel</c>.
/// </summary>
public abstract class PlacedTile : ObservableObject
{
    /// <summary>false si les animations sont coupées (réglage StreamDak ou Windows) : les gabarits n'animent alors ni le glissement ni le dépôt.</summary>
    public bool Animate => Motion.Enabled;

    /// <summary>Numéro de la case d'ancrage dans la page affichée.</summary>
    public int Cell { get; set; }
    /// <summary>Largeur en cases.</summary>
    public int ColSpan { get; set; } = 1;
    /// <summary>Hauteur en cases.</summary>
    public int RowSpan { get; set; } = 1;
}

/// <summary>Bouton de la grille du deck. La face et l'état changent sans reconstruire la grille.</summary>
public sealed partial class DeckTileViewModel : PlacedTile, IEditableTile
{
    [ObservableProperty] TileFaceData _face = TileFaceData.Empty;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsRunning), nameof(IsSuccess), nameof(IsError), nameof(IsStopped))] TileRunState _runState;
    /// <summary>true quand un appui arrête la macro en cours : un carré « arrêt » s'affiche dans l'anneau.</summary>
    [ObservableProperty] bool _canStop;
    [ObservableProperty] string _accessibleName = "";
    /// <summary>true pour la touche sélectionnée dans le mode édition du deck (liseré d'accent).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanResize))] bool _isSelected;
    /// <summary>true pour la touche qu'on est en train de glisser (atténuée).</summary>
    [ObservableProperty] bool _isDragSource;
    /// <summary>true pour la case sous le pointeur pendant un glissement (surbrillance).</summary>
    [ObservableProperty] bool _isDropTarget;
    /// <summary>true pendant l'appui long hors édition : la touche est soulevée (échelle et ombre) avant que le glissement ne commence.</summary>
    [ObservableProperty] bool _isLifted;
    /// <summary>Écartement horizontal (DIP) quand un glissé voisin vise une case proche : la touche s'en écarte (animé par la vue).</summary>
    [ObservableProperty] double _spreadX;
    /// <summary>Écartement vertical (DIP).</summary>
    [ObservableProperty] double _spreadY;

    /// <summary>Bouton de la configuration représenté (null pour la case « retour »). Change quand la tuile est réutilisée pour une autre case (<see cref="Rebind"/>).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanResize))] DeckButton? _button;
    /// <summary>true pour un widget sélectionné en mode édition : sa poignée de coin permet de le redimensionner en glissant sur la grille.</summary>
    public bool CanResize => IsSelected && IsEdit && Button?.Widget != null;
    /// <summary>Titre enregistré (nom stable de la tuile ; l'affichage est dans <see cref="Face"/>).</summary>
    [ObservableProperty] string _label = "";
    /// <summary>true en mode « Modifier au toucher » : toucher ouvre l'éditeur au lieu d'exécuter.</summary>
    public bool IsEdit { get; init; }
    /// <summary>Exécute le bouton, ouvre le dossier ou l'éditeur selon le mode.</summary>
    public required ICommand Click { get; init; }
    /// <inheritdoc/>
    public ICommand? Edit { get; init; }

    /// <summary>true pendant une exécution longue.</summary>
    public bool IsRunning => RunState == TileRunState.Running;

    /// <summary>true du début à la fin d'une exécution du bouton (garde contre un second déclenchement).</summary>
    internal bool InFlight { get; set; }
    /// <summary>Instant (ms) de la dernière exécution lancée, pour ignorer un rebond.</summary>
    internal long LastRunTick { get; set; } = long.MinValue / 2;
    /// <summary>true juste après une réussite.</summary>
    public bool IsSuccess => RunState == TileRunState.Success;
    /// <summary>true juste après un échec.</summary>
    public bool IsError => RunState == TileRunState.Error;
    /// <summary>true juste après l'arrêt d'une macro par un second appui.</summary>
    public bool IsStopped => RunState == TileRunState.Stopped;

    /// <summary>
    /// true si la tuile peut représenter un autre bouton sans être recréée : au repos, ni soulevée, ni glissée, ni en cours d'exécution
    /// (le retour d'une exécution ne doit jamais s'afficher sur le bouton d'une autre page).
    /// </summary>
    internal bool CanRebind => !InFlight && RunState == TileRunState.Idle && !IsLifted && !IsDragSource && !IsDropTarget && SpreadX == 0 && SpreadY == 0;

    /// <summary>
    /// Réutilise la tuile pour un autre bouton (changement de page, de sous-page ou de dossier) : seul le contenu change, le conteneur et la face
    /// restent en place. Les commandes retrouvent leur case au moment de l'appui, elles n'ont rien à changer. La face est recalculée par l'appelant.
    /// </summary>
    internal void Rebind(DeckButton button)
    {
        Button = button;
        Label = button.Label;
        IsSelected = false;
        LastRunTick = long.MinValue / 2;
    }
}

/// <summary>Case vide hors édition : réserve la place pour que les voisins gardent leur position. Un clic droit ou un appui long y ouvre le menu de création.</summary>
public sealed partial class SpacerTileViewModel : PlacedTile, IEditableTile
{
    /// <summary>true pendant que son menu est ouvert : la case, sinon invisible, montre son contour.</summary>
    [ObservableProperty] bool _isSelected;
    /// <inheritdoc/>
    public ICommand? Edit { get; init; }
}

/// <summary>Emplacement « + » affiché en mode édition : un toucher le sélectionne, un appui long ouvre le menu de création.</summary>
public sealed partial class AddTileViewModel : PlacedTile, IEditableTile
{
    [ObservableProperty] bool _isSelected;
    /// <summary>true pour la case sous le pointeur pendant un glissement (surbrillance).</summary>
    [ObservableProperty] bool _isDropTarget;
    /// <summary>Sélectionne cette case (le panneau de propriétés propose alors de la remplir).</summary>
    public required ICommand Click { get; init; }
    /// <inheritdoc/>
    public ICommand? Edit { get; init; }
}

/// <summary>
/// Première case d'une page ou d'un dossier encore vide, hors mode édition : invite à ajouter un bouton au toucher (au lieu d'une grille éteinte).
/// Dès qu'un bouton existe, la case redevient une case vide ordinaire.
/// </summary>
public sealed class WelcomeTileViewModel : PlacedTile, IEditableTile
{
    /// <summary>Ouvre le menu de création de cette case.</summary>
    public required ICommand Click { get; init; }
    /// <inheritdoc/>
    public ICommand? Edit => Click;
}

/// <summary>Point de l'indicateur de sous-pages du dock (touchable : va à cette sous-page).</summary>
public sealed class PageDotViewModel
{
    /// <summary>true pour la sous-page affichée.</summary>
    public bool IsActive { get; init; }
    /// <summary>Nom accessible (« Sous-page 2 sur 3 »).</summary>
    public string Text { get; init; } = "";
    /// <summary>Affiche cette sous-page.</summary>
    public required ICommand Command { get; init; }
}

/// <summary>Onglet de page du dock. Seul <see cref="IsActive"/> change en place : naviguer ne recrée pas les onglets.</summary>
public sealed partial class TabViewModel : ObservableObject
{
    /// <summary>Nom de la page (avec « (masquée) » en mode édition).</summary>
    public string Text { get; init; } = "";
    /// <summary>true pour la page affichée.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AutomationName))] bool _isActive;
    /// <summary>Affiche cette page.</summary>
    public required ICommand Command { get; init; }
    /// <summary>Rang de la page dans le profil.</summary>
    public int Index { get; init; }
    /// <summary>Ouvre le menu de la page (clic droit, appui long) en mode édition ; null hors édition.</summary>
    public ICommand? Edit { get; init; }
    /// <summary>Texte du badge rouge de notifications (« 3 », « 99+ ») d'une page web de Gmail, Google Chat, Discord…, ou null.</summary>
    public string? Badge { get; init; }
    /// <summary>true si un badge est affiché.</summary>
    public bool HasBadge => Badge != null;
    /// <summary>Valeur de l'InfoBadge : le nombre (« 3 », « 99+ »), ou null pour un simple point d'activité.</summary>
    public string? BadgeValue => Badge == NotificationBadge.ActivityText ? null : Badge;
    /// <summary>true pour un simple point d'activité (sans nombre) : dessiné comme un disque, pas comme un InfoBadge vide.</summary>
    public bool IsBadgeDot => Badge == NotificationBadge.ActivityText;
    /// <summary>true si un nombre est affiché (InfoBadge).</summary>
    public bool HasCountBadge => Badge != null && !IsBadgeDot;
    /// <summary>Nom accessible du badge seul (« 3 notifications non lues »), ou vide.</summary>
    public string BadgeAutomationName => Badge == null ? "" : NotificationBadge.Describe(Badge);
    /// <summary>Nom accessible de l'onglet.</summary>
    public string AutomationName => (Badge == null ? Loc.F($"Page {Text}") : Loc.F($"Page {Text}, {NotificationBadge.Describe(Badge)}")) + (IsActive ? Loc.T(", page courante") : "");
}

/// <summary>Entrée du menu du deck.</summary>
public sealed class MenuEntryViewModel
{
    /// <summary>Icône de l'entrée.</summary>
    public Wpf.Ui.Controls.SymbolRegular Symbol { get; init; }
    /// <summary>Texte de l'entrée.</summary>
    public string Text { get; init; } = "";
    /// <summary>Texte à droite (état courant, coche), ou null.</summary>
    public string? Trailing { get; init; }
    /// <summary>Nom accessible : le texte, suivi de « , activé » quand la coche est affichée (interrupteur).</summary>
    public string AutomationName => Trailing == "✓" ? Text + Loc.T(", activé") : Text;
    /// <summary>true pour une action destructrice (affichée en rouge).</summary>
    public bool IsDanger { get; init; }
    /// <summary>Action de l'entrée.</summary>
    public required ICommand Command { get; init; }
}

/// <summary>Séparateur du menu du deck.</summary>
public sealed class MenuSeparatorViewModel { }

/// <summary>Titre non cliquable en haut d'un menu de case (« Case vide », nom du bouton, nom de la catégorie).</summary>
public sealed class MenuHeaderViewModel
{
    /// <summary>Texte du titre.</summary>
    public string Text { get; init; } = "";
}
