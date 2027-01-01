using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace AnimeSeason.Tests;

/// <summary>Every text somebody can see has a German version in texts.js.</summary>
public partial class TranslationTests
{
    private static readonly string s_source = Path.Combine(Path.GetDirectoryName(Here())!, "../../src/Jellyfin.Plugin.AnimeSeason");
    private static readonly string s_texts = File.ReadAllText(Path.Combine(s_source, "Web/texts.js"));

    [Fact]
    public void Texts_of_the_pages()
    {
        var script = File.ReadAllText(Path.Combine(s_source, "Web/season.js"));
        var settings = File.ReadAllText(Path.Combine(s_source, "Web/config.html"));
        var used = Calls().Matches(script + settings).Select(m => m.Groups[1].Value)
            .Concat(Marked().Matches(settings).Select(m => m.Groups[1].Value.Replace("'", "\\'")))
            .Concat(Labels().Matches(settings).Select(m => m.Groups[1].Value))
            .Distinct().ToList();

        Assert.True(used.Count > 80, $"only {used.Count} found");
        Assert.DoesNotContain(used, Unknown);
    }

    [Fact]
    public void Messages_of_the_server()
    {
        var used = Directory.EnumerateFiles(s_source, "*.cs", SearchOption.AllDirectories)
            .Where(f => Regex.IsMatch(f, "/(Core|Adapters|Api)/"))
            .SelectMany(f => Messages().Matches(File.ReadAllText(f)))
            .Select(m => m.Groups[1].Value.Replace("'", "\\'"))
            .Distinct().ToList();

        Assert.True(used.Count > 30, $"only {used.Count} found");
        Assert.DoesNotContain(used, Unknown);
    }

    // A message of several sentences may be translated one by one, like tr() does it
    private static bool Unknown(string text)
        => !Known(text) && Regex.Split(text, @"(?<=\.) (?=[A-Z])").Any(sentence => !Known(sentence));

    private static bool Known(string text)
        => s_texts.Contains($"'{text}': ", StringComparison.Ordinal) || text.EndsWith("is not set up in the plugin settings yet.", StringComparison.Ordinal); // a pattern

    private static string Here([CallerFilePath] string path = "") => path;

    [GeneratedRegex(@"\bt\('((?:[^'\\]|\\.)+)'")]
    private static partial Regex Calls();

    [GeneratedRegex(@"<\w+[^>]*\sdata-t>([^<]+)</")]
    private static partial Regex Marked();

    [GeneratedRegex(@"\slabel=""([^""]+)""")]
    private static partial Regex Labels();

    // Fixed texts only; those with a changing part are patterns in texts.js
    [GeneratedRegex(@"(?:ServiceException\(|RequestOutcome\((?:true|false), |QueueResult\(QueueState\.\w+, |: new RequestOutcome\(false, |=> |warnings\.Add\(|message = |\? )""([A-Z][^""{]+[.)])""")]
    private static partial Regex Messages();
}
