using System.Text.RegularExpressions;
using AnchorHub.Core;

namespace AnchorHub.Hub.Koppter;

/// A koppter task that refers to a browser URL. <see cref="Key"/> is a token of
/// the task's todo.txt line (the URL as written, or its `note:` tag), which the
/// extension turns into `koppter://filter?text=<key>`: koppter's text filter
/// matches the whole line, so the link shows exactly this task.
internal sealed record KoppterMatch(string Description, bool Done, string Key);

/// Finds the koppter tasks whose todo.txt line, or whose note (`note:<name>` →
/// `notes/<name>` next to todo.txt), contains a URL that normalises to the
/// current page. Pure file IO, so it runs on every daemon target.
internal static partial class KoppterTaskIndex
{
    [GeneratedRegex(@"https?://[^\s<>()\[\]""'`]+")]
    private static partial Regex UrlPattern();

    [GeneratedRegex(@"\\u([0-9a-fA-F]{4})|\\(.)")]
    private static partial Regex PropertiesEscape();

    /// The todo.txt file from koppter's settings, or null when koppter is not
    /// set up here. `ANCHORHUB_KOPPTER_TODO` overrides it (tests, other layouts).
    public static string? ResolveTodoFile()
    {
        var env = Environment.GetEnvironmentVariable("ANCHORHUB_KOPPTER_TODO");
        if (!string.IsNullOrWhiteSpace(env)) return env;
        // koppter keeps its settings in the user config dir: %APPDATA%\koppter on
        // Windows, ~/.config/koppter on Linux — both what ApplicationData gives.
        // ponytail: macOS (~/Library/Application Support/koppter) not covered; add when a Mac daemon reads tasks.
        var settings = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "koppter", "settings.properties");
        try
        {
            foreach (var line in File.ReadLines(settings))
            {
                var t = line.TrimStart();
                if (!t.StartsWith("todoFile", StringComparison.Ordinal)) continue;
                var rest = t["todoFile".Length..].TrimStart();
                if (rest.Length == 0 || (rest[0] != '=' && rest[0] != ':')) continue;
                var value = UnescapeProperty(rest[1..].Trim());
                return value.Length == 0 ? null : value;
            }
        }
        catch
        {
            // no koppter settings → no koppter section
        }
        return null;
    }

    // Java properties escape `\`, `:` and `=` (Windows paths: `C\:\\Users\\…`).
    internal static string UnescapeProperty(string value) =>
        PropertiesEscape().Replace(value, m => m.Groups[1].Success
            ? ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString()
            : m.Groups[2].Value switch { "t" => "\t", "n" => "\n", "r" => "\r", "f" => "\f", var c => c });

    // [impl->req~ank.koppter.task-match~1]
    /// The tasks of <paramref name="todoFile"/> that refer to <paramref name="url"/>.
    public static IReadOnlyList<KoppterMatch> FindTasks(string todoFile, string url)
    {
        var target = UrlNormalizer.TryNormalize(url)?.Normalized;
        var result = new List<KoppterMatch>();
        if (target is null || !File.Exists(todoFile)) return result;
        var notes = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(todoFile))!, "notes");

        foreach (var line in File.ReadLines(todoFile))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var key = MatchingUrl(line, target);
            if (key is null && tokens.FirstOrDefault(t => t.StartsWith("note:", StringComparison.Ordinal)) is { Length: > 5 } note)
            {
                try
                {
                    var file = Path.Combine(notes, note[5..]);
                    if (File.Exists(file) && MatchingUrl(File.ReadAllText(file), target) is not null) key = note;
                }
                catch
                {
                    // an unreadable note must not fail the lookup
                }
            }
            if (key is null) continue;
            var done = tokens[0] == "x";
            result.Add(new KoppterMatch(Description(tokens, done), done, key));
        }
        return result;
    }

    private static string? MatchingUrl(string text, string target) =>
        UrlPattern().Matches(text).Select(m => m.Value.TrimEnd('.', ',', ';', ':', '!', '?'))
            .FirstOrDefault(u => UrlNormalizer.TryNormalize(u)?.Normalized == target);

    // todo.txt: optional `x`, priority `(A)`, dates; then the body, whose
    // description is every word that is no +project, @context, #hashtag or key:value tag.
    private static string Description(string[] tokens, bool done)
    {
        var body = tokens.Skip(done ? 1 : 0)
            .SkipWhile(t => (t.Length == 3 && t[0] == '(' && t[2] == ')') || DateOnly.TryParseExact(t, "yyyy-MM-dd", out _));
        var words = body.Where(t => !(t.Length > 1 && t[0] is '+' or '@' or '#') && !IsTag(t));
        return string.Join(' ', words);
    }

    private static bool IsTag(string token)
    {
        var colon = token.IndexOf(':');
        return colon > 0 && colon < token.Length - 1 && !token.Contains("//", StringComparison.Ordinal);
    }
}
