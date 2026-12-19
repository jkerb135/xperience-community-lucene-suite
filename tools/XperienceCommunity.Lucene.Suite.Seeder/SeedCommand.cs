using System.Globalization;

using Microsoft.Extensions.Configuration;

using XperienceCommunity.Lucene.Suite.Search;

namespace XperienceCommunity.Lucene.Suite.Seeder;

/// <summary>Command line of the demo search history seeder: seeds or clears SearchDaily and ItemDaily history of one index in a development database.</summary>
internal static class SeedCommand
{
    /// <summary>The variable holding the target connection string, so it never appears on a command line.</summary>
    internal const string ConnectionVariable = "LUCENESUITE_SEED_CONNECTIONSTRING";

    private const string Usage =
        """
        Seeds demo search history (SearchDaily and ItemDaily) into a development database. Never run it against production.

          Example store:  dotnet run --project tools/XperienceCommunity.Lucene.Suite.Seeder -- --heartwood-example
          Any database:   set LUCENESUITE_SEED_CONNECTIONSTRING, then
                          dotnet run --project tools/XperienceCommunity.Lucene.Suite.Seeder -- --index <name> --confirm <database name>

        Options:
          --heartwood-example     Seed the example store: its database, the Heartwood index and that index's titles.
          --index <name>          Index name the rows are written for.
          --confirm <database>    Must equal the target's database name (not needed with --heartwood-example).
          --index-path <folder>   Index folder whose stored titles become search texts; a built-in list without it.
          --title-field <name>    Stored title field (default Title).
          --days <n>              Days to seed (default 60, at most 400).
          --per-day <n>           Searches per weekday (default 150; weekends get half).
          --random <n>            Random seed (default 2026).
          --clear <from..to>      Delete the index's rows in that yyyy-MM-dd range instead of seeding.
        """;

    private const string HeartwoodFirstRun =
        """
        Nothing was seeded. Do this first:
          1. Start the site: dotnet run --project examples/LuceneSuite
          2. Wait until http://heartwood.localhost:41413/search?q=bowl lists products.
          3. Stop the site and run this command again.
        """;

    /// <summary>Runs the command; returns 0 on success, 1 on a usage or seeding error (printed to standard error).</summary>
    /// <param name="args">The options listed in <see cref="Usage"/>.</param>
    public static int Main(string[] args)
    {
        var options = Parse(args);
        if (options.Count == 0 || options.ContainsKey("help"))
        {
            Console.WriteLine(Usage);
            return options.Count == 0 ? 1 : 0;
        }

        bool heartwood = options.ContainsKey("heartwood-example");
        try
        {
            string connectionString;
            string index;
            string? indexPath = options.GetValueOrDefault("index-path");
            if (heartwood)
            {
                string site = HeartwoodFolder();
                // The site's own connection string; its database is the example store's, so no confirmation is asked.
                connectionString = new ConfigurationBuilder().AddJsonFile(Path.Combine(site, "appsettings.json")).Build().GetConnectionString("CMSConnectionString")
                    ?? throw new InvalidOperationException("examples/LuceneSuite/appsettings.json has no CMSConnectionString.");
                index = "Heartwood";
                indexPath ??= Path.Combine(site, "App_Data", "LuceneSearch", index);
            }
            else
            {
                connectionString = Environment.GetEnvironmentVariable(ConnectionVariable) is { Length: > 0 } value
                    ? value
                    : throw new InvalidOperationException($"Set {ConnectionVariable} to the target database, or use --heartwood-example.");
                SearchSeeder.Confirm(connectionString, options.GetValueOrDefault("confirm"));
                index = options.GetValueOrDefault("index") is { Length: > 0 } name ? name : throw new InvalidOperationException("Give --index <name>.");
            }

            if (options.GetValueOrDefault("clear") is { Length: > 0 } clear)
            {
                string[] parts = clear.Split("..");
                var (deleted, items) = SearchSeeder.Clear(connectionString, index, Day(parts[0]), Day(parts[^1]));
                Console.WriteLine($"Cleared {deleted.Values.Sum()} SearchDaily rows and {items} ItemDaily rows of '{index}' from {clear}.");
                foreach (var (day, count) in deleted)
                {
                    Console.WriteLine($"  {day:yyyy-MM-dd}: {count}");
                }

                return 0;
            }

            var vocabulary = string.IsNullOrEmpty(indexPath)
                ? SeedVocabulary.BuiltIn()
                : SeedVocabulary.FromIndex(indexPath, options.GetValueOrDefault("title-field") is { Length: > 0 } field ? field : "Title");
            int days = Number(options, "days", 60);
            int perDay = Number(options, "per-day", 150);
            int seed = Number(options, "random", 2026);
            var analytics = new SuiteAnalyticsOptions();

            var (from, to, rows, itemRows) = SearchSeeder.Seed(
                connectionString,
                index,
                days,
                DateOnly.FromDateTime(DateTime.UtcNow),
                (first, last, languages) => SearchSeeder.Roll(SearchSeeder.Generate(vocabulary, first, last, perDay, seed, analytics, languages), index, analytics));

            Console.WriteLine($"Seeded '{index}' {from:yyyy-MM-dd}..{to:yyyy-MM-dd}: {rows} SearchDaily rows and {itemRows} ItemDaily rows from {vocabulary.DocumentCount} documents / {vocabulary.Texts.Count} texts, {perDay} searches per weekday, random seed {seed}.");
            Console.WriteLine($"Clear with --clear {from:yyyy-MM-dd}..{to:yyyy-MM-dd}");
            return 0;
        }
        catch (Exception exception) when (exception is InvalidOperationException or DirectoryNotFoundException or FormatException or ArgumentException)
        {
            Console.Error.WriteLine(exception.Message);
            // Before the site's first run there is no Heartwood index and no Suite table to seed.
            if (heartwood && (exception.Message.StartsWith("No Lucene index found", StringComparison.Ordinal) || exception.Message.Contains("is not installed", StringComparison.Ordinal)))
            {
                Console.Error.WriteLine(HeartwoodFirstRun);
            }

            return 1;
        }
    }

    /// <summary>Reads <c>--name value</c> pairs and bare <c>--switch</c>es (value "true"); arguments that are not options are ignored.</summary>
    /// <param name="args">The command line.</param>
    /// <returns>Option values by name, without the leading dashes.</returns>
    internal static Dictionary<string, string> Parse(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            bool hasValue = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal);
            options[args[i][2..]] = hasValue ? args[++i] : "true";
        }

        return options;
    }

    /// <summary>The example store's folder, found by walking up from the current folder to the repository root.</summary>
    /// <returns>The full path of examples/LuceneSuite.</returns>
    /// <exception cref="DirectoryNotFoundException">When no parent folder holds examples/LuceneSuite/appsettings.json.</exception>
    private static string HeartwoodFolder()
    {
        for (var folder = new DirectoryInfo(Directory.GetCurrentDirectory()); folder is not null; folder = folder.Parent)
        {
            string site = Path.Combine(folder.FullName, "examples", "LuceneSuite");
            if (File.Exists(Path.Combine(site, "appsettings.json")))
            {
                return site;
            }
        }

        throw new DirectoryNotFoundException("Run --heartwood-example from inside the repository: examples/LuceneSuite was not found above the current folder.");
    }

    /// <summary>Parses a yyyy-MM-dd day.</summary>
    /// <exception cref="FormatException">When <paramref name="value"/> is not a yyyy-MM-dd day.</exception>
    private static DateOnly Day(string value) => DateOnly.ParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The option's integer value, or <paramref name="fallback"/> when it is not given.</summary>
    /// <exception cref="FormatException">When the option is given but is not an integer.</exception>
    private static int Number(Dictionary<string, string> options, string name, int fallback) =>
        options.GetValueOrDefault(name) is not { } value ? fallback
        : int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number
        : throw new FormatException($"--{name} must be a whole number, not '{value}'.");
}
