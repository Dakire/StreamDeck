using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using StreamDak.Integrations;
using StreamDak.Integrations.WindowsSystem;
using Xunit;

namespace StreamDak.Tests;

public class WindowsSystemTests
{
    sealed class FakeProbe : ISystemProbe
    {
        public double Cpu = 12.4, Ram = 63.6;
        public (long Used, long Total) Bytes = (13_314_398_618, 34_359_738_368);   // 12,4 Go sur 32 Go
        public MediaInfo? Media = new("Titre", "Artiste", "Spotify", true);
        public string? Sent;
        public bool Disposed;

        public double CpuPercent() => Cpu;
        public double MemoryPercent() => Ram;
        public (long UsedBytes, long TotalBytes) Memory() => Bytes;
        public Exception? Failure;
        public Task<MediaInfo?> GetMediaAsync() => Failure != null ? Task.FromException<MediaInfo?>(Failure) : Task.FromResult(Media);
        public Task<bool> SendMediaAsync(string command)
        {
            if (Failure != null) return Task.FromException<bool>(Failure);
            Sent = command;
            if (Media != null) Media = Media with { Playing = command != "playpause" || !Media.Playing };
            return Task.FromResult(Media != null);
        }
        public void Dispose() => Disposed = true;
    }

    static readonly IntegrationSettings None = new() { Values = new System.Collections.Generic.Dictionary<string, string>() };

    [Fact]
    public async Task PublishesLoadMemoryAndMediaRoundedToWholePercents()
    {
        var probe = new FakeProbe();
        using var sys = new WindowsSystemIntegration(() => probe);
        await sys.ConnectAsync(None, CancellationToken.None);

        Assert.Equal(ConnectionState.Connected, sys.State);
        Assert.Equal("12", sys.Values["cpu"]);
        Assert.Equal("64", sys.Values["ram"]);
        Assert.Equal("12.4", sys.Values["ram.used"]);          // Go, un chiffre après le point (quelle que soit la langue)
        Assert.Equal("32.0", sys.Values["ram.total"]);
        Assert.Equal("Titre", sys.Values["media.title"]);
        Assert.Equal("Artiste", sys.Values["media.artist"]);
        Assert.Equal("Spotify", sys.Values["media.app"]);
        Assert.Equal("true", sys.Values["media.playing"]);
    }

    [Fact]
    public async Task ValuesFollowTheProbeAndClearWhenNothingPlays()
    {
        var probe = new FakeProbe();
        using var sys = new WindowsSystemIntegration(() => probe);
        await sys.ConnectAsync(None, CancellationToken.None);
        probe.Cpu = 250;   // aberrant : borné
        probe.Media = null;

        var limit = DateTime.UtcNow.AddSeconds(5);
        while (sys.Values["media.title"].Length > 0 && DateTime.UtcNow < limit) await Task.Delay(20);

        Assert.Equal("", sys.Values["media.title"]);
        Assert.Equal("false", sys.Values["media.playing"]);
        Assert.Equal("100", sys.Values["cpu"]);
    }

    [Fact]
    public async Task MediaCommandsReachTheSessionAndRefreshTheState()
    {
        var probe = new FakeProbe();
        using var sys = new WindowsSystemIntegration(() => probe);
        await sys.ConnectAsync(None, CancellationToken.None);

        Assert.Equal("Lecture / pause", await sys.ExecuteAsync("playpause", null, default));
        Assert.Equal("playpause", probe.Sent);
        Assert.Equal("false", sys.Values["media.playing"]);   // l'état suit sans attendre le relevé suivant
        Assert.Equal("Piste suivante", await sys.ExecuteAsync("next", null, default));
        Assert.Equal("next", probe.Sent);
        await sys.ExecuteAsync("previous", null, default);
        Assert.Equal("previous", probe.Sent);
    }

    [Fact]
    public async Task CommandsExplainWhenNothingPlaysOrTheCommandIsUnknown()
    {
        var probe = new FakeProbe { Media = null };
        using var sys = new WindowsSystemIntegration(() => probe);
        await sys.ConnectAsync(None, CancellationToken.None);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => sys.ExecuteAsync("playpause", null, default));
        Assert.Contains("Aucune application", ex.Message);
        await Assert.ThrowsAsync<ArgumentException>(() => sys.ExecuteAsync("explode", null, default));
    }

    [Fact]
    public async Task AWindowsFailureIsExplainedAndTheLoadIsStillRead()
    {
        var probe = new FakeProbe { Failure = new TimeoutException("0x800706BA") };
        using var sys = new WindowsSystemIntegration(() => probe);
        await sys.ConnectAsync(None, CancellationToken.None);
        Assert.Equal("12", sys.Values["cpu"]);
        Assert.Equal("", sys.Values["media.title"]);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => sys.ExecuteAsync("next", null, default));
        Assert.Contains("relance l'application", ex.Message);
        Assert.DoesNotContain("0x", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>Lecture seule du média réel, s'il y en a un : pas d'erreur, même en parallèle, et une erreur claire après la libération.</summary>
    [Fact]
    public async Task TheNativeMediaSessionCanBeReadInParallelAndRefusesToServeAfterDisposal()
    {
        var session = new Platform.Windows.NativeMediaSession();
        try { await session.ReadAsync(); }
        catch (InvalidOperationException) { session.Dispose(); return; }   // Windows sans composants média (certains serveurs) : erreur attendue, pas de plantage
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => session.ReadAsync()));
        session.Dispose();
        session.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(session.ReadAsync);
    }

    [Fact]
    public void AMissingWindowsClassIsAnOrdinaryError() =>
        Assert.Throws<InvalidOperationException>(() => Platform.Windows.WinRtObject.Factory("Windows.Absente.Classe", Guid.NewGuid()));

    [Fact]
    public async Task DisconnectingReleasesTheProbeAndClearsValues()
    {
        var probe = new FakeProbe();
        using var sys = new WindowsSystemIntegration(() => probe);
        await sys.ConnectAsync(None, CancellationToken.None);
        await sys.DisconnectAsync();

        Assert.True(probe.Disposed);
        Assert.Empty(sys.Values);
        await Assert.ThrowsAsync<InvalidOperationException>(() => sys.ExecuteAsync("next", null, default));
    }

    [Fact]
    public async Task TheRealProbeReadsCpuAndMemoryOfThisMachine()
    {
        // Lecture seule : compteur de performance et mémoire du système, aucune action sur le bureau
        using var sys = new WindowsSystemIntegration();
        await sys.ConnectAsync(None, CancellationToken.None);

        Assert.InRange(int.Parse(sys.Values["cpu"], System.Globalization.CultureInfo.InvariantCulture), 0, 100);
        var ram = int.Parse(sys.Values["ram"], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(ram, 1, 100);
        Assert.True(sys.Values.ContainsKey("media.playing"));
    }
}
