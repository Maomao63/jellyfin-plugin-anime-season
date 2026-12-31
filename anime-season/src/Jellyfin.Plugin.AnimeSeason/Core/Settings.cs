using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>The settings as stored, including the keys. Never send this to a browser.</summary>
public record Settings
{
    public string SeerrUrl { get; init; } = string.Empty;

    public string SeerrKey { get; init; } = string.Empty;

    /// <summary>Gets the Sonarr server in Seerr that takes anime series; null until chosen.</summary>
    public int? SonarrServerId { get; init; }

    /// <summary>Gets the Radarr server in Seerr that takes anime films; null until chosen.</summary>
    public int? RadarrServerId { get; init; }

    /// <summary>Gets the address of the Sonarr that holds the anime series.</summary>
    public string SonarrUrl { get; init; } = string.Empty;

    public string SonarrKey { get; init; } = string.Empty;

    /// <summary>Gets the address of the Radarr that holds the anime films.</summary>
    public string RadarrUrl { get; init; } = string.Empty;

    public string RadarrKey { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether series are requested in Sonarr instead of Seerr.</summary>
    public bool SeriesThroughSonarr { get; init; } = true;

    /// <summary>Gets the quality profile for new series; null until chosen.</summary>
    public int? SonarrProfileId { get; init; }

    /// <summary>Gets the root folder for new series; empty until chosen.</summary>
    public string SonarrRootFolder { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether Sonarr looks for a requested season at once.</summary>
    public bool SonarrSearch { get; init; } = true;

    /// <summary>Gets the users besides administrators who may request in Sonarr.</summary>
    public IReadOnlyList<Guid> SonarrUsers { get; init; } = [];

    public bool TabEnabled { get; init; } = true;

    public bool FinishEnabled { get; init; }

    public IReadOnlyList<Guid> FinishUsers { get; init; } = [];

    public SeerrConnection? Seerr => SeerrUrl.Length > 0 && SeerrKey.Length > 0 ? new SeerrConnection(SeerrUrl, SeerrKey) : null;

    public SonarrConnection? Sonarr => SonarrUrl.Length > 0 && SonarrKey.Length > 0 ? new SonarrConnection(SonarrUrl, SonarrKey) : null;

    /// <summary>Gets what requests in Sonarr need; null when they are off or not fully set up.</summary>
    public DirectSettings? Direct => SeriesThroughSonarr && Sonarr is { } sonarr && SonarrProfileId is { } profile && SonarrRootFolder.Length > 0
        ? new DirectSettings(sonarr, profile, SonarrRootFolder, SonarrSearch)
        : null;

    public ArrSettings Arr => new(SonarrUrl, SonarrKey, RadarrUrl, RadarrKey);

    /// <summary>Whether this user's series go to Sonarr; all others keep using Seerr with its approvals.</summary>
    public bool MayRequestInSonarr(Guid userId, bool isAdmin) => Direct is not null && (isAdmin || SonarrUsers.Contains(userId));

    public override string ToString() => "Settings"; // keep the keys out of logs
}

/// <summary>What the settings page sends. An empty key keeps the stored one.</summary>
public record SettingsInput
{
    [JsonPropertyName("seerrUrl")]
    public string? SeerrUrl { get; init; }

    [JsonPropertyName("seerrKey")]
    public string? SeerrKey { get; init; }

    [JsonPropertyName("clearSeerrKey")]
    public bool ClearSeerrKey { get; init; }

    [JsonPropertyName("sonarrServerId")]
    public int? SonarrServerId { get; init; }

    [JsonPropertyName("radarrServerId")]
    public int? RadarrServerId { get; init; }

    [JsonPropertyName("sonarrUrl")]
    public string? SonarrUrl { get; init; }

    [JsonPropertyName("sonarrKey")]
    public string? SonarrKey { get; init; }

    [JsonPropertyName("clearSonarrKey")]
    public bool ClearSonarrKey { get; init; }

    [JsonPropertyName("radarrUrl")]
    public string? RadarrUrl { get; init; }

    [JsonPropertyName("radarrKey")]
    public string? RadarrKey { get; init; }

    [JsonPropertyName("clearRadarrKey")]
    public bool ClearRadarrKey { get; init; }

    [JsonPropertyName("seriesThroughSonarr")]
    public bool SeriesThroughSonarr { get; init; }

    [JsonPropertyName("sonarrProfileId")]
    public int? SonarrProfileId { get; init; }

    [JsonPropertyName("sonarrRootFolder")]
    public string? SonarrRootFolder { get; init; }

    [JsonPropertyName("sonarrSearch")]
    public bool SonarrSearch { get; init; }

    [JsonPropertyName("sonarrUsers")]
    public IReadOnlyList<Guid>? SonarrUsers { get; init; }

    [JsonPropertyName("tabEnabled")]
    public bool TabEnabled { get; init; }

    [JsonPropertyName("finishEnabled")]
    public bool FinishEnabled { get; init; }

    [JsonPropertyName("finishUsers")]
    public IReadOnlyList<Guid>? FinishUsers { get; init; }

    public override string ToString() => "SettingsInput";
}

/// <summary>What the settings page gets: everything but the keys.</summary>
public record SettingsView(
    string SeerrUrl,
    bool SeerrKeySet,
    int? SonarrServerId,
    int? RadarrServerId,
    string SonarrUrl,
    bool SonarrKeySet,
    string RadarrUrl,
    bool RadarrKeySet,
    bool SeriesThroughSonarr,
    int? SonarrProfileId,
    string SonarrRootFolder,
    bool SonarrSearch,
    IReadOnlyList<Guid> SonarrUsers,
    bool TabEnabled,
    bool FinishEnabled,
    IReadOnlyList<Guid> FinishUsers);

/// <summary>
/// Keeps the settings in a file only Jellyfin's account can read. Jellyfin's own plugin
/// configuration is not used, because the server hands that to the browser with all keys.
/// </summary>
public class SettingsStore
{
    private readonly string _path;
    private readonly Lock _lock = new();
    private volatile Settings _current;

    public SettingsStore(string folder)
    {
        _path = Path.Combine(folder, "settings.json");
        _current = Load();
    }

    public Settings Current => _current;

    public SettingsView View()
    {
        var s = _current;
        return new SettingsView(s.SeerrUrl, s.SeerrKey.Length > 0, s.SonarrServerId, s.RadarrServerId, s.SonarrUrl, s.SonarrKey.Length > 0, s.RadarrUrl, s.RadarrKey.Length > 0, s.SeriesThroughSonarr, s.SonarrProfileId, s.SonarrRootFolder, s.SonarrSearch, s.SonarrUsers, s.TabEnabled, s.FinishEnabled, s.FinishUsers);
    }

    /// <summary>Checks and stores the settings; throws with a readable text when they make no sense.</summary>
    public void Save(SettingsInput input)
    {
        lock (_lock)
        {
            var sonarrKey = Key(input.SonarrKey, input.ClearSonarrKey, _current.SonarrKey);
            var sonarrUrl = Address(input.SonarrUrl, "Sonarr");
            if (input.FinishEnabled && (sonarrKey.Length == 0 || sonarrUrl.Length == 0))
            {
                throw new ServiceException("Season-Finish needs the address and API key of Sonarr.");
            }

            var settings = new Settings
            {
                SeerrUrl = Address(input.SeerrUrl, "Seerr"),
                SeerrKey = Key(input.SeerrKey, input.ClearSeerrKey, _current.SeerrKey),
                SonarrServerId = input.SonarrServerId,
                RadarrServerId = input.RadarrServerId,
                SonarrUrl = sonarrUrl,
                SonarrKey = sonarrKey,
                RadarrUrl = Address(input.RadarrUrl, "Radarr"),
                RadarrKey = Key(input.RadarrKey, input.ClearRadarrKey, _current.RadarrKey),
                SeriesThroughSonarr = input.SeriesThroughSonarr,
                SonarrProfileId = input.SonarrProfileId,
                SonarrRootFolder = input.SonarrRootFolder?.Trim() ?? string.Empty,
                SonarrSearch = input.SonarrSearch,
                SonarrUsers = (input.SonarrUsers ?? []).Distinct().ToList(),
                TabEnabled = input.TabEnabled,
                FinishEnabled = input.FinishEnabled,
                FinishUsers = (input.FinishUsers ?? []).Distinct().ToList(),
            };
            PrivateFile.Write(_path, settings);
            _current = settings;
        }
    }

    private static string Key(string? sent, bool clear, string stored)
        => clear ? string.Empty : string.IsNullOrWhiteSpace(sent) ? stored : sent.Trim();

    private static string Address(string? sent, string service)
    {
        var address = sent?.Trim() ?? string.Empty;
        return address.Length == 0 || (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            ? address
            : throw new ServiceException($"The address of {service} must start with http:// or https://.");
    }

    private Settings Load()
    {
        if (!File.Exists(_path))
        {
            return new Settings();
        }

        try
        {
            return JsonSerializer.Deserialize<Settings>(File.ReadAllText(_path)) ?? new Settings();
        }
        catch (JsonException)
        {
            File.Move(_path, _path + ".broken-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture), true);
            return new Settings();
        }
    }
}

/// <summary>Writes JSON files only the server's own account can read, all or nothing.</summary>
internal static class PrivateFile
{
    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true, IgnoreReadOnlyProperties = true };

    public static void Write<T>(string path, T content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.Delete(temporary); // the mode below only applies to new files
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (var stream = new FileStream(temporary, options))
        {
            JsonSerializer.Serialize(stream, content, s_json);
        }

        File.Move(temporary, path, true);
    }
}
