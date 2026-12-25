using System.Collections.Generic;
using StreamDak.ViewModels;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Cycle de vie des widgets suivis, sans deck ni interface.</summary>
public class LiveWidgetTrackerTests
{
    sealed class FakeWidget : ILiveWidget
    {
        public List<string> Calls { get; } = new();
        public void Start() => Calls.Add("start");
        public void SetPaused(bool paused) => Calls.Add(paused ? "pause" : "resume");
        public void Dispose() => Calls.Add("dispose");
    }

    [Fact]
    public void AWidgetTrackedWhileTheDeckIsHiddenIsPausedBeforeItStarts()
    {
        var tracker = new LiveWidgetTracker();
        tracker.SetPaused(true);
        var widget = tracker.Track(new FakeWidget());
        Assert.Equal(new[] { "pause", "start" }, widget.Calls);
        tracker.SetPaused(false);
        Assert.Equal("resume", widget.Calls[^1]);
    }

    [Fact]
    public void OnlyWidgetsMissingFromTheGridAreReleasedAndOnlyOnce()
    {
        var tracker = new LiveWidgetTracker();
        var (kept, gone) = (tracker.Track(new FakeWidget()), tracker.Track(new FakeWidget()));
        var tiles = new object[] { "une touche", kept };

        tracker.ReleaseMissing(tiles);
        tracker.ReleaseMissing(tiles);
        tracker.SetPaused(true);                                    // un widget libéré n'est plus suivi

        Assert.Equal(new[] { "resume", "start", "dispose" }, gone.Calls);
        Assert.Equal(new[] { "resume", "start", "pause" }, kept.Calls);
        Assert.Equal(1, tracker.Count);
    }

    [Fact]
    public void StoppingReleasesEverything()
    {
        var tracker = new LiveWidgetTracker();
        var widget = tracker.Track(new FakeWidget());
        tracker.Stop();
        tracker.Stop();
        Assert.Equal(new[] { "resume", "start", "dispose" }, widget.Calls);
        Assert.Equal(0, tracker.Count);
    }
}
