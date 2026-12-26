using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using StreamDak.Actions;
using StreamDak.Platform.Windows;
using Xunit;

namespace StreamDak.Tests;

/// <summary>Secrets des requêtes web chiffrés dans config.json (ADR 0050) : migration, échecs, retour arrière, sauvegardes, export.</summary>
[Collection("config")]
public sealed class ConfigSecretsTests : IDisposable
{
    const string Hook = "https://discord.com/api/webhooks/1234/jeton-tres-secret";
    const string Headers = "Authorization: Bearer cle-privee-123";

    /// <summary>Chiffrement factice, différent à chaque appel comme DPAPI ; <see cref="User"/> joue le compte Windows.</summary>
    sealed class FakeProtector : ISecretProtector
    {
        public string User = "moi";
        public bool Broken;
        public int Calls;
        public string Protect(string value)
        {
            if (Broken) throw new System.Security.Cryptography.CryptographicException("panne");
            return Convert.ToHexString(Encoding.UTF8.GetBytes($"{User}|{++Calls}|{value}"));
        }
        public string Unprotect(string value)
        {
            var parts = Encoding.UTF8.GetString(Convert.FromHexString(value)).Split('|', 3);
            return parts[0] == User ? parts[2] : throw new System.Security.Cryptography.CryptographicException("autre compte");
        }
    }

    readonly TempConfigDir _dir = new();
    readonly FakeProtector _fake = new();
    readonly (ISecretProtector?, Func<bool>) _before = (ConfigSecrets.Protector, ConfigSecrets.MayEncrypt);

    public ConfigSecretsTests() { ConfigSecrets.Protector = _fake; ConfigSecrets.MayEncrypt = () => true; }

    public void Dispose()
    {
        _dir.Dispose();
        (ConfigSecrets.Protector, ConfigSecrets.MayEncrypt) = _before;
        ConfigSecrets.Forget();
    }

    static DeckConfig Config(string url = Hook, string? headers = Headers, string? body = "{\"content\":\"bonjour\"}")
    {
        var cfg = Samples.Doc("Copier").Config;
        cfg.Profiles[0].Pages[0].Buttons.Add(new DeckButton { Label = "Alerte", Actions = { new DeckAction { Type = "http", Value = url, Headers = headers, Args = body } } });
        return cfg;
    }

    static DeckAction Request(DeckConfig cfg) => cfg.Profiles[0].Pages[0].Buttons[1].Actions[0];
    static string Disk => File.ReadAllText(ConfigStore.FilePath);
    static void WritePlain(DeckConfig cfg) => File.WriteAllText(ConfigStore.FilePath, ConfigStore.Serialize(cfg));
    /// <summary>Un nouveau processus : plus rien en mémoire, même dossier.</summary>
    void Restart() => ConfigStore.UseDirectory(_dir.Path);

    [Fact]
    public void SecretsAreEncryptedOnDiskAndPlainInMemory()
    {
        var cfg = Config();
        ConfigStore.Save(cfg);
        Assert.DoesNotContain("jeton-tres-secret", Disk, StringComparison.Ordinal);
        Assert.DoesNotContain("cle-privee", Disk, StringComparison.Ordinal);
        Assert.Contains("bonjour", Disk, StringComparison.Ordinal);      // corps sans secret : lisible
        Assert.Equal(Hook, Request(cfg).Value);                          // la configuration en mémoire n'est pas touchée
        Restart();
        var back = Request(ConfigStore.Load());
        Assert.Equal((Hook, Headers), (back.Value, back.Headers));
    }

    [Theory]
    [InlineData("https://ha.maison/api/webhook/inconnu", null, null, true)]        // webhook d'un service inconnu
    [InlineData("https://moi:motdepasse@example.org", null, null, true)]
    [InlineData("https://example.org/", null, null, false)]
    [InlineData("http://192.168.1.4:8080", "Content-Type: application/json", null, false)]
    [InlineData("https://example.org", "X-Mon-Jeton: abc", null, true)]
    [InlineData("https://example.org", null, "{\"token\": \"abcdef\"}", true)]
    [InlineData("https://discord.com/api/webhooks/A_RESSAISIR", null, null, false)]
    public void WhatIsEncrypted(string url, string? headers, string? body, bool expected)
    {
        ConfigStore.Save(Config(url, headers, body));
        Assert.Equal(expected, Disk.Contains(ConfigSecrets.Prefix, StringComparison.Ordinal));
        Restart();
        var back = Request(ConfigStore.Load());
        Assert.Equal((url, headers, body), (back.Value, back.Headers, back.Args));
    }

    [Fact]
    public void AnotherActionTypeIsNeverEncrypted()
    {
        var cfg = Samples.Doc().Config;
        cfg.Profiles[0].Pages[0].Buttons.Add(Samples.Btn("Site", "url", Hook));
        ConfigStore.Save(cfg);
        Assert.Contains(Hook, Disk, StringComparison.Ordinal);
    }

    [Fact]
    public void SavingAgainWritesTheSameBytesEvenAfterARestart()
    {
        ConfigStore.Save(Config());
        var first = Disk;
        ConfigStore.Save(Config());
        Assert.Equal(first, Disk);
        Restart();
        var cfg = ConfigStore.Load();
        Assert.False(ConfigSecrets.HasUnprotected(cfg));
        Assert.Equal(first, ConfigStore.SerializeForDisk(cfg));
    }

    [Fact]
    public void TheMigrationKeepsAPlainCopyUntilTheNextSuccessfulStart()
    {
        WritePlain(Config());
        var original = Disk;
        var cfg = ConfigStore.Load();
        var oldBackup = Path.Combine(ConfigStore.BackupsDir, "config-20260101-000000-000-00.json");
        Directory.CreateDirectory(ConfigStore.BackupsDir);
        File.WriteAllText(oldBackup, original);
        var date = new DateTime(2026, 1, 1, 8, 0, 0);
        File.SetLastWriteTime(oldBackup, date);

        Assert.True(ConfigStore.HasPlainSecretsOnDisk);
        ConfigStore.Save(cfg);
        Assert.DoesNotContain("jeton-tres-secret", Disk, StringComparison.Ordinal);
        Assert.Equal(original, File.ReadAllText(ConfigStore.PlainCopyPath));
        ConfigStore.Load();                                                // rechargement à chaud : même exécution, la copie reste
        Assert.True(File.Exists(ConfigStore.PlainCopyPath));

        Restart();
        Assert.Equal(Hook, Request(ConfigStore.Load()).Value);
        Assert.False(File.Exists(ConfigStore.PlainCopyPath));
        Assert.DoesNotContain("jeton-tres-secret", File.ReadAllText(oldBackup), StringComparison.Ordinal);
        Assert.Equal(date, File.GetLastWriteTime(oldBackup));
        Assert.Equal(Hook, Request(ConfigStore.LoadBackup(oldBackup)).Value);
    }

    [Fact]
    public void ThePlainCopyStaysIfTheValuesCannotBeReadBack()
    {
        WritePlain(Config());
        ConfigStore.Save(ConfigStore.Load());
        Restart();
        _fake.User = "autre";
        ConfigStore.Load();
        Assert.True(File.Exists(ConfigStore.PlainCopyPath));
    }

    [Fact]
    public void ThePlainFileIsNotReplacedWhenItsCopyIsImpossible()
    {
        WritePlain(Config());
        var original = Disk;
        var cfg = ConfigStore.Load();
        Directory.CreateDirectory(ConfigStore.PlainCopyPath + ".tmp");     // le fichier temporaire de la copie ne peut pas être créé
        Assert.ThrowsAny<Exception>(() => ConfigStore.Save(cfg));
        Assert.Equal(original, Disk);
    }

    [Fact]
    public void AnUnconfirmedUpdateLeavesTheFileReadableByThePreviousVersion()
    {
        WritePlain(Config());
        ConfigSecrets.MayEncrypt = () => false;
        var cfg = ConfigStore.Load();
        cfg.Spacing = 20;
        ConfigStore.Save(cfg);
        Assert.Contains(Hook, Disk, StringComparison.Ordinal);
        Assert.DoesNotContain(ConfigSecrets.Prefix, Disk, StringComparison.Ordinal);

        ConfigSecrets.MayEncrypt = () => true;
        ConfigStore.Save(cfg);
        ConfigSecrets.MayEncrypt = () => false;                            // mise à jour suivante : ce qui est chiffré le reste
        Restart();
        cfg = ConfigStore.Load();
        ConfigStore.Save(cfg);
        Assert.DoesNotContain("jeton-tres-secret", Disk, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnOlderVersionReadsTheFileKeepsTheValuesAndSendsNothing()
    {
        ConfigStore.Save(Config());
        // Ce que fait la 2.1.6 : ni déchiffrement ni clé inconnue, puis réécriture
        ConfigSecrets.Protector = null;
        var old = JsonSerializer.Deserialize<DeckConfig>(Disk, ConfigStore.Options)!;
        Assert.False(Uri.TryCreate(Request(old).Value, UriKind.Absolute, out _));
        Assert.False(HttpHeaderSpec.TryParse(Request(old).Headers, out _, out _));
        File.WriteAllText(ConfigStore.FilePath, JsonSerializer.Serialize(old, ConfigStore.Options));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new HttpAction().ExecuteAsync(Request(old), null!, default));

        ConfigSecrets.Protector = _fake;
        Restart();
        Assert.Equal((Hook, Headers), (Request(ConfigStore.Load()).Value, Request(ConfigStore.Load()).Headers));
    }

    [Fact]
    public void AFailedEncryptionKeepsThePlainValueAndIsReportedOnce()
    {
        using var log = new MemoryLogSink();
        _fake.Broken = true;
        ConfigStore.Save(Config());
        Assert.Contains(Hook, Disk, StringComparison.Ordinal);
        Assert.True(ConfigSecrets.TakeFailure());
        ConfigStore.Save(Config());
        Assert.False(ConfigSecrets.TakeFailure());
        Assert.False(log.Contains("jeton-tres-secret"));

        _fake.Broken = false;
        ConfigStore.Save(Config());
        Assert.DoesNotContain(Hook, Disk, StringComparison.Ordinal);
    }

    [Fact]
    public void AValueFromAnotherAccountIsKeptSignaledAndNeverSent()
    {
        ConfigStore.Save(Config());
        var stored = Disk;
        Restart();
        _fake.User = "autre";
        using var log = new MemoryLogSink();
        var result = ConfigStore.LoadWithInfo();
        var action = Request(result.Config);
        Assert.Equal(1, result.LockedActions);
        Assert.NotEmpty(result.Warnings);
        Assert.True(ConfigSecrets.IsLocked(action));
        Assert.Contains(ActionValidator.Validate(action, result.Config, null), i => i.Severity == Severity.Error && i.Message == ConfigSecrets.LockedMessage);
        ConfigStore.Save(result.Config);
        Assert.Equal(stored, Disk);                                        // rien n'est perdu : lisible de nouveau sur le compte d'origine
        Assert.True(log.Contains("illisible"));
        Assert.False(log.Contains(action.Value[ConfigSecrets.Prefix.Length..]));

        var file = Path.Combine(_dir.Path, "p.streamdak");
        Assert.Equal(2, ProfilePackage.ExportProfile(result.Config.Profiles[0], file));   // adresse et en-têtes : à ressaisir chez le destinataire
        Assert.True(ExportRedactor.HasMarker(ProfilePackage.Read(file).Profile!.Pages[0].Buttons[1].Actions[0]));
    }

    [Theory]
    [InlineData("$protected$1$")]
    [InlineData("$protected$1$pas-du-chiffre!")]
    public void ADamagedValueNeverCrashesTheLoad(string value)
    {
        ConfigSecrets.Protector = WindowsPlatform.CreateSecretProtector();
        WritePlain(Config(value, null));
        Assert.Equal(value, Request(ConfigStore.Load()).Value);
    }

    [Fact]
    public void ExportsStayMaskedAndNeverContainEncryptedValues()
    {
        var cfg = Config("http://192.168.1.4/lampe/on", Headers, "{\"token\": \"abcdef\", \"x\": 1}");
        cfg.Profiles[0].Pages[0].Buttons[0].States = new DeckButtonStates { Id = "s", Alternate = new() { Actions = [new DeckAction { Type = "http", Value = Hook }] } };
        ConfigStore.Save(cfg);
        var file = Path.Combine(_dir.Path, "c.streamdak");
        Assert.Equal(3, ProfilePackage.ExportConfig(cfg, file));
        using var zip = System.IO.Compression.ZipFile.OpenRead(file);
        using var reader = new StreamReader(zip.GetEntry("config.json")!.Open());
        var json = reader.ReadToEnd();
        Assert.DoesNotContain(ConfigSecrets.Prefix, json, StringComparison.Ordinal);
        Assert.Contains("http://192.168.1.4/lampe/on", json, StringComparison.Ordinal);
        foreach (var secret in new[] { "jeton-tres-secret", "cle-privee", "abcdef" }) Assert.DoesNotContain(secret, json, StringComparison.Ordinal);
    }

    [Fact]
    public void DpapiRoundTripsWithoutAnythingToEscapeInJson()
    {
        var dpapi = WindowsPlatform.CreateSecretProtector();
        for (int i = 0; i < 20; i++)
        {
            var text = Hook + new string('é', i);
            var stored = dpapi.Protect(text);
            Assert.Matches("^[A-Za-z0-9_-]+$", stored);
            Assert.Equal(text, dpapi.Unprotect(stored));
        }
    }

    [Fact]
    public void AValueTypedByHandIsEncryptedOnceWithoutALoop()
    {
        ConfigStore.Save(Config("https://example.org", null));
        var doc = new DeckDocument(ConfigStore.Load());
        using var persistence = new ConfigPersistence(doc, NullLogger<ConfigPersistence>.Instance);
        WritePlain(Config());
        persistence.ReloadFromDisk();
        Assert.Equal(Hook, Request(doc.Config).Value);

        persistence.ProtectSecrets();
        persistence.Flush();
        var written = Disk;
        Assert.DoesNotContain("jeton-tres-secret", written, StringComparison.Ordinal);
        Assert.True(ConfigStore.IsOwnWrite());                             // le surveillant de fichier ignore cette écriture
        int calls = _fake.Calls;
        persistence.ProtectSecrets();
        persistence.Flush();
        Assert.Equal((written, calls), (Disk, _fake.Calls));
        Assert.Equal(Hook, Request(doc.Config).Value);
    }

    [Fact]
    public void TheFirstStartEncryptsTheFileAndNotOnlyItsBackup()
    {
        WritePlain(Config());
        for (int start = 0; start < 3; start++)
        {
            Restart();
            using var persistence = new ConfigPersistence(StartupLoader.CreateDocument(StartupLoader.Load()), NullLogger<ConfigPersistence>.Instance);
            Assert.Equal(start == 0, ConfigStore.HasPlainSecretsOnDisk);
            if (start == 0) persistence.ProtectSecrets();
        }
        Assert.DoesNotContain("jeton-tres-secret", Disk, StringComparison.Ordinal);
        Assert.Single(ConfigStore.ListBackups());                          // le même contenu chiffré ne crée pas une sauvegarde par démarrage
        Assert.False(File.Exists(ConfigStore.PlainCopyPath));
    }

    [Fact]
    public void ThePersistenceWaitsForTheConfirmedStart()
    {
        WritePlain(Config());
        ConfigSecrets.MayEncrypt = () => false;
        using var persistence = new ConfigPersistence(new DeckDocument(ConfigStore.Load()), NullLogger<ConfigPersistence>.Instance);
        persistence.ProtectSecrets();
        persistence.Flush();
        Assert.Contains(Hook, Disk, StringComparison.Ordinal);
        ConfigSecrets.MayEncrypt = () => true;
        persistence.ProtectSecrets();
        persistence.Flush();
        Assert.DoesNotContain(Hook, Disk, StringComparison.Ordinal);
    }
}
