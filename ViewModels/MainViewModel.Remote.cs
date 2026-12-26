using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Media;
using StreamDak.Remote;
using Wpf.Ui.Extensions;

namespace StreamDak.ViewModels;

// Télécommande (ADR 0045) : le téléphone est un miroir de la page affichée. Il ne reçoit que de quoi la dessiner et n'agit que sur les cases affichées.
public partial class MainViewModel
{
    static readonly ConditionalWeakTable<DeckButton, StrongBox<int>> RemoteIds = new();
    static int _lastRemoteId;

    /// <summary>Identité d'un bouton pour le téléphone : liée à l'objet, pas à sa case, donc un appui en retard ne tombe jamais sur le bouton qui a pris sa place.</summary>
    static int RemoteId(DeckButton button) => RemoteIds.GetValue(button, _ => new StrongBox<int>(Interlocked.Increment(ref _lastRemoteId))).Value;

    /// <summary>Raison pour laquelle le téléphone ne peut pas agir, ou null.</summary>
    string? RemoteBlocked =>
        IsEdit ? Loc.T("Le deck est en cours de modification sur le PC.") : HasDialog ? Loc.T("Une question attend une réponse sur le PC.") : null;

    /// <summary>Vue à envoyer au téléphone.</summary>
    internal RemoteView RemoteSnapshot() => new()
    {
        Theme = new Dictionary<string, string>
        {
            ["window"] = Css(Theme.Current.Window), ["panel"] = Css(Theme.Current.Panel), ["surface"] = Css(Theme.Current.Surface), ["surface-hi"] = Css(Theme.Current.SurfaceHi),
            ["text"] = Css(Theme.Current.Text), ["dim"] = Css(Theme.Current.Dim), ["accent"] = Css(Theme.Current.Accent), ["on-accent"] = Css(Theme.Current.OnAccent),
            ["danger"] = Css(Theme.Current.Danger), ["badge"] = Css(Theme.Current.Badge), ["on-badge"] = Css(Theme.Current.OnBadge),
        },
        Dark = Theme.Dark,
        Profile = CurrentProfile.Name,
        Profiles = _doc.Config.Profiles.Select(p => p.Name).ToList(),
        Tabs = Tabs.Select(t => new RemoteTab(t.Index, t.Text, t.IsActive, t.Badge)).ToList(),
        Path = PathText,
        InFolder = InFolder,
        Sub = _sub,
        Subs = Math.Max(1, Dots.Count),
        Columns = Math.Max(1, L.Columns),
        Rows = Math.Max(1, L.Rows),
        Blocked = RemoteBlocked,
        Status = Status,
        StatusIsError = StatusIsError,
        Tiles = IsEdit ? Array.Empty<RemoteTile>() : Tiles.Select(RemoteTileOf).OfType<RemoteTile>().ToList(),
    };

    RemoteTile? RemoteTileOf(object tile) => tile switch
    {
        DeckTileViewModel { Button: { } button } t => RemoteButton(t, button),
        WidgetTileViewModel w => RemoteWidget(w),
        _ => null,   // cases vides et flèche « retour » : le téléphone a son propre bouton « Retour »
    };

    static RemoteTile RemoteButton(DeckTileViewModel tile, DeckButton button)
    {
        var face = tile.Face;
        bool cover = face.ImageBrush != null;
        return new RemoteTile
        {
            Id = RemoteId(button), Cell = tile.Cell, Width = tile.ColSpan, Height = tile.RowSpan, Name = tile.AccessibleName,
            Label = face.HasTitle ? face.Label : null, TitleMode = face.TitleMode,
            Glyph = face.HasSymbol && !cover && !face.HasIconImage ? face.Symbol.GetString() : null, Emoji = face.HasIconText ? face.Icon : null,
            Image = cover ? button.ImagePath : face.IconImage, Cover = cover,
            Fill = Css(face.Background), Plate = face.Kind == TileKind.Navigation ? null : Css(face.Plate), Ink = Css(face.Foreground), Text = Css(face.LabelBrush),
            Badge = face.Badge, State = face.State is { } on ? on ? "on" : "off" : null, Folder = face.IsFolder, Dimmed = face.IsDisabled || face.Unavailable, Progress = face.Progress,
            Detail = face.Caption.Length > 0 ? face.Caption : null,
            Run = tile.RunState switch { TileRunState.Running => tile.CanStop ? "stoppable" : "running", TileRunState.Success => "success", TileRunState.Error => "error", _ => null },
        };
    }

    /// <summary>Widget : affichage seul. Un curseur de volume ou une page web ne se pilotent pas depuis le téléphone.</summary>
    RemoteTile RemoteWidget(WidgetTileViewModel widget)
    {
        var (label, value, detail, progress) = widget switch
        {
            ClockWidgetViewModel c => (null, c.Time, c.ShowDate ? c.Date : null, null),
            AgendaWidgetViewModel a => (Loc.T("Agenda"), null, a.HasStatus ? a.Status : string.Join('\n', a.Entries.Take(4).Select(e => $"{e.When}  {e.Title}")), null),
            SystemMeterWidgetViewModel s => (s.Title, s.HasReading ? s.Headline : null, s.HasStatus ? s.Status : s.Detail, s.HasReading ? Share(s.Percent) : null),
            DataWidgetViewModel d => (d.Title, d.HasReading ? d.Headline : null, d.HasStatus ? d.Status : d.Detail, d.HasReading ? Share(d.Percent) : null),
            LevelWidgetViewModel v => (v.ShortTitle, v.HasReading ? LevelText(v) : null, v.HasStatus ? v.Status : null, v.HasReading ? Share(v.Level) : null),
            MixerWidgetViewModel m => (Loc.T("Mixage"), null, string.Join('\n', m.Channels.Select(c => Loc.F($"{c.ShortTitle} : {(c.HasReading ? LevelText(c) : Loc.T("indisponible"))}"))), null),
            WebWidgetViewModel w => (w.Button.Label.Length > 0 ? w.Button.Label : w.Title, null, Loc.T("Page web visible sur le PC"), null),
            _ => ((string?)widget.AccessibleName, (string?)null, (string?)null, (double?)null),
        };
        return new RemoteTile
        {
            Cell = widget.Cell, Width = Math.Min(widget.ColSpan, L.Columns), Height = Math.Min(widget.RowSpan, L.Rows), Name = widget.AccessibleName,
            Label = label, Value = value, Detail = string.IsNullOrEmpty(detail) ? null : detail, Progress = progress, Fill = Css(Theme.Current.Surface), Text = Css(Theme.Current.Text),
        };
    }

    static string LevelText(LevelWidgetViewModel level) => level.IsMuted ? Loc.T("Muet") : Loc.F($"{level.Level} %");

    static double? Share(double? percent) => percent is { } p && double.IsFinite(p) ? Math.Round(Math.Clamp(p / 100, 0, 1), 2) : null;

    static string Css(string color) => Css(Theme.B(color));

    static string Css(Brush brush)
    {
        if (brush is not SolidColorBrush { Color: var c } solid) return "transparent";
        int alpha = (int)Math.Round(c.A * solid.Opacity);
        return alpha >= 255 ? $"#{c.R:x2}{c.G:x2}{c.B:x2}" : $"#{c.R:x2}{c.G:x2}{c.B:x2}{alpha:x2}";
    }

    /// <summary>Attente maximale d'un appui du téléphone derrière l'exécution précédente du même bouton.</summary>
    const int RemoteQueueMs = 400;

    /// <summary>
    /// Appui du téléphone. Le réseau peut livrer ensemble deux appuis espacés sur l'écran (volume + tapoté) : l'écart se mesure donc sur le téléphone (app.js), pas à
    /// l'arrivée, et un appui attend la fin d'une exécution brève au lieu d'être perdu. Derrière une action longue, il est ignoré comme sur le deck ; il arrête une
    /// macro dont le signe d'arrêt était affiché à son arrivée.
    /// </summary>
    async System.Threading.Tasks.Task RunRemoteTileAsync(DeckTileViewModel tile)
    {
        var button = tile.Button!;
        if (_macros.TryGetValue(button, out var macro))
        {
            bool stop = macro.CanStop;
            PressRunningMacro(button, macro);   // l'attente qui suit ne laisse pas le signe d'arrêt apparaître pour cet appui
            if (stop) return;
        }
        long limit = Environment.TickCount64 + RemoteQueueMs;
        while (tile.InFlight && Environment.TickCount64 < limit) await System.Threading.Tasks.Task.Delay(15);
        // Pendant l'attente, la page a pu changer (la case montre un autre bouton) ou l'édition s'ouvrir
        if (!ReferenceEquals(tile.Button, button) || RemoteBlocked != null) return;
        tile.LastRunTick = long.MinValue / 2;
        await RunTileAsync(tile);
    }

    /// <summary>
    /// Demande du téléphone, sur le thread d'interface : le même chemin qu'un doigt sur le deck (garde contre le double appui, bascules, retour visuel).
    /// false si elle ne vise rien d'affiché, ou si le deck est occupé.
    /// </summary>
    internal bool RemoteExecute(RemoteCommand command)
    {
        if (RemoteBlocked != null) return false;
        switch (command.Kind)
        {
            case RemoteCommandKind.Press:
                if (Tiles.OfType<DeckTileViewModel>().FirstOrDefault(t => t.Button is { } b && RemoteId(b) == command.Number) is not { } tile) return false;
                if (tile.Button!.IsFolder) tile.Click.Execute(null); else _ = RunRemoteTileAsync(tile);
                return true;
            case RemoteCommandKind.Page:
                if (Tabs.FirstOrDefault(t => t.Index == command.Number) is not { } tab) return false;   // une page masquée n'a pas d'onglet
                tab.Command.Execute(null);
                return true;
            case RemoteCommandKind.Profile:
                if (_doc.FindProfile(command.Name!) is not { } profile) return false;
                SwitchProfile(profile.Name);
                return true;
            case RemoteCommandKind.Sub:
                if (command.Number >= Dots.Count) return false;
                Dots[command.Number].Command.Execute(null);
                return true;
            case RemoteCommandKind.Back:
                if (!InFolder) return false;
                FolderUp();
                return true;
            default:
                return false;
        }
    }
}
