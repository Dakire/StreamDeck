using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace StreamDak.ViewModels;

/// <summary>
/// Boîte de dialogue affichée dans la fenêtre du deck (saisie d'un nom, confirmation, information), à la place d'une fenêtre modale :
/// une fenêtre séparée pouvait s'ouvrir derrière le deck ou sur un autre écran et laisser le deck inerte.
/// </summary>
public sealed partial class DeckDialogViewModel : ObservableObject
{
    readonly TaskCompletionSource<string?> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly bool _allowEmpty;

    /// <summary>Titre de la boîte.</summary>
    public string Title { get; }
    /// <summary>Message explicatif.</summary>
    public string Message { get; }
    /// <summary>Libellé du bouton de validation.</summary>
    public string ConfirmText { get; }
    /// <summary>true : un champ de saisie est affiché.</summary>
    public bool ShowInput { get; }
    /// <summary>true : le bouton « Annuler » est affiché (faux pour une simple information).</summary>
    public bool ShowCancel { get; }
    /// <summary>true : bouton de validation rouge (action destructrice).</summary>
    public bool IsDanger { get; }

    /// <summary>true : un champ de mot de passe masqué suit le champ de saisie (identifiants d'une page web, AUDIT-3 7.3).</summary>
    public bool ShowPassword { get; private init; }
    /// <summary>Libellé du champ de saisie (« Identifiant » pour des identifiants).</summary>
    public string InputLabel { get; private init; } = Loc.T("Valeur");

    /// <summary>Mot de passe saisi : remis à la page qui le demande, jamais enregistré ni journalisé.</summary>
    [ObservableProperty] string password = "";

    /// <summary>Texte saisi.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanConfirm), nameof(ErrorText), nameof(HasError))] string text;

    /// <summary>Résultat : le texte validé (chaîne vide pour une confirmation), null si la boîte est annulée.</summary>
    public Task<string?> Result => _done.Task;

    DeckDialogViewModel(string title, string message, string confirmText, bool showInput, bool showCancel, bool danger, string initial, bool allowEmpty)
    {
        Title = title; Message = message; ConfirmText = confirmText; ShowInput = showInput; ShowCancel = showCancel; IsDanger = danger;
        text = initial;
        _allowEmpty = allowEmpty;
    }

    /// <summary>Boîte de saisie d'un texte.</summary>
    public static DeckDialogViewModel Input(string title, string message, string initial, string confirmText, bool allowEmpty) =>
        new(title, message, confirmText, true, true, false, initial, allowEmpty);

    /// <summary>Boîte de confirmation.</summary>
    public static DeckDialogViewModel Confirmation(string title, string message, string confirmText, bool danger) =>
        new(title, message, confirmText, false, true, danger, "", true);

    /// <summary>Identifiant et mot de passe demandés par un site (authentification HTTP) : le résultat est l'identifiant, le mot de passe est dans <see cref="Password"/>.</summary>
    public static DeckDialogViewModel Credentials(string title, string message) =>
        new(title, message, Loc.T("Se connecter"), true, true, false, "", true) { ShowPassword = true, InputLabel = Loc.T("Identifiant") };

    /// <summary>Tuiles de l'aperçu (restauration d'une sauvegarde : sa première page), ou null.</summary>
    public System.Collections.Generic.IReadOnlyList<TileFaceData>? PreviewTiles { get; private init; }
    /// <summary>Colonnes de l'aperçu.</summary>
    public int PreviewColumns { get; private init; } = 1;
    /// <summary>Titre de l'aperçu (profil · page).</summary>
    public string PreviewTitle { get; private init; } = "";
    /// <summary>true si un aperçu est affiché.</summary>
    public bool HasPreview => PreviewTiles is { Count: > 0 };

    /// <summary>Confirmation avec aperçu d'une grille de boutons.</summary>
    public static DeckDialogViewModel Preview(string title, string message, string confirmText, System.Collections.Generic.IReadOnlyList<TileFaceData> tiles, int columns, string previewTitle) =>
        new(title, message, confirmText, false, true, true, "", true) { PreviewTiles = tiles, PreviewColumns = columns, PreviewTitle = previewTitle };

    /// <summary>Boîte d'information à un seul bouton.</summary>
    public static DeckDialogViewModel Information(string title, string message) =>
        new(title, message, Loc.T("Fermer"), false, false, false, "", true);

    /// <summary>true si le bouton de validation est utilisable (un nom ne peut pas être vide).</summary>
    public bool CanConfirm => !ShowInput || _allowEmpty || !string.IsNullOrWhiteSpace(Text);
    /// <summary>Message d'erreur du champ.</summary>
    public string ErrorText => CanConfirm ? "" : Loc.T("Le nom ne peut pas être vide");
    /// <summary>true si <see cref="ErrorText"/> est affiché.</summary>
    public bool HasError => !CanConfirm;

    [RelayCommand(CanExecute = nameof(CanConfirm))] void Confirm() => _done.TrySetResult(ShowInput ? Text.Trim() : "");

    [RelayCommand] void Cancel() => _done.TrySetResult(ShowCancel ? null : "");

    partial void OnTextChanged(string value) => ConfirmCommand.NotifyCanExecuteChanged();

    /// <summary>Ferme la boîte sans réponse (une autre la remplace, ou le mode édition se termine).</summary>
    internal void Abandon() => _done.TrySetResult(null);
}
