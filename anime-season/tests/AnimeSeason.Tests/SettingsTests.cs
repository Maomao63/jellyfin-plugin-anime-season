using System.Text.Json;
using Jellyfin.Plugin.AnimeSeason.Core;
using Xunit;

namespace AnimeSeason.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("anime-season-test").FullName;

    private string File => Path.Combine(_folder, "settings.json");

    public void Dispose() => Directory.Delete(_folder, true);

    private static SettingsInput Input(string? seerr = null, string? sonarr = null)
        => new() { SeerrUrl = " http://seerr/ ", SeerrKey = seerr, SonarrUrl = "http://sonarr", SonarrKey = sonarr, TabEnabled = true };

    [Fact]
    public void Defaults()
    {
        var settings = new SettingsStore(_folder).Current;

        Assert.True(settings.TabEnabled);
        Assert.False(settings.FinishEnabled);
        Assert.Null(settings.SonarrServerId);
    }

    [Fact]
    public void Only_admins_and_chosen_users_request_in_sonarr_once_it_is_set_up()
    {
        var (user, other) = (Guid.NewGuid(), Guid.NewGuid());
        var store = new SettingsStore(_folder);
        var input = Input(sonarr: "s1") with { SeriesThroughSonarr = true, SonarrSearch = true, SonarrUsers = [user] };
        store.Save(input);
        Assert.False(store.Current.MayRequestInSonarr(other, true)); // no profile and folder chosen yet

        store.Save(input with { SonarrProfileId = 20, SonarrRootFolder = "/anime" });
        Assert.Equal(new DirectSettings(new SonarrConnection("http://sonarr", "s1"), 20, "/anime", true), new SettingsStore(_folder).Current.Direct);
        Assert.Equal([true, true, false], new[] { store.Current.MayRequestInSonarr(other, true), store.Current.MayRequestInSonarr(user, false), store.Current.MayRequestInSonarr(other, false) });

        store.Save(input with { SonarrProfileId = 20, SonarrRootFolder = "/anime", SeriesThroughSonarr = false });
        Assert.False(store.Current.MayRequestInSonarr(other, true));
    }

    [Fact]
    public void Empty_key_keeps_the_old_one()
    {
        var store = new SettingsStore(_folder);
        store.Save(Input("seerrkey1", "sonarrkey1"));
        store.Save(Input("", null));

        var loaded = new SettingsStore(_folder).Current;
        Assert.Equal(("seerrkey1", "sonarrkey1", "http://seerr/"), (loaded.SeerrKey, loaded.SonarrKey, loaded.SeerrUrl));
    }

    [Fact]
    public void Clear_flag_removes_key()
    {
        var store = new SettingsStore(_folder);
        store.Save(Input("seerrkey1", "sonarrkey1"));
        store.Save(Input() with { ClearSeerrKey = true });

        Assert.Equal((string.Empty, "sonarrkey1"), (store.Current.SeerrKey, store.Current.SonarrKey));
    }

    [Fact]
    public void Radarr_key_is_kept_cleared_and_hidden_like_the_others()
    {
        var store = new SettingsStore(_folder);
        store.Save(Input() with { RadarrUrl = "http://radarr", RadarrKey = "radarrkey1" });
        store.Save(Input() with { RadarrUrl = "http://radarr" });

        Assert.Equal("radarrkey1", new SettingsStore(_folder).Current.RadarrKey);
        Assert.True(store.View().RadarrKeySet);
        Assert.DoesNotContain("key1", JsonSerializer.Serialize(store.View()));

        store.Save(Input() with { ClearRadarrKey = true });
        Assert.False(store.View().RadarrKeySet);
    }

    [Fact]
    public void View_json_contains_no_key()
    {
        var store = new SettingsStore(_folder);
        store.Save(Input("seerrkey1", "sonarrkey1"));

        var json = JsonSerializer.Serialize(store.View());

        Assert.DoesNotContain("key1", json);
        Assert.True(store.View().SeerrKeySet && store.View().SonarrKeySet);
        Assert.DoesNotContain("key1", store.Current.ToString());
    }

    [Fact]
    public void Finish_needs_sonarr_key()
    {
        var store = new SettingsStore(_folder);

        Assert.Throws<ServiceException>(() => store.Save(Input() with { FinishEnabled = true }));
        Assert.False(store.Current.FinishEnabled);

        store.Save(Input(null, "sonarrkey1") with { FinishEnabled = true });
        store.Save(Input() with { ClearSonarrKey = true });
        Assert.False(store.Current.FinishEnabled);
    }

    [Theory]
    [InlineData("seerr:5055")]
    [InlineData("ftp://seerr")]
    public void Bad_address_is_refused(string url)
        => Assert.Throws<ServiceException>(() => new SettingsStore(_folder).Save(Input() with { SeerrUrl = url }));

    [Fact]
    public void File_mode_is_0600()
    {
        new SettingsStore(_folder).Save(Input("seerrkey1"));

        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix only");
#pragma warning disable CA1416
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, System.IO.File.GetUnixFileMode(File));
#pragma warning restore CA1416
    }

    [Fact]
    public void Broken_file_is_kept_aside_and_defaults_are_used()
    {
        System.IO.File.WriteAllText(File, "{kaputt");

        Assert.True(new SettingsStore(_folder).Current.TabEnabled);
        Assert.Equal("{kaputt", System.IO.File.ReadAllText(Assert.Single(Directory.GetFiles(_folder, "settings.json.broken-*"))));
    }
}
