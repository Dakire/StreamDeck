using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using StreamDak.ViewModels;

namespace StreamDak;

/// <summary>
/// Mode édition du deck : les panneaux d'actions et de propriétés s'affichent autour de la grille. Ils contiennent des champs de saisie,
/// donc pendant l'édition seulement la fenêtre devient activable et le toucher redevient celui de WPF ; en sortant, WS_EX_NOACTIVATE et
/// le filtre WM_MOUSEACTIVATE reprennent, et le focus retourne à l'application qui l'avait (les raccourcis lui parviennent de nouveau).
/// </summary>
public partial class MainWindow
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hWnd);

    /// <summary>true pendant le mode édition : plus de filtre d'activation ni d'interception du toucher.</summary>
    static volatile bool _editing;
    bool _isEditing;
    IntPtr _previousForeground;
    IEditorShell? _editShell;

    /// <inheritdoc/>
    public IEditorShell EditorShell => _editShell ??= new EditShell(this);

    /// <summary>true si la fenêtre est en mode édition (activable).</summary>
    internal static bool IsEditing => _editing;

    /// <inheritdoc/>
    public void SetEditing(bool editing)
    {
        if (_isEditing == editing) return;
        _isEditing = editing;
        _editing = editing;
        _touchLogBudget = 12;   // diagnostic permanent : les premiers messages tactiles après chaque changement de mode sont journalisés
        Log.Info($"[mode] édition={(editing ? "oui" : "non")} premier plan={GetForegroundWindow() == Hwnd}");
        ResetTouchTracking();   // le relâchement du doigt qui a ouvert ou fermé l'édition n'arrive plus ici : sans cela le doigt resterait « posé » et plus aucun appui ne passerait
        var hwnd = Hwnd;
        if (hwnd == IntPtr.Zero) return;   // fenêtre pas encore créée (tests hors écran) : le drapeau suffit
        int style = GetWindowLong(hwnd, GWL_EXSTYLE);
        if (editing)
        {
            var foreground = GetForegroundWindow();
            _previousForeground = foreground != hwnd ? foreground : IntPtr.Zero;
            _ = SetWindowLong(hwnd, GWL_EXSTYLE, style & ~WS_EX_NOACTIVATE);
            if (IsVisible) Activate();   // les panneaux reçoivent le clavier
        }
        else
        {
            _ = SetWindowLong(hwnd, GWL_EXSTYLE, style | WS_EX_NOACTIVATE);
            if ((GetWindowLong(hwnd, GWL_EXSTYLE) & WS_EX_NOACTIVATE) == 0) Log.Error("Style WS_EX_NOACTIVATE non rétabli à la fin de l'édition");
            // Le focus revient à l'application qui l'avait : sans cela, les raccourcis suivants partiraient vers le deck
            if (_previousForeground != IntPtr.Zero && IsWindow(_previousForeground)) SetForegroundWindow(_previousForeground);
            _previousForeground = IntPtr.Zero;
        }
    }

    /// <summary>Passe en mode édition sur une case (menu « Modifier… », échec d'un bouton, création qui demande un réglage) ; sans grille, celle qui est affichée.</summary>
    internal void EditCell(Place? place, int index) => _vm.StartEditing(place ?? _vm.CurrentPlace, index);

    /// <summary>
    /// Raccourcis du mode édition (le deck en a le clavier), hors champ de saisie pour ne pas voler ceux du texte : Ctrl+Z / Ctrl+Y annuler et rétablir,
    /// Suppr supprimer le bouton, Ctrl+C / X / V / D copier, couper, coller, dupliquer, F2 modifier le titre, Entrée ouvrir le dossier ou régler l'action,
    /// flèches changer de case sélectionnée (quand le clavier est sur la grille), Alt+flèches déplacer le bouton dans la grille, Échap terminer l'édition.
    /// Ils agissent sur la case sélectionnée ; aucun n'agit menu ou dialogue ouvert.
    /// </summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!_editing || _vm.Editor is not { } editor || Keyboard.FocusedElement is TextBox || _vm.MenuOpen || _vm.HasDialog) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        // Les flèches seules ne changent la sélection que si le clavier est sur la grille (ou nulle part) : dans le catalogue, elles parcourent la liste
        bool gridFocused = Keyboard.FocusedElement is not DependencyObject focused || ReferenceEquals(focused, this) || DeckGrid.IsAncestorOf(focused);
        if (HandleEditKey(editor, key, Keyboard.Modifiers, () => { if (DeckProps.TitleBox.IsVisible) { DeckProps.TitleBox.Focus(); DeckProps.TitleBox.SelectAll(); } },
                gridFocused, () => _vm.EndEditCommand.Execute(null)))
            e.Handled = true;
    }

    /// <summary>
    /// Applique un raccourci du mode édition à l'éditeur ; false si la touche n'en est pas un (elle suit son cours). <paramref name="gridFocused"/> : le clavier
    /// est sur la grille (les flèches seules y changent la case sélectionnée) ; <paramref name="endEdit"/> : Échap termine l'édition (modifications gardées).
    /// </summary>
    internal static bool HandleEditKey(EditorViewModel editor, Key key, ModifierKeys modifiers, Action focusTitle, bool gridFocused = true, Action? endEdit = null)
    {
        bool ctrl = (modifiers & ModifierKeys.Control) != 0, alt = (modifiers & ModifierKeys.Alt) != 0;
        if (ctrl && !alt)
        {
            switch (key)
            {
                case Key.Z: editor.UndoCommand.Execute(null); return true;
                case Key.Y: editor.RedoCommand.Execute(null); return true;
                case Key.C: editor.CopyCommand.Execute(null); return true;
                case Key.X: editor.CutCommand.Execute(null); return true;
                case Key.V: editor.PasteCommand.Execute(null); return true;
                case Key.D: editor.DuplicateCommand.Execute(null); return true;
            }
        }
        else if (alt && !ctrl)
        {
            switch (key)
            {
                case Key.Left: editor.MoveSelection(-1, 0); return true;
                case Key.Right: editor.MoveSelection(1, 0); return true;
                case Key.Up: editor.MoveSelection(0, -1); return true;
                case Key.Down: editor.MoveSelection(0, 1); return true;
            }
        }
        else if (!ctrl && !alt)
        {
            switch (key)
            {
                case Key.Delete: if (editor.SelectedIndex >= 0) editor.DeleteSelection(); return true;
                case Key.F2: focusTitle(); return true;
                case Key.Enter: if (editor.SelectedIndex >= 0) editor.OpenSelectedFolder(); return true;
                case Key.Escape when editor.IsMultiSelect || editor.HasMultiSelection: editor.IsMultiSelect = false; editor.ClearMultiSelection(); return true;   // d'abord la sélection
                case Key.Escape when endEdit != null: endEdit(); return true;
                case Key.Left when gridFocused: editor.SelectNeighbor(-1, 0); return true;
                case Key.Right when gridFocused: editor.SelectNeighbor(1, 0); return true;
                case Key.Up when gridFocused: editor.SelectNeighbor(0, -1); return true;
                case Key.Down when gridFocused: editor.SelectNeighbor(0, 1); return true;
            }
        }
        return false;
    }

    /// <summary>Dialogues (affichés dans le deck) et focus des panneaux intégrés ; seuls les sélecteurs de fichiers de Windows restent des fenêtres.</summary>
    sealed class EditShell : IEditorShell
    {
        readonly MainWindow _w;
        public EditShell(MainWindow window) { _w = window; }

        public Task<string?> PromptAsync(string title, string message, string initial, string confirmText = "OK", bool allowEmpty = false) =>
            _w._vm.AskAsync(title, message, initial, confirmText, allowEmpty);

        public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false) =>
            _w._vm.ConfirmAsync(title, message, confirmText, danger);

        public Task InfoAsync(string title, string message) => _w._vm.InfoAsync(title, message);

        public string? PickOpenFile(string title, string filter)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter };
            return dialog.ShowDialog(_w) == true ? dialog.FileName : null;
        }

        public string? PickSaveFile(string title, string filter, string defaultName)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { Title = title, Filter = filter, FileName = defaultName, OverwritePrompt = true };
            return dialog.ShowDialog(_w) == true ? dialog.FileName : null;
        }

        void Later(Action action) => _w.Dispatcher.BeginInvoke(DispatcherPriority.Background, action);

        public void FocusProperties() => Later(() => _w.DeckProps.FocusFirstField());
        public void FocusTitle() => Later(() => { if (_w.DeckProps.TitleBox.IsVisible) { _w.DeckProps.TitleBox.Focus(); _w.DeckProps.TitleBox.SelectAll(); } });
        public void FocusIcon() => Later(() =>
        {
            _w.DeckProps.AppearanceExpander.IsExpanded = true;
            _w.DeckProps.AppearanceExpander.UpdateLayout();
            if (_w.DeckProps.IconBox.IsVisible) { _w.DeckProps.IconBox.Focus(); _w.DeckProps.IconBox.SelectAll(); _w.DeckProps.IconBox.BringIntoView(); }
        });
        public void FocusCatalogSearch() => Later(() => { _w.DeckCatalog.SearchBox.Focus(); _w.DeckCatalog.SearchBox.SelectAll(); });
        public void FocusSlot(int listIndex) { }   // la grille du deck est tactile : aucune case à focaliser au clavier

        /// <summary>« Fermer » de l'éditeur rapide n'a pas de sens ici : le mode édition se quitte par « Terminer ».</summary>
        public void Close() { }
    }
}
