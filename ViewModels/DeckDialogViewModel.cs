using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui.Controls;

namespace StreamDak.ViewModels;

/// <summary>Choix proposé par une étape de l'accueil : une grande touche avec une coche quand il est retenu.</summary>
public sealed partial class DialogChoiceViewModel : ObservableObject
{
    /// <summary>Choix <paramref name="text"/> ; <paramref name="run"/> reçoit le choix touché.</summary>
    public DialogChoiceViewModel(string text, SymbolRegular symbol, bool selected, Action<DialogChoiceViewModel> run)
    {
        Text = text; Symbol = symbol; _isSelected = selected;
        Command = new RelayCommand(() => run(this));
    }
    /// <summary>Texte affiché.</summary>
    public string Text { get; }
    /// <summary>Icône.</summary>
    public SymbolRegular Symbol { get; }
    /// <summary>true : choix retenu (coche et contour).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AutomationName))] bool _isSelected;
    /// <summary>Nom accessible : le texte, suivi de « , activé » pour le choix retenu.</summary>
    public string AutomationName => IsSelected ? Text + Loc.T(", activé") : Text;
    /// <summary>Retient ce choix.</summary>
    public ICommand Command { get; }
}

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
    /// <summary>Libellé du bouton de validation (« Passer » devient « Suivant » après un choix de l'accueil).</summary>
    [ObservableProperty] string confirmText;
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
        Title = title; Message = message; this.confirmText = confirmText; ShowInput = showInput; ShowCancel = showCancel; IsDanger = danger;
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

    // ---------- étape de l'accueil (ADR 0054) ----------

    /// <summary>Résultat d'une étape quittée par « Retour ».</summary>
    public const string BackResult = "retour";

    /// <summary>Étape de l'accueil : des choix à toucher, « Retour » au besoin, et une croix pour quitter (résultat null).</summary>
    /// <param name="progress">« 2 sur 4 ».</param>
    /// <param name="title">Question.</param>
    /// <param name="message">Phrase courte.</param>
    /// <param name="confirmText">« Passer », « Terminer ».</param>
    /// <param name="showBack">true : une étape précède.</param>
    /// <param name="columns">Colonnes des choix.</param>
    public static DeckDialogViewModel Step(string progress, string title, string message, string confirmText, bool showBack, int columns) =>
        new(title, message, confirmText, false, false, false, "", true) { Progress = progress, ShowBack = showBack, ChoiceColumns = columns };

    /// <summary>« 2 sur 4 », ou vide hors de l'accueil.</summary>
    public string Progress { get; private init; } = "";
    /// <summary>true pour une étape de l'accueil : avancement et croix affichés.</summary>
    public bool IsStep => Progress.Length > 0;
    /// <summary>true : l'étape en remplace une autre, l'animation d'ouverture ne rejoue pas.</summary>
    public bool IsContinued { get; set; }
    /// <summary>true : le bouton « Retour » est affiché.</summary>
    public bool ShowBack { get; private init; }
    /// <summary>Choix de l'étape.</summary>
    public IReadOnlyList<DialogChoiceViewModel> Choices { get; set; } = Array.Empty<DialogChoiceViewModel>();
    /// <summary>Colonnes des choix.</summary>
    public int ChoiceColumns { get; private init; } = 1;
    /// <summary>Précision sur le choix retenu, sous les choix.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDetail))] string detail = "";
    /// <summary>true si une précision est affichée.</summary>
    public bool HasDetail => Detail.Length > 0;
    /// <summary>true tant que rien n'est choisi : « Passer » reste discret, sans la couleur d'accent.</summary>
    [ObservableProperty] bool isPassing;

    /// <summary>Retient ce choix seul (null : aucun).</summary>
    internal void Select(DialogChoiceViewModel? choice) { foreach (var c in Choices) c.IsSelected = c == choice; }

    /// <summary>Ferme l'étape avec ce résultat.</summary>
    internal void Finish(string result) => _done.TrySetResult(result);

    [RelayCommand] void Back() => Finish(BackResult);

    /// <summary>true si le bouton de validation est utilisable (un nom ne peut pas être vide).</summary>
    public bool CanConfirm => !ShowInput || _allowEmpty || !string.IsNullOrWhiteSpace(Text);
    /// <summary>Message d'erreur du champ.</summary>
    public string ErrorText => CanConfirm ? "" : Loc.T("Le nom ne peut pas être vide");
    /// <summary>true si <see cref="ErrorText"/> est affiché.</summary>
    public bool HasError => !CanConfirm;

    [RelayCommand(CanExecute = nameof(CanConfirm))] void Confirm() => _done.TrySetResult(ShowInput ? Text.Trim() : "");

    [RelayCommand] void Cancel() => _done.TrySetResult(ShowCancel || IsStep ? null : "");

    partial void OnTextChanged(string value) => ConfirmCommand.NotifyCanExecuteChanged();

    /// <summary>Ferme la boîte sans réponse (une autre la remplace, ou le mode édition se termine).</summary>
    internal void Abandon() => _done.TrySetResult(null);
}
