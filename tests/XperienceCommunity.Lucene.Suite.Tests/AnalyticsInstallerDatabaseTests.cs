using System.Globalization;
using System.Runtime.CompilerServices;

using CMS.Activities;
using CMS.Core;
using CMS.DataEngine;
using CMS.FormEngine;
using CMS.Modules;

using Kentico.Xperience.Lucene.Core;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using XperienceCommunity.Lucene.Suite.AbTesting;
using XperienceCommunity.Lucene.Suite.Activities;
using XperienceCommunity.Lucene.Suite.Analytics;
using XperienceCommunity.Lucene.Suite.IndexSettings;
using XperienceCommunity.Lucene.Suite.Rules;
using XperienceCommunity.Lucene.Suite.Searches;
using XperienceCommunity.Lucene.Suite.Relevance;
using XperienceCommunity.Lucene.Suite.Segments;
using XperienceCommunity.Lucene.Suite.Suggestions;
using XperienceCommunity.Lucene.Suite.Stopwords;
using XperienceCommunity.Lucene.Suite.Synonyms;

using static XperienceCommunity.Lucene.Suite.Tests.DatabaseTestHost;

namespace XperienceCommunity.Lucene.Suite.Tests;

/// <summary>Runs only when LUCENESUITE_TEST_CONNECTIONSTRING points at a disposable Xperience database whose name contains "test".</summary>
/// <remarks>These tests delete and recreate the Suite objects, so they refuse any other database.</remarks>
public sealed class DatabaseFactAttribute : FactAttribute
{
    internal const string Variable = "LUCENESUITE_TEST_CONNECTIONSTRING";

    public DatabaseFactAttribute() => Skip = SkipReason();

    /// <summary>
    /// The test database's connection string, with a local server reached over TCP; null when the variable is not set.
    /// </summary>
    /// <remarks>
    /// A local server named without a protocol is reached over Shared Memory, and Windows cancels a Shared Memory read when the thread that
    /// started it exits. The thread pool retires its idle threads while the database tests run after the parallel ones, so an async read
    /// could fail with a transport-level error.
    /// </remarks>
    internal static string? ConnectionString
    {
        get
        {
            string? value = Environment.GetEnvironmentVariable(Variable);
            if (string.IsNullOrWhiteSpace(value))
            {
                return value;
            }

            var builder = new SqlConnectionStringBuilder(value);
            string server = builder.DataSource;
            int instance = server.IndexOf('\\');
            string host = instance < 0 ? server : server[..instance];
            // A protocol prefix such as "np:" or "tcp:" contains a colon; one the developer chose is kept.
            if (!server.Contains(':')
                && (host is "." or "(local)" or "localhost" or "127.0.0.1" || string.Equals(host, Environment.MachineName, StringComparison.OrdinalIgnoreCase)))
            {
                builder.DataSource = "tcp:localhost" + (instance < 0 ? "" : server[instance..]);
            }

            return builder.ConnectionString;
        }
    }

    /// <summary>Why database tests cannot run here, or null when the variable names a disposable test database.</summary>
    internal static string? SkipReason()
    {
        string? connectionString = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return $"Set {Variable} to a disposable Xperience database connection string to run.";
        }

        return new SqlConnectionStringBuilder(connectionString).InitialCatalog.Contains("test", StringComparison.OrdinalIgnoreCase)
            ? null
            : $"{Variable} must name a disposable database (catalog name containing 'test'); these tests drop Suite objects.";
    }
}

/// <summary>A theory that runs only where a <see cref="DatabaseFactAttribute"/> runs.</summary>
public sealed class DatabaseTheoryAttribute : TheoryAttribute
{
    public DatabaseTheoryAttribute() => Skip = DatabaseFactAttribute.SkipReason();
}

/// <summary>Shared Kentico initialization and raw SQL helpers for the database tests.</summary>
internal static class DatabaseTestHost
{
    public static readonly Lazy<IServiceProvider> KenticoServices = new(InitializeKentico);

    /// <summary>Awaited first in a test that reads the database asynchronously: the rest of the test then runs on thread-pool threads, as a site does.</summary>
    /// <returns>An awaitable that continues without xUnit's synchronization context.</returns>
    /// <remarks>
    /// That context runs every continuation on a new thread that ends at the next await. A SQL read started on such a thread was sometimes aborted
    /// ("because of either a thread exit or an application request").
    /// </remarks>
    public static ConfiguredTaskAwaitable LeaveTestContext() => Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);

    public static int Scalar(string sql)
    {
        using var connection = Open();
        using var command = new SqlCommand(sql, connection);
        return (int)command.ExecuteScalar();
    }

    public static void Execute(string sql)
    {
        using var connection = Open();
        using var command = new SqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }

    /// <summary>Reads the first column of every row a query returns, as text.</summary>
    public static List<string> Strings(string sql)
    {
        using var connection = Open();
        using var command = new SqlCommand(sql, connection);
        using var reader = command.ExecuteReader();
        var values = new List<string>();
        while (reader.Read())
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    public static SqlConnection Open()
    {
        var connection = new SqlConnection(DatabaseFactAttribute.ConnectionString);
        connection.Open();
        return connection;
    }

    // Kentico's documented external-application initialization; without AddLuceneSuite the module installs nothing itself.
    private static IServiceProvider InitializeKentico()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:CMSConnectionString"] = DatabaseFactAttribute.ConnectionString,
        });
        // Kentico Lucene's module, discovered from the referenced packages, needs its own services.
        builder.Services.AddKenticoLucene();
        // Kentico's admin form engine reads the request context, so admin pages can build their forms here.
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSiteAccess();
        CMSApplication.PreInit(false);
        Service.MergeDescriptors(builder.Services);
        var host = builder.Build();
        Service.SetProvider(host.Services);
        CMSApplication.Init();
        return host.Services;
    }
}

/// <summary>Database tests must not run in parallel: some drop and recreate the Suite tables.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DatabaseCollection
{
    internal const string Name = "Database";
}

/// <summary>Timing tests run alone, so other tests competing for the CPU cannot push them over their limits.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PerformanceCollection
{
    internal const string Name = "Performance";
}

[Collection(DatabaseCollection.Name)]
public sealed class AnalyticsInstallerDatabaseTests
{
    [DatabaseFact]
    public void FreshDatabase_ConcurrentInstalls_CreateEachObjectOnce_AndRerunIsIdempotent()
    {
        var services = KenticoServices.Value;
        RemoveSuiteObjects(keep: []);
        var installers = Enumerable.Range(0, 4).Select(_ => CreateInstaller(services)).ToArray();
        using var start = new Barrier(installers.Length);

        Task.WaitAll(installers.Select(installer => Task.Run(() =>
        {
            start.SignalAndWait();
            installer.Install();
        })).ToArray());
        AssertInstalledOnce();
        AssertDidYouMeanColumns();

        installers[0].Install();
        AssertInstalledOnce();
    }

    [DatabaseFact]
    public void Version1Database_UpgradesToCurrent_LeavingVersion1ObjectsUntouched()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        RemoveSuiteObjects(keep: [SearchEventInfo.CLASS_NAME]);
        SetInstalledVersion(1);
        Execute(
            """
            INSERT INTO LuceneSuite_SearchEvent (SearchId, Sequence, ReceivedUtc, IndexName, QueryText, Page, PageSize, FacetFilterCount, ResultCount, LatencyMs, IsSubmit, Origin)
            VALUES (NEWID(), 1, SYSUTCDATETIME(), 'upgrade-test', 'kept', 1, 10, 0, 0, 0, 0, 1)
            """);
        string searchEventDefinition = ClassDefinition(SearchEventInfo.CLASS_NAME);
        int searchEventRows = Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchEvent");

        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(searchEventDefinition, ClassDefinition(SearchEventInfo.CLASS_NAME));
        Assert.Equal(searchEventRows, Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchEvent"));
    }

    [DatabaseFact]
    public void Version2Database_UpgradesToVersion3_LeavingVersion2ObjectsUntouched()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        RemoveSuiteObjects(keep: [SearchEventInfo.CLASS_NAME, SearchInteractionInfo.CLASS_NAME]);
        SetInstalledVersion(2);
        Execute(
            """
            INSERT INTO LuceneSuite_SearchEvent (SearchId, Sequence, ReceivedUtc, IndexName, QueryText, Page, PageSize, FacetFilterCount, ResultCount, LatencyMs, IsSubmit, Origin)
            VALUES (NEWID(), 1, SYSUTCDATETIME(), 'upgrade-test', 'kept', 1, 10, 0, 0, 0, 0, 1);
            INSERT INTO LuceneSuite_SearchInteraction (SearchId, Sequence, ItemGuid, Position, Type, EventId, ReceivedUtc)
            VALUES (NEWID(), 1, NEWID(), 1, 1, NEWID(), SYSUTCDATETIME());
            """);
        string[] definitions = [ClassDefinition(SearchEventInfo.CLASS_NAME), ClassDefinition(SearchInteractionInfo.CLASS_NAME)];
        int[] rows = [Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchEvent"), Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchInteraction")];

        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(definitions, new[] { ClassDefinition(SearchEventInfo.CLASS_NAME), ClassDefinition(SearchInteractionInfo.CLASS_NAME) });
        Assert.Equal(rows, new[] { Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchEvent"), Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchInteraction") });
    }

    [DatabaseFact]
    public void Version3Database_UpgradesToVersion4_LeavingVersion3ObjectsUntouched()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        string[] kept = [SearchEventInfo.CLASS_NAME, SearchInteractionInfo.CLASS_NAME, SearchDailyInfo.CLASS_NAME];
        RemoveSuiteObjects(keep: kept);
        SetInstalledVersion(3);
        string[] definitions = kept.Select(ClassDefinition).ToArray();

        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(definitions, kept.Select(ClassDefinition).ToArray());
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_Class WHERE ClassName = '{RuleInfo.CLASS_NAME}' AND ClassDisplayName = 'Lucene Suite search rule'"));
    }

    [DatabaseFact]
    public void Version4Database_UpgradesToVersion5_LeavingVersion4ObjectsUntouched()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        string[] kept = [SearchEventInfo.CLASS_NAME, SearchInteractionInfo.CLASS_NAME, SearchDailyInfo.CLASS_NAME, RuleInfo.CLASS_NAME];
        RemoveSuiteObjects(keep: kept);
        SetInstalledVersion(4);
        string[] definitions = kept.Select(ClassDefinition).ToArray();

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(definitions, kept.Select(ClassDefinition).ToArray());
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_Class WHERE ClassName = '{SynonymInfo.CLASS_NAME}' AND ClassDisplayName = 'Lucene Suite synonym'"));
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM sys.indexes WHERE name = '{AnalyticsModuleInstaller.SynonymIndexName}'"));
    }

    [DatabaseFact]
    public void Version5Database_UpgradesToVersion6_LeavingVersion5ObjectsUntouched()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        string[] kept = [SearchEventInfo.CLASS_NAME, SearchInteractionInfo.CLASS_NAME, SearchDailyInfo.CLASS_NAME, RuleInfo.CLASS_NAME, SynonymInfo.CLASS_NAME];
        RemoveSuiteObjects(keep: kept);
        SetInstalledVersion(5);
        string[] definitions = kept.Select(ClassDefinition).ToArray();

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(definitions, kept.Select(ClassDefinition).ToArray());
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_Class WHERE ClassName = '{BlockedSuggestionInfo.CLASS_NAME}' AND ClassDisplayName = 'Lucene Suite blocked suggestion'"));
        Assert.Equal(6, Scalar($"SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('LuceneSuite_BlockedSuggestion') AND name IN ('BlockedSuggestionID', 'BlockedSuggestionGuid', 'IndexName', 'Text', 'MatchKey', 'MatchMode')"));
        Assert.True(BlockedSuggestionInfo.TYPEINFO.ContinuousIntegrationSettings.Enabled);
    }

    [DatabaseFact]
    public void Version6Database_UpgradesToVersion7_CreatingDisabledActivityTypes_AndNeverChangesThemAfterwards()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        RemoveActivityTypes();
        SetInstalledVersion(6);

        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(
            [
                (SuiteActivityTypes.ResultClick, "Search result clicked", true, false),
                (SuiteActivityTypes.Search, "Search performed", true, false),
                (SuiteActivityTypes.SearchNoResults, "Search without results", true, false),
            ],
            SuiteTypes().Select(t => (t.ActivityTypeName, t.ActivityTypeDisplayName, t.ActivityTypeIsCustom, t.ActivityTypeEnabled)));
        Assert.All(SuiteTypes(), t => Assert.Contains("consent", t.ActivityTypeDescription, StringComparison.Ordinal));

        // A marketer enables a type and renames it; neither a re-run nor a repeated v7 step changes it back.
        var types = services.GetRequiredService<IInfoProvider<ActivityTypeInfo>>();
        var search = types.Get(SuiteActivityTypes.Search);
        search.ActivityTypeEnabled = true;
        search.ActivityTypeDisplayName = "Site search";
        types.Set(search);
        CreateInstaller(services).Install();
        SetInstalledVersion(6);
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        var kept = Assert.Single(SuiteTypes(), t => t.ActivityTypeName == SuiteActivityTypes.Search);
        Assert.Equal((true, "Site search"), (kept.ActivityTypeEnabled, kept.ActivityTypeDisplayName));
        Assert.True(SearchActivityLogger.IsEnabled(types, SuiteActivityTypes.Search));
        RemoveActivityTypes();
        CreateInstaller(services).Install();
    }

    [DatabaseFact]
    public void FreshDatabase_WithCustomerDataPlatformOn_InstallsEverythingButTheActivityTypes()
    {
        var services = KenticoServices.Value;
        RemoveSuiteObjects(keep: []);
        var logger = new RecordingLogger();

        CreateInstaller(services, logger, cdpEnabled: true).Install();

        AssertInstalledOnce(activityTypes: false);
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM OM_ActivityType WHERE ActivityTypeName LIKE 'lucenesuite[_]%'"));
        var (level, message) = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Information, level);
        Assert.Equal(
            $"Lucene Suite activity types {SuiteActivityTypes.Search}, {SuiteActivityTypes.SearchNoResults} and {SuiteActivityTypes.ResultClick} were not installed because the customer data platform is enabled.",
            message);

        // Leave the database fully installed for the other tests.
        CreateInstaller(services).Install();
        AssertInstalledOnce();
    }

    [DatabaseFact]
    public void ExistingActivityTypes_WithCustomerDataPlatformOn_AreNeitherChangedNorDeleted()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        var types = services.GetRequiredService<IInfoProvider<ActivityTypeInfo>>();
        var search = types.Get(SuiteActivityTypes.Search);
        search.ActivityTypeEnabled = true;
        types.Set(search);
        const string snapshot =
            """
            SELECT CONCAT(ActivityTypeID, '|', ActivityTypeName, '|', ActivityTypeDisplayName, '|', ActivityTypeEnabled, '|', ActivityTypeIsCustom, '|', ActivityTypeDescription)
            FROM OM_ActivityType WHERE ActivityTypeName LIKE 'lucenesuite[_]%' ORDER BY ActivityTypeName
            """;
        var before = Strings(snapshot);
        SetInstalledVersion(6);

        CreateInstaller(services, cdpEnabled: true).Install();

        Assert.Equal(3, before.Count);
        Assert.Equal(before, Strings(snapshot));
        AssertInstalledOnce();

        RemoveActivityTypes();
        CreateInstaller(services).Install();
    }

    [DatabaseFact]
    public void Version7Database_UpgradesToVersion8_CreatingItemDaily_LeavingVersion7ObjectsUntouched()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        string[] kept = [SearchEventInfo.CLASS_NAME, SearchInteractionInfo.CLASS_NAME, SearchDailyInfo.CLASS_NAME, RuleInfo.CLASS_NAME, SynonymInfo.CLASS_NAME, BlockedSuggestionInfo.CLASS_NAME];
        RemoveSuiteObjects(keep: kept);
        SetInstalledVersion(7);
        string[] definitions = kept.Select(ClassDefinition).ToArray();

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(definitions, kept.Select(ClassDefinition).ToArray());
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_Class WHERE ClassName = '{ItemDailyInfo.CLASS_NAME}' AND ClassDisplayName = 'Lucene Suite item daily popularity'"));
        Assert.Equal(
            "ClickedSearches:int,ClickPositionSum:bigint,Conversions:int,Day:date,IndexName:nvarchar,ItemDailyID:int,ItemGuid:uniqueidentifier,SegmentID:int",
            string.Join(',', Strings(
                """
                SELECT c.name + ':' + t.name FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
                WHERE c.object_id = OBJECT_ID('LuceneSuite_ItemDaily') AND c.is_nullable = 0 ORDER BY c.name
                """)));
        Assert.Equal(
            "Day,IndexName,Endpoint,LanguageName,ItemGuid,SegmentID",
            string.Join(',', Strings(
                $"""
                SELECT c.name FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
                JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                WHERE i.name = '{AnalyticsModuleInstaller.ItemDailyKeyIndexName}' AND i.is_unique = 1 ORDER BY ic.key_ordinal
                """)));
        Assert.False(ItemDailyInfo.TYPEINFO.ContinuousIntegrationSettings.Enabled);
        Assert.False(ItemDailyInfo.TYPEINFO.LogEvents);
    }

    [DatabaseFact]
    public void Version8Database_UpgradesToVersion9_CreatingStopwordSet_LeavingVersion8ObjectsUntouched()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        string[] kept = [SearchEventInfo.CLASS_NAME, SearchInteractionInfo.CLASS_NAME, SearchDailyInfo.CLASS_NAME, RuleInfo.CLASS_NAME, SynonymInfo.CLASS_NAME, BlockedSuggestionInfo.CLASS_NAME, ItemDailyInfo.CLASS_NAME];
        RemoveSuiteObjects(keep: kept);
        SetInstalledVersion(8);
        string[] definitions = kept.Select(ClassDefinition).ToArray();
        string[] indexes = [.. Strings("SELECT name FROM sys.indexes WHERE name LIKE 'IX[_]LuceneSuite[_]%'")];

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(definitions, kept.Select(ClassDefinition).ToArray());
        Assert.Equal(
            indexes.Append(AnalyticsModuleInstaller.StopwordSetIndexName).Append(AnalyticsModuleInstaller.IndexSettingsIndexName).Append(AnalyticsModuleInstaller.SearchDefinitionIndexName).Append(AnalyticsModuleInstaller.CuratedSuggestionIndexName).Concat(TestKeys).Append(AnalyticsModuleInstaller.RelevanceGradeKeyIndexName).Order(StringComparer.Ordinal),
            Strings("SELECT name FROM sys.indexes WHERE name LIKE 'IX[_]LuceneSuite[_]%'").Order(StringComparer.Ordinal));
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_Class WHERE ClassName = '{StopwordSetInfo.CLASS_NAME}' AND ClassDisplayName = 'Lucene Suite stopword set'"));
        Assert.Equal(
            "IndexName:nvarchar,LastModified:datetime2,Name:nvarchar,StopwordSetGuid:uniqueidentifier,StopwordSetID:int,Words:nvarchar",
            string.Join(',', Strings(
                """
                SELECT c.name + ':' + t.name FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
                WHERE c.object_id = OBJECT_ID('LuceneSuite_StopwordSet') AND c.is_nullable = 0 ORDER BY c.name
                """)));
        Assert.True(StopwordSetInfo.TYPEINFO.ContinuousIntegrationSettings.Enabled);
        Assert.True(StopwordSetInfo.TYPEINFO.LogEvents);
        Assert.True(StopwordSetInfo.TYPEINFO.TouchCacheDependencies);
    }

    [DatabaseFact]
    public void Version9Database_UpgradesToVersion10_CreatingIndexSettings_LeavingVersion9ObjectsUntouched()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        string[] kept = [SearchEventInfo.CLASS_NAME, SearchInteractionInfo.CLASS_NAME, SearchDailyInfo.CLASS_NAME, RuleInfo.CLASS_NAME, SynonymInfo.CLASS_NAME, BlockedSuggestionInfo.CLASS_NAME, ItemDailyInfo.CLASS_NAME, StopwordSetInfo.CLASS_NAME];
        RemoveSuiteObjects(keep: kept);
        SetInstalledVersion(9);
        string[] definitions = kept.Select(ClassDefinition).ToArray();
        string[] indexes = [.. Strings("SELECT name FROM sys.indexes WHERE name LIKE 'IX[_]LuceneSuite[_]%'")];

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(definitions, kept.Select(ClassDefinition).ToArray());
        Assert.Equal(
            indexes.Append(AnalyticsModuleInstaller.IndexSettingsIndexName).Append(AnalyticsModuleInstaller.SearchDefinitionIndexName).Append(AnalyticsModuleInstaller.CuratedSuggestionIndexName).Concat(TestKeys).Append(AnalyticsModuleInstaller.RelevanceGradeKeyIndexName).Order(StringComparer.Ordinal),
            Strings("SELECT name FROM sys.indexes WHERE name LIKE 'IX[_]LuceneSuite[_]%'").Order(StringComparer.Ordinal));
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_Class WHERE ClassName = '{IndexSettingsInfo.CLASS_NAME}' AND ClassDisplayName = 'Lucene Suite index settings'"));
        Assert.Equal(
            "IndexName:nvarchar,IndexSettingsGuid:uniqueidentifier,IndexSettingsID:int,LastModified:datetime2",
            string.Join(',', Strings(
                """
                SELECT c.name + ':' + t.name FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
                WHERE c.object_id = OBJECT_ID('LuceneSuite_IndexSettings') AND c.is_nullable = 0 ORDER BY c.name
                """)));
        Assert.Equal(
            "AiReview:bit,FacetValuesPerDimension:int,FieldWeights:nvarchar,NaturalLanguageFilters:bit,RankingMethod:nvarchar,RuleMaxBoostFactor:float,SuggestionDidYouMeanBelow:int,SuggestionMaxResults:int,SuggestionMinInputLength:int,SynonymMaxExpansions:int,SynonymWeight:float,TypoEnabled:bit,TypoMinWordLength:int,TypoTwoEditMinLength:int,TypoWeight:float",
            string.Join(',', Strings(
                """
                SELECT c.name + ':' + t.name FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
                WHERE c.object_id = OBJECT_ID('LuceneSuite_IndexSettings') AND c.is_nullable = 1 ORDER BY c.name
                """)));
        Assert.Equal(
            "IndexName",
            string.Join(',', Strings(
                $"""
                SELECT c.name FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
                JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                WHERE i.name = '{AnalyticsModuleInstaller.IndexSettingsIndexName}' AND i.is_unique = 1 ORDER BY ic.key_ordinal
                """)));
        Assert.True(IndexSettingsInfo.TYPEINFO.ContinuousIntegrationSettings.Enabled);
        Assert.True(IndexSettingsInfo.TYPEINFO.LogEvents);
        Assert.True(IndexSettingsInfo.TYPEINFO.TouchCacheDependencies);
    }

    [DatabaseFact]
    public void Version10Database_UpgradesToVersion11_AddingNullableTypoColumns_LeavingVersion10DataUntouched()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        string[] typoColumns = [nameof(IndexSettingsInfo.TypoEnabled), nameof(IndexSettingsInfo.TypoMinWordLength), nameof(IndexSettingsInfo.TypoTwoEditMinLength), nameof(IndexSettingsInfo.TypoWeight)];

        // Put the index settings class back in its version 10 shape: the typo columns gone from both the table and the class definition.
        var form = new FormInfo(ClassDefinition(IndexSettingsInfo.CLASS_NAME));
        foreach (string column in typoColumns)
        {
            form.RemoveFormField(column);
        }

        Execute($"DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = 'upgrade-test'; ALTER TABLE LuceneSuite_IndexSettings DROP COLUMN {string.Join(", ", typoColumns)};");
        using (var connection = Open())
        using (var command = new SqlCommand("UPDATE CMS_Class SET ClassFormDefinition = @definition WHERE ClassName = @className", connection))
        {
            command.Parameters.AddWithValue("@definition", form.GetXmlDefinition());
            command.Parameters.AddWithValue("@className", IndexSettingsInfo.CLASS_NAME);
            command.ExecuteNonQuery();
        }

        ProviderHelper.ClearHashtables(DataClassInfo.OBJECT_TYPE, false);
        ClassStructureInfo.Remove(IndexSettingsInfo.CLASS_NAME, false);
        SetInstalledVersion(10);
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('LuceneSuite_IndexSettings') AND name LIKE 'Typo%'"));
        Execute(
            """
            INSERT INTO LuceneSuite_IndexSettings (IndexSettingsGuid, IndexName, FieldWeights, SynonymWeight, SuggestionMaxResults, LastModified)
            VALUES (NEWID(), 'upgrade-test', '{"Title":2}', 0.5, 4, SYSUTCDATETIME())
            """);
        string[] others = [SearchEventInfo.CLASS_NAME, SearchInteractionInfo.CLASS_NAME, SearchDailyInfo.CLASS_NAME, RuleInfo.CLASS_NAME, SynonymInfo.CLASS_NAME, BlockedSuggestionInfo.CLASS_NAME, ItemDailyInfo.CLASS_NAME, StopwordSetInfo.CLASS_NAME];
        string[] definitions = others.Select(ClassDefinition).ToArray();

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(definitions, others.Select(ClassDefinition).ToArray());
        Assert.Equal(
            "TypoEnabled:bit:1,TypoMinWordLength:int:1,TypoTwoEditMinLength:int:1,TypoWeight:float:1",
            string.Join(',', Strings(
                """
                SELECT c.name + ':' + t.name + ':' + CAST(c.is_nullable AS nvarchar(1)) FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
                WHERE c.object_id = OBJECT_ID('LuceneSuite_IndexSettings') AND c.name LIKE 'Typo%' ORDER BY c.name
                """)));
        Assert.Equal(1, Scalar(
            """
            SELECT COUNT(*) FROM LuceneSuite_IndexSettings WHERE IndexName = 'upgrade-test' AND FieldWeights = '{"Title":2}' AND SynonymWeight = 0.5 AND SuggestionMaxResults = 4
            AND TypoEnabled IS NULL AND TypoMinWordLength IS NULL AND TypoTwoEditMinLength IS NULL AND TypoWeight IS NULL
            """));
        Execute("DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = 'upgrade-test'");
    }

    [DatabaseFact]
    public void Version11Database_UpgradesToVersion12_AddingTheNullableDidYouMeanColumn_LeavingVersion11DataUntouched()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        const string column = nameof(IndexSettingsInfo.SuggestionDidYouMeanBelow);

        // Put the index settings class back in its version 11 shape: the column gone from both the table and the class definition.
        var form = new FormInfo(ClassDefinition(IndexSettingsInfo.CLASS_NAME));
        form.RemoveFormField(column);
        Execute($"DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = 'upgrade-test'; ALTER TABLE LuceneSuite_IndexSettings DROP COLUMN {column};");
        using (var connection = Open())
        using (var command = new SqlCommand("UPDATE CMS_Class SET ClassFormDefinition = @definition WHERE ClassName = @className", connection))
        {
            command.Parameters.AddWithValue("@definition", form.GetXmlDefinition());
            command.Parameters.AddWithValue("@className", IndexSettingsInfo.CLASS_NAME);
            command.ExecuteNonQuery();
        }

        ProviderHelper.ClearHashtables(DataClassInfo.OBJECT_TYPE, false);
        ClassStructureInfo.Remove(IndexSettingsInfo.CLASS_NAME, false);
        SetInstalledVersion(11);
        Assert.Equal(0, Scalar($"SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('LuceneSuite_IndexSettings') AND name = '{column}'"));
        Execute(
            """
            INSERT INTO LuceneSuite_IndexSettings (IndexSettingsGuid, IndexName, SuggestionMinInputLength, TypoEnabled, TypoWeight, LastModified)
            VALUES (NEWID(), 'upgrade-test', 3, 1, 0.25, SYSUTCDATETIME())
            """);
        string[] others = [SearchEventInfo.CLASS_NAME, SearchInteractionInfo.CLASS_NAME, SearchDailyInfo.CLASS_NAME, RuleInfo.CLASS_NAME, SynonymInfo.CLASS_NAME, BlockedSuggestionInfo.CLASS_NAME, ItemDailyInfo.CLASS_NAME, StopwordSetInfo.CLASS_NAME];
        string[] definitions = others.Select(ClassDefinition).ToArray();

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(definitions, others.Select(ClassDefinition).ToArray());
        Assert.Equal(
            $"{column}:int:1",
            string.Join(',', Strings(
                $"""
                SELECT c.name + ':' + t.name + ':' + CAST(c.is_nullable AS nvarchar(1)) FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
                WHERE c.object_id = OBJECT_ID('LuceneSuite_IndexSettings') AND c.name = '{column}'
                """)));
        Assert.Equal(1, Scalar(
            $"""
            SELECT COUNT(*) FROM LuceneSuite_IndexSettings WHERE IndexName = 'upgrade-test' AND SuggestionMinInputLength = 3 AND TypoEnabled = 1 AND TypoWeight = 0.25
            AND {column} IS NULL
            """));
        Execute("DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = 'upgrade-test'");
    }

    [DatabaseFact]
    public void Version12Database_UpgradesToVersion13_AddingNullableDidYouMeanColumns_LeavingVersion12DataUntouched()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        Assert.True(AnalyticsModuleInstaller.Version >= 13);

        // Put SearchEvent and SearchDaily back in their version 12 shape: the new columns gone from both the tables and the class definitions.
        foreach (var (className, columns) in DidYouMeanColumns)
        {
            var form = new FormInfo(ClassDefinition(className));
            foreach (string column in columns.Keys)
            {
                form.RemoveFormField(column);
            }

            Execute($"ALTER TABLE {className.Replace('.', '_')} DROP COLUMN {string.Join(", ", columns.Keys)};");
            using (var connection = Open())
            using (var command = new SqlCommand("UPDATE CMS_Class SET ClassFormDefinition = @definition WHERE ClassName = @className", connection))
            {
                command.Parameters.AddWithValue("@definition", form.GetXmlDefinition());
                command.Parameters.AddWithValue("@className", className);
                command.ExecuteNonQuery();
            }

            ClassStructureInfo.Remove(className, false);
        }

        ProviderHelper.ClearHashtables(DataClassInfo.OBJECT_TYPE, false);
        SetInstalledVersion(12);
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM sys.columns WHERE object_id IN (OBJECT_ID('LuceneSuite_SearchEvent'), OBJECT_ID('LuceneSuite_SearchDaily')) AND name LIKE 'DidYouMean%'"));
        Execute(
            """
            DELETE FROM LuceneSuite_SearchEvent WHERE IndexName = 'upgrade-test';
            DELETE FROM LuceneSuite_SearchDaily WHERE IndexName = 'upgrade-test';
            INSERT INTO LuceneSuite_SearchEvent (SearchId, Sequence, ReceivedUtc, IndexName, QueryText, Page, PageSize, FacetFilterCount, ResultCount, LatencyMs, IsSubmit, Origin)
            VALUES (NEWID(), 1, SYSUTCDATETIME(), 'upgrade-test', 'kept', 1, 10, 0, 0, 0, 0, 1);
            INSERT INTO LuceneSuite_SearchDaily (Day, IndexName, QueryText, Searches, ZeroResultSearches, SubmittedSearches, ClickedSearches, Clicks, ClickPositionSum, ConvertedSearches, Conversions, SessionCount,
                LatencyBucket0, LatencyBucket1, LatencyBucket2, LatencyBucket3, LatencyBucket4, LatencyBucket5, LatencyBucket6, LatencyBucket7, LatencyBucket8, LatencyBucket9)
            VALUES ('2026-12-01', 'upgrade-test', 'kept', 5, 1, 2, 0, 0, 0, 0, 0, 0, 5, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            """);
        string[] others = [SearchInteractionInfo.CLASS_NAME, RuleInfo.CLASS_NAME, SynonymInfo.CLASS_NAME, BlockedSuggestionInfo.CLASS_NAME, ItemDailyInfo.CLASS_NAME, StopwordSetInfo.CLASS_NAME, IndexSettingsInfo.CLASS_NAME];
        string[] definitions = others.Select(ClassDefinition).ToArray();

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(definitions, others.Select(ClassDefinition).ToArray());
        AssertDidYouMeanColumns();
        Assert.Equal(1, Scalar(
            """
            SELECT COUNT(*) FROM LuceneSuite_SearchEvent WHERE IndexName = 'upgrade-test' AND QueryText = 'kept'
            AND DidYouMeanText IS NULL AND DidYouMeanSource IS NULL AND DidYouMeanOf IS NULL
            """));
        Assert.Equal(1, Scalar(
            """
            SELECT COUNT(*) FROM LuceneSuite_SearchDaily WHERE IndexName = 'upgrade-test' AND QueryText = 'kept' AND Searches = 5 AND ZeroResultSearches = 1
            AND DidYouMeanShownSearches IS NULL AND DidYouMeanAcceptedSearches IS NULL AND DidYouMeanHelpedSearches IS NULL
            AND DidYouMeanPopularShownSearches IS NULL AND DidYouMeanPopularAcceptedSearches IS NULL AND DidYouMeanPopularHelpedSearches IS NULL AND DidYouMeanText IS NULL
            """));

        // A version 12 daily row reads as no Did you mean activity.
        var daily = services.GetRequiredService<IInfoProvider<SearchDailyInfo>>().Get().WhereEquals(nameof(SearchDailyInfo.IndexName), "upgrade-test").Single();
        Assert.Equal((0, 0, 0, 0, 0, 0, (string?)null), (daily.DidYouMeanShownSearches, daily.DidYouMeanAcceptedSearches, daily.DidYouMeanHelpedSearches, daily.DidYouMeanPopularShownSearches, daily.DidYouMeanPopularAcceptedSearches, daily.DidYouMeanPopularHelpedSearches, daily.DidYouMeanText));
        Execute("DELETE FROM LuceneSuite_SearchEvent WHERE IndexName = 'upgrade-test'; DELETE FROM LuceneSuite_SearchDaily WHERE IndexName = 'upgrade-test';");
    }

    [DatabaseFact]
    public void SearchEvent_DidYouMeanColumns_RoundTripThroughBulkInsert()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        var events = services.GetRequiredService<IInfoProvider<SearchEventInfo>>();
        Execute("DELETE FROM LuceneSuite_SearchEvent WHERE IndexName = 'roundtrip-test'");
        var shownBy = Guid.NewGuid();
        SearchEventInfo Row(string query) => new()
        {
            SearchId = Guid.NewGuid(),
            Sequence = 1,
            ReceivedUtc = DateTime.UtcNow,
            IndexName = "roundtrip-test",
            QueryText = query,
            Page = 1,
            PageSize = 10,
            FacetFilterCount = 0,
            ResultCount = 3,
            LatencyMs = 5,
            IsSubmit = true,
            Origin = SearchEventOrigin.Server,
        };
        var shown = Row("colombia");
        shown.DidYouMeanText = "columbia";
        shown.DidYouMeanSource = SearchEventInfo.DidYouMeanSourceIndexTerms;
        var accepting = Row("columbia");
        accepting.DidYouMeanOf = shownBy;

        events.BulkInsert([shown, accepting, Row("plain")], new BulkInsertSettings());

        var stored = events.Get().WhereEquals(nameof(SearchEventInfo.IndexName), "roundtrip-test").ToDictionary(row => row.QueryText);
        Assert.Equal(("columbia", (int?)2, (Guid?)null), (stored["colombia"].DidYouMeanText, stored["colombia"].DidYouMeanSource, stored["colombia"].DidYouMeanOf));
        Assert.Equal(((string?)null, (int?)null, (Guid?)shownBy), (stored["columbia"].DidYouMeanText, stored["columbia"].DidYouMeanSource, stored["columbia"].DidYouMeanOf));
        Assert.Equal(((string?)null, (int?)null, (Guid?)null), (stored["plain"].DidYouMeanText, stored["plain"].DidYouMeanSource, stored["plain"].DidYouMeanOf));
        Execute("DELETE FROM LuceneSuite_SearchEvent WHERE IndexName = 'roundtrip-test'");
    }

    [DatabaseFact]
    public void IndexSettings_RejectsASecondRowForTheSameIndex()
    {
        CreateInstaller(KenticoServices.Value).Install();
        const string insert =
            """
            INSERT INTO LuceneSuite_IndexSettings (IndexSettingsGuid, IndexName, LastModified)
            VALUES (NEWID(), 'unique-test', SYSUTCDATETIME())
            """;
        Execute(insert);

        Assert.Throws<SqlException>(() => Execute(insert));
        Execute("DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = 'unique-test'");
    }

    [DatabaseFact]
    public void ItemDaily_RejectsADuplicateDayIndexAndItem()
    {
        CreateInstaller(KenticoServices.Value).Install();
        Execute("DELETE FROM LuceneSuite_ItemDaily WHERE IndexName = 'unique-test'");
        const string insert =
            """
            INSERT INTO LuceneSuite_ItemDaily (Day, IndexName, ItemGuid, ClickedSearches, ClickPositionSum, Conversions)
            VALUES ('2026-10-09', 'unique-test', '00000000-0000-0000-0000-000000000001', 1, 1, 0)
            """;
        Execute(insert);

        Assert.Throws<SqlException>(() => Execute(insert));
        Execute("DELETE FROM LuceneSuite_ItemDaily WHERE IndexName = 'unique-test'");
    }

    [DatabaseFact]
    public void ActivityLookups_WorkOnKenticosProviders()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        var types = services.GetRequiredService<IInfoProvider<ActivityTypeInfo>>();
        var pages = services.GetRequiredService<IInfoProvider<CMS.Websites.Internal.WebPageItemInfo>>();

        Assert.False(SearchActivityLogger.IsEnabled(types, SuiteActivityTypes.ResultClick));
        Assert.False(SearchActivityLogger.IsEnabled(types, "lucenesuite_missing"));
        Assert.False(SearchActivityLogger.IsWebPage(pages, Guid.NewGuid()));
        var existing = pages.Get().TopN(1).FirstOrDefault();
        if (existing is not null)
        {
            Assert.True(SearchActivityLogger.IsWebPage(pages, existing.WebPageItemGUID));
        }
    }

    [DatabaseFact]
    public void ActivityLogger_OnEnabledTypes_LogsWithCustomerDataPlatformOff_AndNothingWithItOn()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        var types = services.GetRequiredService<IInfoProvider<ActivityTypeInfo>>();
        var pages = services.GetRequiredService<IInfoProvider<CMS.Websites.Internal.WebPageItemInfo>>();
        string[] codeNames = [SuiteActivityTypes.Search, SuiteActivityTypes.SearchNoResults, SuiteActivityTypes.ResultClick];
        var original = codeNames.ToDictionary(c => c, c => types.Get(c).ActivityTypeEnabled);
        try
        {
            foreach (string codeName in codeNames)
            {
                var type = types.Get(codeName);
                type.ActivityTypeEnabled = true;
                types.Set(type);
            }

            var logged = new Dictionary<bool, List<string>>();
            foreach (bool cdpEnabled in new[] { false, true })
            {
                var activities = new SearchActivityLoggerTests.RecordingActivities();
                using var provider = SearchActivityLoggerTests.CreateServices(activities, types, pages, cdpEnabled);
                var logger = SearchActivityLogger.Create(provider);
                logger.LogSearch("products", "coffee", 3);
                logger.LogSearch("products", "coffee", 0);
                logger.LogClick(Guid.NewGuid(), 1, "coffee", "Grinder");
                logged[cdpEnabled] = [.. activities.Logged.Select(a => a.Code)];
            }

            Assert.Equal([SuiteActivityTypes.Search, SuiteActivityTypes.Search, SuiteActivityTypes.SearchNoResults, SuiteActivityTypes.ResultClick], logged[false]);
            Assert.Empty(logged[true]);
        }
        finally
        {
            foreach (var (codeName, enabled) in original)
            {
                var type = types.Get(codeName);
                type.ActivityTypeEnabled = enabled;
                types.Set(type);
            }
        }
    }

    [DatabaseFact]
    public void RuleInfo_RoundTripsThroughToDefinition()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        var rules = services.GetRequiredService<IInfoProvider<RuleInfo>>();
        Execute("DELETE FROM LuceneSuite_Rule WHERE IndexName = 'rule-test'");
        var pinned = Guid.NewGuid();
        var rule = new RuleInfo
        {
            IndexName = "rule-test",
            DisplayName = "Pin the grinder guide",
            Priority = 2,
            PublishedFromUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Conditions = """[{"anchoring":"contains","pattern":"Coffee Grinder"}]""",
            Actions = $$"""{"pins":[{"itemGuid":"{{pinned}}","position":1}]}""",
        };

        rules.Set(rule);
        var stored = rules.Get().WhereEquals(nameof(RuleInfo.RuleID), rule.RuleID).First();
        var result = stored.ToDefinition();

        Assert.NotEqual(Guid.Empty, stored.RuleGuid);
        Assert.Null(stored.Description);
        Assert.Null(stored.PublishedUntilUtc);
        Assert.Empty(result.Errors);
        var definition = Assert.IsType<RuleDefinition>(result.Definition);
        Assert.Equal((rule.RuleID, "rule-test", 2), (definition.Id, definition.IndexName, definition.Priority));
        Assert.Equal(new Publication(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), null), definition.Publication);
        Assert.Equal(DateTimeKind.Utc, definition.Publication.FromUtc!.Value.Kind);
        Assert.Equal("coffee grinder", Assert.Single(Assert.Single(definition.Groups).Conditions).Pattern);
        Assert.Equal(new RulePin(pinned, 1), Assert.Single(definition.Actions.Pins));
        Execute("DELETE FROM LuceneSuite_Rule WHERE IndexName = 'rule-test'");
    }

    [DatabaseFact]
    public void StoredRuleWithInvalidJson_YieldsErrors_NotAnException()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        var rules = services.GetRequiredService<IInfoProvider<RuleInfo>>();
        Execute("DELETE FROM LuceneSuite_Rule WHERE IndexName = 'rule-test'");
        Execute(
            """
            INSERT INTO LuceneSuite_Rule (RuleGuid, IndexName, DisplayName, PublishedFromUtc, Priority, Conditions, Actions, LastModified)
            VALUES (NEWID(), 'rule-test', 'Hand-edited', '1970-01-01', 1, '[]', '{"pins":[{"itemGuid":', SYSUTCDATETIME())
            """);

        var stored = rules.Get().WhereEquals(nameof(RuleInfo.IndexName), "rule-test").First();
        var result = stored.ToDefinition();

        Assert.Null(result.Definition);
        Assert.Equal("actions", Assert.Single(result.Errors).Path);
        Execute("DELETE FROM LuceneSuite_Rule WHERE IndexName = 'rule-test'");
    }

    [DatabaseFact]
    public void SearchDaily_RejectsADuplicateDayIndexAndQuery()
    {
        CreateInstaller(KenticoServices.Value).Install();
        Execute("DELETE FROM LuceneSuite_SearchDaily WHERE IndexName = 'unique-test'");
        const string insert =
            """
            INSERT INTO LuceneSuite_SearchDaily (Day, IndexName, QueryText, Searches, ZeroResultSearches, SubmittedSearches, ClickedSearches, Clicks, ClickPositionSum, ConvertedSearches, Conversions, SessionCount,
                LatencyBucket0, LatencyBucket1, LatencyBucket2, LatencyBucket3, LatencyBucket4, LatencyBucket5, LatencyBucket6, LatencyBucket7, LatencyBucket8, LatencyBucket9)
            VALUES ('2026-10-09', 'unique-test', 'coffee', 1, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0)
            """;
        Execute(insert);

        Assert.Throws<SqlException>(() => Execute(insert));
        Execute("DELETE FROM LuceneSuite_SearchDaily WHERE IndexName = 'unique-test'");
    }

    [DatabaseFact]
    public void Version13Database_UpgradesToVersion14_MakingHitsAndLatencyNullable_LeavingVersion13DataUntouched()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        Assert.True(AnalyticsModuleInstaller.Version >= 14);

        // Put SearchEvent back in its version 13 shape: ResultCount and LatencyMs required in both the table and the class definition.
        var form = new FormInfo(ClassDefinition(SearchEventInfo.CLASS_NAME));
        foreach (string column in HitAndLatencyColumns)
        {
            var field = form.GetFormField(column);
            field.AllowEmpty = false;
            form.UpdateFormField(column, field);
        }

        Execute(
            """
            DELETE FROM LuceneSuite_SearchEvent WHERE IndexName = 'upgrade-test' OR ResultCount IS NULL OR LatencyMs IS NULL;
            ALTER TABLE LuceneSuite_SearchEvent ALTER COLUMN ResultCount int NOT NULL;
            ALTER TABLE LuceneSuite_SearchEvent ALTER COLUMN LatencyMs int NOT NULL;
            INSERT INTO LuceneSuite_SearchEvent (SearchId, Sequence, ReceivedUtc, IndexName, QueryText, Page, PageSize, FacetFilterCount, ResultCount, LatencyMs, IsSubmit, Origin)
            VALUES (NEWID(), 1, SYSUTCDATETIME(), 'upgrade-test', 'kept', 1, 10, 0, 7, 31, 0, 1);
            """);
        using (var connection = Open())
        using (var command = new SqlCommand("UPDATE CMS_Class SET ClassFormDefinition = @definition WHERE ClassName = @className", connection))
        {
            command.Parameters.AddWithValue("@definition", form.GetXmlDefinition());
            command.Parameters.AddWithValue("@className", SearchEventInfo.CLASS_NAME);
            command.ExecuteNonQuery();
        }

        ClassStructureInfo.Remove(SearchEventInfo.CLASS_NAME, false);
        ProviderHelper.ClearHashtables(DataClassInfo.OBJECT_TYPE, false);
        SetInstalledVersion(13);
        Assert.Equal(0, NullableHitAndLatencyColumns());
        string[] others = [SearchInteractionInfo.CLASS_NAME, SearchDailyInfo.CLASS_NAME, RuleInfo.CLASS_NAME, SynonymInfo.CLASS_NAME, BlockedSuggestionInfo.CLASS_NAME, ItemDailyInfo.CLASS_NAME, StopwordSetInfo.CLASS_NAME, IndexSettingsInfo.CLASS_NAME];
        string[] definitions = others.Select(ClassDefinition).ToArray();

        CreateInstaller(services).Install();
        string upgraded = ClassDefinition(SearchEventInfo.CLASS_NAME);
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(definitions, others.Select(ClassDefinition).ToArray());
        Assert.Equal(upgraded, ClassDefinition(SearchEventInfo.CLASS_NAME));
        Assert.Equal(2, NullableHitAndLatencyColumns());
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchEvent WHERE IndexName = 'upgrade-test' AND QueryText = 'kept' AND ResultCount = 7 AND LatencyMs = 31"));
        Execute("DELETE FROM LuceneSuite_SearchEvent WHERE IndexName = 'upgrade-test';");
    }

    [DatabaseFact]
    public void Version14Database_UpgradesToVersion15_AddingNullableEndpoints_AndReplacingTheDailyKeys()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        Assert.True(AnalyticsModuleInstaller.Version >= 15);

        // Put the three classes back in their version 14 shape: no Endpoint column or field, and the daily keys without it.
        RemoveColumnAndRestoreKeys(nameof(SearchEventInfo.Endpoint), "Day, IndexName, QueryText", "Day, IndexName, ItemGuid", AnalyticsModuleInstaller.LegacyDailyKeyIndexName, AnalyticsModuleInstaller.LegacyItemDailyKeyIndexName);
        SetInstalledVersion(14);
        Execute(
            $"""
            DELETE FROM LuceneSuite_SearchEvent WHERE IndexName = 'upgrade-test';
            DELETE FROM LuceneSuite_SearchDaily WHERE IndexName = 'upgrade-test';
            DELETE FROM LuceneSuite_ItemDaily WHERE IndexName = 'upgrade-test';
            INSERT INTO LuceneSuite_SearchEvent (SearchId, Sequence, ReceivedUtc, IndexName, QueryText, Page, PageSize, FacetFilterCount, ResultCount, LatencyMs, IsSubmit, Origin)
            VALUES (NEWID(), 1, SYSUTCDATETIME(), 'upgrade-test', 'kept', 1, 10, 0, 7, 31, 0, 1);
            {DailyInsert(null)}
            {ItemInsert(null)}
            """);

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(0, Scalar(
            $"""
            SELECT COUNT(*) FROM sys.indexes
            WHERE name IN ('{AnalyticsModuleInstaller.LegacyDailyKeyIndexName}', '{AnalyticsModuleInstaller.LegacyItemDailyKeyIndexName}')
            """));
        Assert.Equal(
            ["LuceneSuite_ItemDaily:nvarchar:200:1", "LuceneSuite_SearchDaily:nvarchar:200:1", "LuceneSuite_SearchEvent:nvarchar:200:1"],
            Strings(
                """
                SELECT OBJECT_NAME(c.object_id) + ':' + t.name + ':' + CAST(c.max_length AS nvarchar(10)) + ':' + CAST(c.is_nullable AS nvarchar(1))
                FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
                WHERE c.name = 'Endpoint' AND c.object_id IN (OBJECT_ID('LuceneSuite_SearchEvent'), OBJECT_ID('LuceneSuite_SearchDaily'), OBJECT_ID('LuceneSuite_ItemDaily'))
                ORDER BY 1
                """));
        foreach (string table in new[] { "LuceneSuite_SearchEvent", "LuceneSuite_SearchDaily", "LuceneSuite_ItemDaily" })
        {
            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM {table} WHERE IndexName = 'upgrade-test' AND Endpoint IS NULL"));
        }

        // A second source's row of the same day, index and query or item is no longer a duplicate key.
        Execute(DailyInsert("'/api/store'") + ItemInsert("'/api/store'"));
        Assert.Equal(2, Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchDaily WHERE IndexName = 'upgrade-test'"));
        Assert.Equal(2, Scalar("SELECT COUNT(*) FROM LuceneSuite_ItemDaily WHERE IndexName = 'upgrade-test'"));
        Execute(
            """
            DELETE FROM LuceneSuite_SearchEvent WHERE IndexName = 'upgrade-test';
            DELETE FROM LuceneSuite_SearchDaily WHERE IndexName = 'upgrade-test';
            DELETE FROM LuceneSuite_ItemDaily WHERE IndexName = 'upgrade-test';
            """);
    }

    [DatabaseFact]
    public void Version16DatabaseWithRows_UpgradesToVersion17_AddingNullableLanguages_AndReplacingTheDailyKeys()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        Assert.True(AnalyticsModuleInstaller.Version >= 17);

        // Put the three classes back in their version 16 shape: no LanguageName column or field, and the daily keys with the endpoint but no language.
        RemoveColumnAndRestoreKeys(
            nameof(SearchEventInfo.LanguageName),
            "Day, IndexName, Endpoint, QueryText",
            "Day, IndexName, Endpoint, ItemGuid",
            AnalyticsModuleInstaller.EndpointDailyKeyIndexName,
            AnalyticsModuleInstaller.EndpointItemDailyKeyIndexName);
        SetInstalledVersion(16);
        Execute(
            $"""
            DELETE FROM LuceneSuite_SearchEvent WHERE IndexName = 'upgrade-test';
            DELETE FROM LuceneSuite_SearchDaily WHERE IndexName = 'upgrade-test';
            DELETE FROM LuceneSuite_ItemDaily WHERE IndexName = 'upgrade-test';
            INSERT INTO LuceneSuite_SearchEvent (SearchId, Sequence, ReceivedUtc, IndexName, QueryText, Page, PageSize, FacetFilterCount, ResultCount, LatencyMs, IsSubmit, Origin, Endpoint)
            VALUES (NEWID(), 1, SYSUTCDATETIME(), 'upgrade-test', 'kept', 1, 10, 0, 7, 31, 0, 1, '/api/store');
            {DailyInsert(null)}
            {DailyInsert("'/api/store'")}
            {ItemInsert(null)}
            {ItemInsert("'/api/store'")}
            """);

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(0, Scalar(
            $"""
            SELECT COUNT(*) FROM sys.indexes
            WHERE name IN ('{AnalyticsModuleInstaller.EndpointDailyKeyIndexName}', '{AnalyticsModuleInstaller.EndpointItemDailyKeyIndexName}')
            """));
        Assert.Equal(
            ["LuceneSuite_ItemDaily:nvarchar:400:1", "LuceneSuite_SearchDaily:nvarchar:400:1", "LuceneSuite_SearchEvent:nvarchar:400:1"],
            Strings(
                """
                SELECT OBJECT_NAME(c.object_id) + ':' + t.name + ':' + CAST(c.max_length AS nvarchar(10)) + ':' + CAST(c.is_nullable AS nvarchar(1))
                FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
                WHERE c.name = 'LanguageName' AND c.object_id IN (OBJECT_ID('LuceneSuite_SearchEvent'), OBJECT_ID('LuceneSuite_SearchDaily'), OBJECT_ID('LuceneSuite_ItemDaily'))
                ORDER BY 1
                """));
        // Every row is kept, with its endpoint and without a language.
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchEvent WHERE IndexName = 'upgrade-test' AND Endpoint = '/api/store' AND LanguageName IS NULL"));
        foreach (string table in new[] { "LuceneSuite_SearchDaily", "LuceneSuite_ItemDaily" })
        {
            Assert.Equal(2, Scalar($"SELECT COUNT(*) FROM {table} WHERE IndexName = 'upgrade-test' AND LanguageName IS NULL"));
        }

        // The same day, index, source and query or item in a second language is no longer a duplicate key; in the same language it still is.
        Execute(DailyInsert("'/api/store'", "'de'") + ItemInsert("'/api/store'", "'de'"));
        Assert.Equal(3, Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchDaily WHERE IndexName = 'upgrade-test'"));
        Assert.Equal(3, Scalar("SELECT COUNT(*) FROM LuceneSuite_ItemDaily WHERE IndexName = 'upgrade-test'"));
        Assert.Throws<SqlException>(() => Execute(DailyInsert("'/api/store'", "'DE'")));
        Execute(
            """
            DELETE FROM LuceneSuite_SearchEvent WHERE IndexName = 'upgrade-test';
            DELETE FROM LuceneSuite_SearchDaily WHERE IndexName = 'upgrade-test';
            DELETE FROM LuceneSuite_ItemDaily WHERE IndexName = 'upgrade-test';
            """);
    }

    /// <summary>
    /// Drops <paramref name="column"/> from the SearchEvent, SearchDaily and ItemDaily tables and class definitions, and replaces the current daily
    /// unique keys with the older keys given, as an installation from before the column was added had them.
    /// </summary>
    /// <param name="column">The column to remove.</param>
    /// <param name="dailyColumns">The older SearchDaily key's columns.</param>
    /// <param name="itemColumns">The older ItemDaily key's columns.</param>
    /// <param name="dailyKey">The older SearchDaily key's name.</param>
    /// <param name="itemKey">The older ItemDaily key's name.</param>
    private static void RemoveColumnAndRestoreKeys(string column, string dailyColumns, string itemColumns, string dailyKey, string itemKey)
    {
        foreach (var (className, newKey, oldKey, keyColumns) in new (string, string?, string?, string?)[]
        {
            (SearchEventInfo.CLASS_NAME, null, null, null),
            (SearchDailyInfo.CLASS_NAME, AnalyticsModuleInstaller.DailyKeyIndexName, dailyKey, dailyColumns),
            (ItemDailyInfo.CLASS_NAME, AnalyticsModuleInstaller.ItemDailyKeyIndexName, itemKey, itemColumns),
        })
        {
            string table = className.Replace('.', '_');
            var form = new FormInfo(ClassDefinition(className));
            form.RemoveFormField(column);
            Execute(
                (newKey is null ? string.Empty : $"DROP INDEX [{newKey}] ON [{table}];") +
                $"ALTER TABLE [{table}] DROP COLUMN [{column}];" +
                (oldKey is null ? string.Empty : $"CREATE UNIQUE INDEX [{oldKey}] ON [{table}] ({keyColumns});"));
            using (var connection = Open())
            using (var command = new SqlCommand("UPDATE CMS_Class SET ClassFormDefinition = @definition WHERE ClassName = @className", connection))
            {
                command.Parameters.AddWithValue("@definition", form.GetXmlDefinition());
                command.Parameters.AddWithValue("@className", className);
                command.ExecuteNonQuery();
            }

            ClassStructureInfo.Remove(className, false);
        }

        ProviderHelper.ClearHashtables(DataClassInfo.OBJECT_TYPE, false);
    }

    /// <summary>An INSERT of one 'upgrade-test' SearchDaily row; <paramref name="endpoint"/> and <paramref name="languageName"/> are SQL literals, or null to leave the column out.</summary>
    private static string DailyInsert(string? endpoint, string? languageName = null) =>
        $"""
        INSERT INTO LuceneSuite_SearchDaily (Day, IndexName, QueryText, Searches, ZeroResultSearches, SubmittedSearches, ClickedSearches, Clicks, ClickPositionSum, ConvertedSearches, Conversions, SessionCount,
            LatencyBucket0, LatencyBucket1, LatencyBucket2, LatencyBucket3, LatencyBucket4, LatencyBucket5, LatencyBucket6, LatencyBucket7, LatencyBucket8, LatencyBucket9{Columns(endpoint, languageName)})
        VALUES ('2026-12-01', 'upgrade-test', 'kept', 5, 1, 2, 0, 0, 0, 0, 0, 0, 5, 0, 0, 0, 0, 0, 0, 0, 0, 0{Values(endpoint, languageName)});
        """;

    /// <summary>An INSERT of one 'upgrade-test' ItemDaily row; <paramref name="endpoint"/> and <paramref name="languageName"/> are SQL literals, or null to leave the column out.</summary>
    private static string ItemInsert(string? endpoint, string? languageName = null) =>
        $"""
        INSERT INTO LuceneSuite_ItemDaily (Day, IndexName, ItemGuid, ClickedSearches, ClickPositionSum, Conversions{Columns(endpoint, languageName)})
        VALUES ('2026-12-01', 'upgrade-test', '00000000-0000-0000-0000-000000000001', 1, 1, 0{Values(endpoint, languageName)});
        """;

    /// <summary>The column list tail naming the given optional columns.</summary>
    private static string Columns(string? endpoint, string? languageName) =>
        (endpoint is null ? "" : ", Endpoint") + (languageName is null ? "" : ", LanguageName");

    /// <summary>The value list tail holding the given optional literals.</summary>
    private static string Values(string? endpoint, string? languageName) =>
        (endpoint is null ? "" : ", " + endpoint) + (languageName is null ? "" : ", " + languageName);

    private static readonly string[] HitAndLatencyColumns = [nameof(SearchEventInfo.ResultCount), nameof(SearchEventInfo.LatencyMs)];

    /// <summary>How many of SearchEvent's ResultCount and LatencyMs columns allow NULL.</summary>
    private static int NullableHitAndLatencyColumns() => Scalar(
        """
        SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS
        WHERE TABLE_NAME = 'LuceneSuite_SearchEvent' AND COLUMN_NAME IN ('ResultCount', 'LatencyMs') AND IS_NULLABLE = 'YES'
        """);

    [DatabaseFact]
    public void Version15Database_UpgradesToVersion16_CreatingSearchDefinition_LeavingVersion15ObjectsUntouched()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        string[] kept = [SearchEventInfo.CLASS_NAME, SearchInteractionInfo.CLASS_NAME, SearchDailyInfo.CLASS_NAME, RuleInfo.CLASS_NAME, SynonymInfo.CLASS_NAME, BlockedSuggestionInfo.CLASS_NAME, ItemDailyInfo.CLASS_NAME, StopwordSetInfo.CLASS_NAME, IndexSettingsInfo.CLASS_NAME];
        RemoveSuiteObjects(keep: kept);
        SetInstalledVersion(15);
        string[] definitions = kept.Select(ClassDefinition).ToArray();

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(definitions, kept.Select(ClassDefinition).ToArray());
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_Class WHERE ClassName = '{SearchDefinitionInfo.CLASS_NAME}' AND ClassDisplayName = 'Lucene Suite search definition'"));
        Assert.Equal(
            "Definition:nvarchar,IndexName:nvarchar,LastModified:datetime2,SearchDefinitionGuid:uniqueidentifier,SearchDefinitionID:int,SearchName:nvarchar",
            string.Join(',', Strings(
                """
                SELECT c.name + ':' + t.name FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
                WHERE c.object_id = OBJECT_ID('LuceneSuite_SearchDefinition') AND c.is_nullable = 0 ORDER BY c.name
                """)));
        Assert.True(SearchDefinitionInfo.TYPEINFO.ContinuousIntegrationSettings.Enabled);
        Assert.True(SearchDefinitionInfo.TYPEINFO.LogEvents);
        Assert.True(SearchDefinitionInfo.TYPEINFO.TouchCacheDependencies);
    }

    // Bug: the upgrade touches the version 17 classes or their rows, the unique key lets one text in twice for every language, or a second
    // start alters the new class or loses its rows.
    [DatabaseFact]
    public void Version17DatabaseWithRows_UpgradesToVersion18_CreatingCuratedSuggestion_AndASecondStartChangesNothing()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        Assert.True(AnalyticsModuleInstaller.Version >= 18);
        string[] kept = [SearchEventInfo.CLASS_NAME, SearchInteractionInfo.CLASS_NAME, SearchDailyInfo.CLASS_NAME, RuleInfo.CLASS_NAME, SynonymInfo.CLASS_NAME, BlockedSuggestionInfo.CLASS_NAME, ItemDailyInfo.CLASS_NAME, StopwordSetInfo.CLASS_NAME, IndexSettingsInfo.CLASS_NAME, SearchDefinitionInfo.CLASS_NAME];
        RemoveSuiteObjects(keep: kept);
        SetInstalledVersion(17);
        Execute(
            $"""
            DELETE FROM LuceneSuite_SearchDaily WHERE IndexName = 'upgrade-test';
            DELETE FROM LuceneSuite_BlockedSuggestion WHERE IndexName = 'upgrade-test';
            {DailyInsert("'/api/store'", "'de'")}
            INSERT INTO LuceneSuite_BlockedSuggestion (BlockedSuggestionGuid, IndexName, Text, MatchKey, MatchMode, LastModified)
            VALUES (NEWID(), 'upgrade-test', 'Kept', 'kept', 'exact', SYSUTCDATETIME());
            """);
        string[] definitions = kept.Select(ClassDefinition).ToArray();

        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(definitions, kept.Select(ClassDefinition).ToArray());
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchDaily WHERE IndexName = 'upgrade-test' AND LanguageName = 'de' AND Endpoint = '/api/store'"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM LuceneSuite_BlockedSuggestion WHERE IndexName = 'upgrade-test' AND MatchKey = 'kept'"));
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_Class WHERE ClassName = '{CuratedSuggestionInfo.CLASS_NAME}' AND ClassDisplayName = 'Lucene Suite curated suggestion'"));
        Assert.Equal(
            "CuratedSuggestionGuid:uniqueidentifier:0,CuratedSuggestionID:int:0,IndexName:nvarchar:0,LanguageName:nvarchar:1,LastModified:datetime2:0,MatchKey:nvarchar:0,PublishedFromUtc:datetime2:1,PublishedUntilUtc:datetime2:1,SortOrder:int:0,Text:nvarchar:0",
            string.Join(',', Strings(
                """
                SELECT c.name + ':' + t.name + ':' + CAST(c.is_nullable AS nvarchar(1)) FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
                WHERE c.object_id = OBJECT_ID('LuceneSuite_CuratedSuggestion') ORDER BY c.name COLLATE Latin1_General_BIN
                """)));
        Assert.True(CuratedSuggestionInfo.TYPEINFO.ContinuousIntegrationSettings.Enabled);
        Assert.True(CuratedSuggestionInfo.TYPEINFO.LogEvents);
        Assert.True(CuratedSuggestionInfo.TYPEINFO.TouchCacheDependencies);

        // One text once per language and once for every language; a second row for every language, or for the same language, is refused.
        Execute(CuratedInsert(null) + CuratedInsert("'de'") + CuratedInsert("'en'"));
        Assert.Throws<SqlException>(() => Execute(CuratedInsert(null)));
        Assert.Throws<SqlException>(() => Execute(CuratedInsert("'DE'")));
        string curatedDefinition = ClassDefinition(CuratedSuggestionInfo.CLASS_NAME);

        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(curatedDefinition, ClassDefinition(CuratedSuggestionInfo.CLASS_NAME));
        Assert.Equal(3, Scalar("SELECT COUNT(*) FROM LuceneSuite_CuratedSuggestion WHERE IndexName = 'upgrade-test'"));
        Execute(
            """
            DELETE FROM LuceneSuite_SearchDaily WHERE IndexName = 'upgrade-test';
            DELETE FROM LuceneSuite_BlockedSuggestion WHERE IndexName = 'upgrade-test';
            DELETE FROM LuceneSuite_CuratedSuggestion WHERE IndexName = 'upgrade-test';
            """);
    }

    /// <summary>An INSERT of the curated suggestion 'Kept' on 'upgrade-test'; <paramref name="languageName"/> is a SQL literal, or null for every language.</summary>
    private static string CuratedInsert(string? languageName) =>
        $"""
        INSERT INTO LuceneSuite_CuratedSuggestion (CuratedSuggestionGuid, IndexName, LanguageName, Text, MatchKey, PublishedFromUtc, SortOrder, LastModified)
        VALUES (NEWID(), 'upgrade-test', {languageName ?? "NULL"}, 'Kept', 'kept', '1970-01-01', 1, SYSUTCDATETIME());
        """;

    // Bug: a version 18 database holding one GUID twice keeps both rules (or the unique key fails to install and the start fails), the rule
    // kept is not the latest edit, or nobody is told which rules were removed.
    [DatabaseFact]
    public void Version18DatabaseWithADuplicateRuleGuid_UpgradesToVersion19_KeepingTheLatestEdit_AndRefusingAnotherDuplicate()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        Assert.True(AnalyticsModuleInstaller.Version >= 19);
        Execute(
            $"""
            DELETE FROM LuceneSuite_Rule WHERE IndexName = 'upgrade-test';
            DROP INDEX IF EXISTS [{AnalyticsModuleInstaller.RuleGuidIndexName}] ON [LuceneSuite_Rule];
            """);
        SetInstalledVersion(18);
        var guid = Guid.NewGuid();
        string Insert(string name, string lastModified) =>
            $$"""
            INSERT INTO LuceneSuite_Rule (RuleGuid, IndexName, DisplayName, PublishedFromUtc, Priority, Conditions, Actions, LastModified)
            VALUES ('{{guid}}', 'upgrade-test', '{{name}}', '1970-01-01', 1, '[]', '{"hides":[]}', '{{lastModified}}');
            """;

        // The second row is the latest edit; the third was saved last but edited before it.
        Execute(Insert("Old", "2026-01-01") + Insert("Edited", "2026-03-01") + Insert("Stale", "2026-02-01"));
        int[] ids = [.. Strings($"SELECT CAST(RuleID AS nvarchar(20)) FROM LuceneSuite_Rule WHERE RuleGuid = '{guid}' ORDER BY RuleID").Select(int.Parse)];
        var logger = new RecordingLogger();

        CreateInstaller(services, logger).Install();

        Assert.Equal(ids[1], Scalar($"SELECT RuleID FROM LuceneSuite_Rule WHERE RuleGuid = '{guid}'"));
        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("removed 2 rules", StringComparison.Ordinal)).Message;
        Assert.Contains($"{ids[0]} ({guid})", warning, StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"{ids[2]} ({guid})", warning, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Stale", warning, StringComparison.Ordinal);
        Assert.Throws<SqlException>(() => Execute(Insert("Again", "2026-04-01")));
        Execute("DELETE FROM LuceneSuite_Rule WHERE IndexName = 'upgrade-test'");
    }

    // Bug: a version 22 database keeps visitor context rules the engine no longer reads (they never fire), the rewrite changes their group names,
    // or it rewrites (and so marks as changed in CI/CD) rules without one.
    [DatabaseFact]
    public void Version22DatabaseWithAVisitorContextRule_UpgradesToVersion23_AsAContactGroupRule_LeavingOtherRulesAsStored()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        Assert.True(AnalyticsModuleInstaller.Version >= 23);
        Execute("DELETE FROM LuceneSuite_Rule WHERE IndexName = 'upgrade-test'");
        SetInstalledVersion(22);
        const string visitor = """{"match":"any","groups":[{"match":"all","conditions":[{"type":"LuceneSuite.QueryText","properties":{"anchoring":"is","pattern":"tea"}},{"type":"LuceneSuite.VisitorContext","properties":{"contexts":["vip","Gold Club's"]}}]}]}""";
        const string grouped = """{"match":"any","groups":[{"match":"all","conditions":[{"type":"LuceneSuite.QueryText", "properties":{"anchoring":"is","pattern":"LuceneSuite.VisitorContext"}}]}]}""";
        const string legacy = """[{"anchoring":"is","pattern":"tea","facets":[],"contexts":["vip"]}]""";
        string Insert(string name, string conditions) =>
            $$"""
            INSERT INTO LuceneSuite_Rule (RuleGuid, IndexName, DisplayName, PublishedFromUtc, Priority, Conditions, Actions, LastModified)
            VALUES (NEWID(), 'upgrade-test', '{{name}}', '1970-01-01', 1, '{{conditions.Replace("'", "''")}}', '{"hides":[]}', '2026-01-01');
            """;
        Execute(Insert("Visitor", visitor) + Insert("Grouped", grouped) + Insert("Legacy", legacy));
        string Conditions(string name) => Strings($"SELECT Conditions FROM LuceneSuite_Rule WHERE IndexName = 'upgrade-test' AND DisplayName = '{name}'").Single();

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        Assert.Equal(
            """{"match":"any","groups":[{"match":"all","conditions":[{"type":"LuceneSuite.QueryText","properties":{"anchoring":"is","pattern":"tea"}},{"type":"LuceneSuite.ContactGroup","properties":{"contactGroups":["vip","Gold Club's"]}}]}]}""",
            Conditions("Visitor"));
        Assert.Equal(grouped, Conditions("Grouped"));
        Assert.Equal(legacy, Conditions("Legacy"));
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_SettingsKey WHERE KeyName = '{AnalyticsModuleInstaller.VersionKeyName}' AND KeyValue = '{AnalyticsModuleInstaller.Version}'"));
        Execute("DELETE FROM LuceneSuite_Rule WHERE IndexName = 'upgrade-test'");
    }

    // Bug: a version 19 database gets no test tables, or the database lets two tests run on one index at once (two instances starting tests,
    // or a CI/CD restore), or lets a test hold one variant key twice.
    [DatabaseFact]
    public void Version19Database_UpgradesToVersion20_CreatingTests_AndRefusingASecondRunningTestOnAnIndex()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        Assert.True(AnalyticsModuleInstaller.Version >= 20);
        string[] kept = [SearchEventInfo.CLASS_NAME, SearchInteractionInfo.CLASS_NAME, SearchDailyInfo.CLASS_NAME, RuleInfo.CLASS_NAME, SynonymInfo.CLASS_NAME, BlockedSuggestionInfo.CLASS_NAME, ItemDailyInfo.CLASS_NAME, StopwordSetInfo.CLASS_NAME, IndexSettingsInfo.CLASS_NAME, SearchDefinitionInfo.CLASS_NAME, CuratedSuggestionInfo.CLASS_NAME];
        RemoveSuiteObjects(keep: kept);
        SetInstalledVersion(19);
        string[] definitions = kept.Select(ClassDefinition).ToArray();

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(definitions, kept.Select(ClassDefinition).ToArray());
        Assert.Equal(
            "AppliedVariantKey:nvarchar:1,Description:nvarchar:1,DisplayName:nvarchar:0,IndexName:nvarchar:0,LastModified:datetime2:0,StartedUtc:datetime2:1,Status:nvarchar:0,StoppedUtc:datetime2:1,TestGuid:uniqueidentifier:0,TestID:int:0",
            string.Join(',', Columns("LuceneSuite_Test")));
        Assert.Equal(
            "Changes:nvarchar:1,DisplayName:nvarchar:0,LastModified:datetime2:0,TestID:int:0,TrafficPercent:int:0,VariantID:int:0,VariantKey:nvarchar:0",
            string.Join(',', Columns("LuceneSuite_TestVariant")));
        Assert.True(TestInfo.TYPEINFO.ContinuousIntegrationSettings.Enabled);
        Assert.True(TestVariantInfo.TYPEINFO.TouchCacheDependencies);

        string Test(string status) =>
            $"""
            INSERT INTO LuceneSuite_Test (TestGuid, IndexName, DisplayName, Status, LastModified) VALUES (NEWID(), 'upgrade-test', 'T', '{status}', SYSUTCDATETIME());
            """;

        // Any number of drafts and ended tests, but one running test per index; another index may run its own.
        Execute(Test("Running") + Test("Draft") + Test("Draft") + Test("Stopped") + Test("Applied"));
        Assert.Throws<SqlException>(() => Execute(Test("Running")));
        Assert.Throws<SqlException>(() => Execute("UPDATE LuceneSuite_Test SET Status = 'Running' WHERE IndexName = 'upgrade-test' AND Status = 'Draft'"));
        Execute(Test("Running").Replace("'upgrade-test'", "'upgrade-test-2'", StringComparison.Ordinal));

        int testId = Scalar("SELECT TestID FROM LuceneSuite_Test WHERE IndexName = 'upgrade-test' AND Status = 'Running'");
        string Variant(string key) =>
            $"""
            INSERT INTO LuceneSuite_TestVariant (TestID, VariantKey, DisplayName, TrafficPercent, LastModified) VALUES ({testId}, '{key}', 'V', 50, SYSUTCDATETIME());
            """;
        Execute(Variant("control") + Variant("b"));
        Assert.Throws<SqlException>(() => Execute(Variant("b")));
        Assert.Throws<SqlException>(() => Execute($"INSERT INTO LuceneSuite_Test (TestGuid, IndexName, DisplayName, Status, LastModified) SELECT TestGuid, 'upgrade-test', 'T', 'Draft', SYSUTCDATETIME() FROM LuceneSuite_Test WHERE TestID = {testId}"));
        Execute("DELETE v FROM LuceneSuite_TestVariant v JOIN LuceneSuite_Test t ON t.TestID = v.TestID WHERE t.IndexName LIKE 'upgrade-test%'; DELETE FROM LuceneSuite_Test WHERE IndexName LIKE 'upgrade-test%'");
    }

    /// <summary>The keys of the version 20 and 21 test classes, which every upgrade from an older version creates.</summary>
    private static readonly string[] TestKeys =
        [AnalyticsModuleInstaller.TestGuidIndexName, AnalyticsModuleInstaller.RunningTestIndexName, AnalyticsModuleInstaller.TestVariantKeyIndexName, AnalyticsModuleInstaller.TestDailyKeyIndexName];

    // Bug: a version 20 database keeps searches without the variant columns (every capture fails), gets them as required columns (every search
    // outside a test fails), loses its search rows, gets no TestDaily table, or lets one day count a variant twice.
    [DatabaseFact]
    public void Version20Database_UpgradesToVersion21_AddingNullableVariantColumns_AndTestDaily()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        Assert.True(AnalyticsModuleInstaller.Version >= 21);
        string[] kept = [SearchEventInfo.CLASS_NAME, SearchInteractionInfo.CLASS_NAME, SearchDailyInfo.CLASS_NAME, RuleInfo.CLASS_NAME, SynonymInfo.CLASS_NAME, BlockedSuggestionInfo.CLASS_NAME, ItemDailyInfo.CLASS_NAME, StopwordSetInfo.CLASS_NAME, IndexSettingsInfo.CLASS_NAME, SearchDefinitionInfo.CLASS_NAME, CuratedSuggestionInfo.CLASS_NAME, TestInfo.CLASS_NAME, TestVariantInfo.CLASS_NAME];
        RemoveSuiteObjects(keep: kept);
        DropColumns(SearchEventInfo.CLASS_NAME, nameof(SearchEventInfo.TestGuid), nameof(SearchEventInfo.VariantKey));
        SetInstalledVersion(20);
        Execute(
            """
            DELETE FROM LuceneSuite_SearchEvent WHERE IndexName = 'upgrade-test';
            INSERT INTO LuceneSuite_SearchEvent (SearchId, Sequence, ReceivedUtc, IndexName, QueryText, Page, PageSize, FacetFilterCount, ResultCount, LatencyMs, IsSubmit, Origin)
            VALUES (NEWID(), 1, SYSUTCDATETIME(), 'upgrade-test', 'kept', 1, 10, 0, 7, 31, 0, 1);
            """);

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchEvent WHERE IndexName = 'upgrade-test' AND QueryText = 'kept' AND TestGuid IS NULL AND VariantKey IS NULL"));
        Assert.Equal(
            ["TestGuid:uniqueidentifier:1", "VariantKey:nvarchar:1"],
            Columns("LuceneSuite_SearchEvent").Where(column => column.StartsWith("TestGuid:", StringComparison.Ordinal) || column.StartsWith("VariantKey:", StringComparison.Ordinal)));
        Assert.Equal(
            "ClickPositionSum:bigint:0,ClickedSearches:int:0,Clicks:int:0,Conversions:int:0,ConvertedSearches:int:0,Day:date:0,IndexName:nvarchar:0,Searches:int:0,SessionCount:int:0,TestDailyID:int:0,TestGuid:uniqueidentifier:0,VariantKey:nvarchar:0,ZeroResultSearches:int:0",
            string.Join(',', Columns("LuceneSuite_TestDaily")));

        string Day(string variant) =>
            $"""
            INSERT INTO LuceneSuite_TestDaily (Day, TestGuid, VariantKey, IndexName, Searches, ZeroResultSearches, ClickedSearches, Clicks, ClickPositionSum, ConvertedSearches, Conversions, SessionCount)
            VALUES ('2030-01-01', '11111111-1111-1111-1111-111111111111', '{variant}', 'upgrade-test', 1, 0, 0, 0, 0, 0, 0, 1);
            """;
        Execute(Day("control") + Day("b"));
        Assert.Throws<SqlException>(() => Execute(Day("b")));
        Execute("DELETE FROM LuceneSuite_SearchEvent WHERE IndexName = 'upgrade-test'; DELETE FROM LuceneSuite_TestDaily WHERE IndexName = 'upgrade-test';");
    }

    [DatabaseFact]
    public void Version21Database_UpgradesToVersion22_AddingTheNullableRankingMethodAndAppliedVariantKey()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        Assert.True(AnalyticsModuleInstaller.Version >= 22);
        DropColumns(IndexSettingsInfo.CLASS_NAME, nameof(IndexSettingsInfo.RankingMethod));
        DropColumns(TestInfo.CLASS_NAME, nameof(TestInfo.AppliedVariantKey));
        SetInstalledVersion(21);
        Execute(
            """
            DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = 'upgrade-test';
            INSERT INTO LuceneSuite_IndexSettings (IndexSettingsGuid, IndexName, SynonymWeight, LastModified) VALUES (NEWID(), 'upgrade-test', 0.5, SYSUTCDATETIME());
            """);

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Contains("RankingMethod:nvarchar:1", Columns("LuceneSuite_IndexSettings"));
        Assert.Contains("AppliedVariantKey:nvarchar:1", Columns("LuceneSuite_Test"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM LuceneSuite_IndexSettings WHERE IndexName = 'upgrade-test' AND SynonymWeight = 0.5 AND RankingMethod IS NULL"));
        Execute("DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = 'upgrade-test'");
    }

    // Bug: a version 25 database gets no natural-language filters column (saving index settings fails), or an existing row is turned on.
    [DatabaseFact]
    public void Version25Database_UpgradesToVersion26_AddingTheNullableNaturalLanguageFilters()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        Assert.True(AnalyticsModuleInstaller.Version >= 26);
        DropColumns(IndexSettingsInfo.CLASS_NAME, nameof(IndexSettingsInfo.NaturalLanguageFilters));
        SetInstalledVersion(25);
        Execute(
            """
            DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = 'upgrade-test';
            INSERT INTO LuceneSuite_IndexSettings (IndexSettingsGuid, IndexName, SynonymWeight, LastModified) VALUES (NEWID(), 'upgrade-test', 0.5, SYSUTCDATETIME());
            """);

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Contains("NaturalLanguageFilters:bit:1", Columns("LuceneSuite_IndexSettings"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM LuceneSuite_IndexSettings WHERE IndexName = 'upgrade-test' AND SynonymWeight = 0.5 AND NaturalLanguageFilters IS NULL"));
        Execute("DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = 'upgrade-test'");
    }

    // Bug: an upgrade drops Enabled and a rule's validity window without publishing what was enabled, so every existing rule, synonym,
    // stopword set and suggestion stops affecting searches; or a disabled one goes live, or an expired rule comes back.
    [DatabaseFact]
    public void EnabledRows_ArePublished_ForTheirOldWindow_WhenEnabledIsRemoved()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        Execute("DELETE FROM LuceneSuite_Rule WHERE IndexName = 'upgrade-test'; DELETE FROM LuceneSuite_Synonym WHERE IndexName = 'upgrade-test';");
        AddLegacyColumns(RuleInfo.CLASS_NAME, ("Enabled", FieldDataType.Boolean, "bit"), ("ValidFromUtc", FieldDataType.DateTime, "datetime2"), ("ValidUntilUtc", FieldDataType.DateTime, "datetime2"));
        AddLegacyColumns(SynonymInfo.CLASS_NAME, ("Enabled", FieldDataType.Boolean, "bit"));
        string Rule(string name, int enabled, string from, string until) =>
            $$"""
            INSERT INTO LuceneSuite_Rule (RuleGuid, IndexName, DisplayName, Enabled, ValidFromUtc, ValidUntilUtc, Priority, Conditions, Actions, LastModified)
            VALUES (NEWID(), 'upgrade-test', '{{name}}', {{enabled}}, {{from}}, {{until}}, 1, '[]', '{"hides":[]}', '2026-03-01');
            """;
        Execute(
            Rule("Always", 1, "NULL", "NULL")
            + Rule("Window", 1, "'2026-04-01'", "'2026-05-01'")
            + Rule("Expired", 1, "NULL", "'2026-02-01'")
            + Rule("Off", 0, "'2026-04-01'", "NULL")
            + """
            INSERT INTO LuceneSuite_Synonym (SynonymGuid, IndexName, Kind, Input, Terms, Enabled, LastModified)
            VALUES (NEWID(), 'upgrade-test', 'twoWay', NULL, '["a","b"]', 1, '2026-03-01'), (NEWID(), 'upgrade-test', 'twoWay', NULL, '["c","d"]', 0, '2026-03-01');
            """);

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        string Window(string table, string where) =>
            Strings($"SELECT CONCAT(CONVERT(varchar(19), PublishedFromUtc, 120), '|', CONVERT(varchar(19), PublishedUntilUtc, 120)) FROM {table} WHERE IndexName = 'upgrade-test' AND {where}").Single();
        Assert.Equal(
            ["2026-03-01 00:00:00|", "2026-04-01 00:00:00|2026-05-01 00:00:00", "2026-01-31 23:59:59|2026-02-01 00:00:00", "|"],
            new[] { "Always", "Window", "Expired", "Off" }.Select(name => Window("LuceneSuite_Rule", $"DisplayName = '{name}'")));
        Assert.Equal(["2026-03-01 00:00:00|", "|"], new[] { "a", "c" }.Select(term => Window("LuceneSuite_Synonym", $"Terms LIKE '[[]\"{term}\"%'")));
        Assert.DoesNotContain(Columns("LuceneSuite_Rule"), column => column.StartsWith("Enabled:") || column.StartsWith("ValidFromUtc:") || column.StartsWith("ValidUntilUtc:"));
        Assert.DoesNotContain(Columns("LuceneSuite_Synonym"), column => column.StartsWith("Enabled:"));
        Execute("DELETE FROM LuceneSuite_Rule WHERE IndexName = 'upgrade-test'; DELETE FROM LuceneSuite_Synonym WHERE IndexName = 'upgrade-test';");
    }

    // Bug: a version 26 database gets no AI review column (saving index settings fails), or an existing row is turned on.
    [DatabaseFact]
    public void Version26Database_UpgradesToVersion27_AddingTheNullableAiReview()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        Assert.True(AnalyticsModuleInstaller.Version >= 27);
        DropColumns(IndexSettingsInfo.CLASS_NAME, nameof(IndexSettingsInfo.AiReview));
        SetInstalledVersion(26);
        Execute(
            """
            DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = 'upgrade-test';
            INSERT INTO LuceneSuite_IndexSettings (IndexSettingsGuid, IndexName, SynonymWeight, LastModified) VALUES (NEWID(), 'upgrade-test', 0.5, SYSUTCDATETIME());
            """);

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Contains("AiReview:bit:1", Columns("LuceneSuite_IndexSettings"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM LuceneSuite_IndexSettings WHERE IndexName = 'upgrade-test' AND SynonymWeight = 0.5 AND AiReview IS NULL"));
        Execute("DELETE FROM LuceneSuite_IndexSettings WHERE IndexName = 'upgrade-test'");
    }

    // Bug: a version 27 database gets no grade table (the Relevance page fails), gets it twice, or without the key that keeps one grade per
    // search and item, one listing row per search, and one per language.
    [DatabaseFact]
    public void Version27Database_UpgradesToVersion28_CreatingTheRelevanceGradeClassWithItsUniqueKey()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        Assert.True(AnalyticsModuleInstaller.Version >= 28);
        string[] kept = [SearchEventInfo.CLASS_NAME, SearchInteractionInfo.CLASS_NAME, SearchDailyInfo.CLASS_NAME, RuleInfo.CLASS_NAME, SynonymInfo.CLASS_NAME, BlockedSuggestionInfo.CLASS_NAME, ItemDailyInfo.CLASS_NAME, StopwordSetInfo.CLASS_NAME, IndexSettingsInfo.CLASS_NAME, SearchDefinitionInfo.CLASS_NAME, CuratedSuggestionInfo.CLASS_NAME, TestInfo.CLASS_NAME, TestVariantInfo.CLASS_NAME, TestDailyInfo.CLASS_NAME, SegmentInfo.CLASS_NAME];
        RemoveSuiteObjects(keep: kept);
        SetInstalledVersion(27);

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_Class WHERE ClassName = '{RelevanceGradeInfo.CLASS_NAME}' AND ClassDisplayName = 'Lucene Suite relevance grade'"));
        Assert.Equal(
            "Grade:int:0,IndexName:nvarchar:0,IsDraft:bit:0,ItemGuid:uniqueidentifier:1,LanguageName:nvarchar:1,LastModified:datetime2:0,QueryText:nvarchar:0,RelevanceGradeGuid:uniqueidentifier:0,RelevanceGradeID:int:0",
            string.Join(',', Columns("LuceneSuite_RelevanceGrade")));
        Assert.True(RelevanceGradeInfo.TYPEINFO.ContinuousIntegrationSettings.Enabled);

        const string item = "'dddddddd-0000-0000-0000-000000000001'";
        Execute(GradeInsert("NULL", "NULL") + GradeInsert("NULL", item) + GradeInsert("'de'", "NULL") + GradeInsert("'de'", item));
        Assert.Throws<SqlException>(() => Execute(GradeInsert("NULL", item)));
        Assert.Throws<SqlException>(() => Execute(GradeInsert("NULL", "NULL")));
        Assert.Throws<SqlException>(() => Execute(GradeInsert("'de'", item)));
        Execute("DELETE FROM LuceneSuite_RelevanceGrade WHERE IndexName = 'upgrade-test'");

        static string GradeInsert(string language, string itemGuid) =>
            $"""
            INSERT INTO LuceneSuite_RelevanceGrade (RelevanceGradeGuid, IndexName, LanguageName, QueryText, ItemGuid, Grade, IsDraft, LastModified)
            VALUES (NEWID(), 'upgrade-test', {language}, 'lathe', {itemGuid}, 2, 0, SYSUTCDATETIME());
            """;
    }

    // Bug: a version 23 database gets no segment table (saving a segment fails), gets it twice, or with a column that refuses a segment never enabled.
    [DatabaseFact]
    public void Version23Database_UpgradesToVersion24_CreatingTheSegmentClass()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        Assert.True(AnalyticsModuleInstaller.Version >= 24);
        string[] kept = [SearchEventInfo.CLASS_NAME, SearchInteractionInfo.CLASS_NAME, SearchDailyInfo.CLASS_NAME, RuleInfo.CLASS_NAME, SynonymInfo.CLASS_NAME, BlockedSuggestionInfo.CLASS_NAME, ItemDailyInfo.CLASS_NAME, StopwordSetInfo.CLASS_NAME, IndexSettingsInfo.CLASS_NAME, SearchDefinitionInfo.CLASS_NAME, CuratedSuggestionInfo.CLASS_NAME, TestInfo.CLASS_NAME, TestVariantInfo.CLASS_NAME, TestDailyInfo.CLASS_NAME];
        RemoveSuiteObjects(keep: kept);
        SetInstalledVersion(23);

        CreateInstaller(services).Install();
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_Class WHERE ClassName = '{SegmentInfo.CLASS_NAME}'"));
        Assert.Equal(
            "Conditions:nvarchar:0,DisplayName:nvarchar:0,Enabled:bit:0,LastModified:datetime2:0,RecordedSinceUtc:datetime2:1,SegmentGuid:uniqueidentifier:0,SegmentID:int:0",
            string.Join(',', Columns("LuceneSuite_Segment")));
    }

    // Bug: the upgrade fails on a database with daily rows, leaves existing rows outside the all-searches rows every report reads, keeps the old
    // keys (a segment's row would be a duplicate key), or a second start changes something again.
    [DatabaseFact]
    public void Version24DatabaseWithDailyRows_UpgradesToVersion25_AddingTheSegmentColumns_AndExistingRowsCountAllSearches()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        Assert.True(AnalyticsModuleInstaller.Version >= 25);

        // Put the three classes back in their version 24 shape: no segment columns, and the daily keys without SegmentID.
        foreach (var (table, newKey, oldKey, keyColumns) in new[]
        {
            ("LuceneSuite_SearchDaily", AnalyticsModuleInstaller.DailyKeyIndexName, AnalyticsModuleInstaller.LanguageDailyKeyIndexName, "Day, IndexName, Endpoint, LanguageName, QueryText"),
            ("LuceneSuite_ItemDaily", AnalyticsModuleInstaller.ItemDailyKeyIndexName, AnalyticsModuleInstaller.LanguageItemDailyKeyIndexName, "Day, IndexName, Endpoint, LanguageName, ItemGuid"),
        })
        {
            Execute(
                $"""
                DELETE FROM [{table}] WHERE SegmentID <> 0;
                DROP INDEX [{newKey}] ON [{table}];
                DECLARE @default sysname = (SELECT d.name FROM sys.default_constraints d JOIN sys.columns c ON c.object_id = d.parent_object_id AND c.column_id = d.parent_column_id
                    WHERE d.parent_object_id = OBJECT_ID('{table}') AND c.name = 'SegmentID');
                IF @default IS NOT NULL EXEC('ALTER TABLE [{table}] DROP CONSTRAINT [' + @default + ']');
                """);
            DropColumns(table.Replace('_', '.'), nameof(SearchDailyInfo.SegmentID));
            Execute($"CREATE UNIQUE INDEX [{oldKey}] ON [{table}] ({keyColumns});");
        }

        DropColumns(SearchEventInfo.CLASS_NAME, nameof(SearchEventInfo.SegmentIds));
        SetInstalledVersion(24);
        Execute(
            $"""
            DELETE FROM LuceneSuite_SearchDaily WHERE IndexName = 'upgrade-test';
            DELETE FROM LuceneSuite_ItemDaily WHERE IndexName = 'upgrade-test';
            {DailyInsert(null)}
            {DailyInsert("'/api/store'")}
            {ItemInsert(null)}
            """);

        CreateInstaller(services).Install();
        string[] definitions = [ClassDefinition(SearchEventInfo.CLASS_NAME), ClassDefinition(SearchDailyInfo.CLASS_NAME), ClassDefinition(ItemDailyInfo.CLASS_NAME)];
        CreateInstaller(services).Install();

        AssertInstalledOnce();
        Assert.Equal(definitions, new[] { ClassDefinition(SearchEventInfo.CLASS_NAME), ClassDefinition(SearchDailyInfo.CLASS_NAME), ClassDefinition(ItemDailyInfo.CLASS_NAME) });
        Assert.Equal(0, Scalar(
            $"""
            SELECT COUNT(*) FROM sys.indexes
            WHERE name IN ('{AnalyticsModuleInstaller.LanguageDailyKeyIndexName}', '{AnalyticsModuleInstaller.LanguageItemDailyKeyIndexName}')
            """));
        Assert.Equal(
            ["LuceneSuite_ItemDaily:SegmentID:int:0", "LuceneSuite_SearchDaily:SegmentID:int:0", "LuceneSuite_SearchEvent:SegmentIds:nvarchar:1"],
            Strings(
                """
                SELECT OBJECT_NAME(c.object_id) + ':' + c.name + ':' + t.name + ':' + CAST(c.is_nullable AS nvarchar(1))
                FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
                WHERE c.name IN ('SegmentID', 'SegmentIds') AND c.object_id IN (OBJECT_ID('LuceneSuite_SearchEvent'), OBJECT_ID('LuceneSuite_SearchDaily'), OBJECT_ID('LuceneSuite_ItemDaily'))
                ORDER BY 1
                """));
        Assert.Equal(2, Scalar("SELECT COUNT(*) FROM LuceneSuite_SearchDaily WHERE IndexName = 'upgrade-test' AND SegmentID = 0"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM LuceneSuite_ItemDaily WHERE IndexName = 'upgrade-test' AND SegmentID = 0"));

        // A segment's row of the same day, index, source, language and query or item is no longer a duplicate key.
        Execute(
            """
            INSERT INTO LuceneSuite_SearchDaily (Day, IndexName, QueryText, Searches, ZeroResultSearches, SubmittedSearches, ClickedSearches, Clicks, ClickPositionSum, ConvertedSearches, Conversions, SessionCount,
                LatencyBucket0, LatencyBucket1, LatencyBucket2, LatencyBucket3, LatencyBucket4, LatencyBucket5, LatencyBucket6, LatencyBucket7, LatencyBucket8, LatencyBucket9, SegmentID)
            SELECT Day, IndexName, QueryText, Searches, ZeroResultSearches, SubmittedSearches, ClickedSearches, Clicks, ClickPositionSum, ConvertedSearches, Conversions, SessionCount,
                LatencyBucket0, LatencyBucket1, LatencyBucket2, LatencyBucket3, LatencyBucket4, LatencyBucket5, LatencyBucket6, LatencyBucket7, LatencyBucket8, LatencyBucket9, 5
            FROM LuceneSuite_SearchDaily WHERE IndexName = 'upgrade-test' AND Endpoint IS NULL;
            INSERT INTO LuceneSuite_ItemDaily (Day, IndexName, ItemGuid, ClickedSearches, ClickPositionSum, Conversions, SegmentID)
            VALUES ('2026-12-01', 'upgrade-test', '00000000-0000-0000-0000-000000000001', 1, 1, 0, 5);
            """);
        Assert.Throws<SqlException>(() => Execute(DailyInsert(null)));
        Execute(
            """
            DELETE FROM LuceneSuite_SearchDaily WHERE IndexName = 'upgrade-test';
            DELETE FROM LuceneSuite_ItemDaily WHERE IndexName = 'upgrade-test';
            """);
    }

    /// <summary>Puts a class back in an older shape: the columns gone from both its table and its class definition.</summary>
    // Puts back columns an older version declared, with the SQL type given, so the next install upgrades from them.
    private static void AddLegacyColumns(string className, params (string Name, string DataType, string SqlType)[] columns)
    {
        var form = new FormInfo(ClassDefinition(className));
        foreach (var (name, dataType, sqlType) in columns)
        {
            form.AddFormItem(new FormFieldInfo { Name = name, DataType = dataType, AllowEmpty = true, Enabled = true });
            Execute($"ALTER TABLE [{className.Replace('.', '_')}] ADD [{name}] {sqlType} NULL;");
        }

        using (var connection = Open())
        using (var command = new SqlCommand("UPDATE CMS_Class SET ClassFormDefinition = @definition WHERE ClassName = @className", connection))
        {
            command.Parameters.AddWithValue("@definition", form.GetXmlDefinition());
            command.Parameters.AddWithValue("@className", className);
            command.ExecuteNonQuery();
        }

        ClassStructureInfo.Remove(className, false);
        ProviderHelper.ClearHashtables(DataClassInfo.OBJECT_TYPE, false);
    }

    private static void DropColumns(string className, params string[] columns)
    {
        var form = new FormInfo(ClassDefinition(className));
        foreach (string column in columns)
        {
            form.RemoveFormField(column);
            Execute($"ALTER TABLE [{className.Replace('.', '_')}] DROP COLUMN [{column}];");
        }

        using (var connection = Open())
        using (var command = new SqlCommand("UPDATE CMS_Class SET ClassFormDefinition = @definition WHERE ClassName = @className", connection))
        {
            command.Parameters.AddWithValue("@definition", form.GetXmlDefinition());
            command.Parameters.AddWithValue("@className", className);
            command.ExecuteNonQuery();
        }

        ClassStructureInfo.Remove(className, false);
        ProviderHelper.ClearHashtables(DataClassInfo.OBJECT_TYPE, false);
    }

    /// <summary>The columns of a table as name:type:nullable, ordered by name.</summary>
    private static List<string> Columns(string table) => Strings(
        $"""
        SELECT c.name + ':' + t.name + ':' + CAST(c.is_nullable AS nvarchar(1)) FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
        WHERE c.object_id = OBJECT_ID('{table}') ORDER BY c.name COLLATE Latin1_General_BIN
        """);

    [DatabaseFact]
    public void NewerInstalledVersion_LogsWarning_AndChangesNothing()
    {
        var services = KenticoServices.Value;
        CreateInstaller(services).Install();
        RemoveSuiteObjects(keep: [SearchEventInfo.CLASS_NAME]);
        SetInstalledVersion(AnalyticsModuleInstaller.Version + 1);
        var logger = new RecordingLogger();

        CreateInstaller(services, logger).Install();

        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Equal(0, Scalar($"SELECT COUNT(*) FROM CMS_Class WHERE ClassName IN ('{SearchInteractionInfo.CLASS_NAME}', '{SearchDailyInfo.CLASS_NAME}', '{RuleInfo.CLASS_NAME}', '{ItemDailyInfo.CLASS_NAME}', '{StopwordSetInfo.CLASS_NAME}', '{IndexSettingsInfo.CLASS_NAME}')"));
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_SettingsKey WHERE KeyName = '{AnalyticsModuleInstaller.VersionKeyName}' AND KeyValue = '{AnalyticsModuleInstaller.Version + 1}'"));

        // Leave the database fully installed for the other tests.
        SetInstalledVersion(1);
        CreateInstaller(services).Install();
    }

    /// <summary>An installer on Kentico's providers; <paramref name="cdpEnabled"/> sets whether the customer data platform reads as enabled.</summary>
    private static AnalyticsModuleInstaller CreateInstaller(IServiceProvider services, ILogger<AnalyticsModuleInstaller>? logger = null, bool cdpEnabled = false) =>
        new(
            services.GetRequiredService<IInfoProvider<ResourceInfo>>(),
            services.GetRequiredService<IInfoProvider<SettingsKeyInfo>>(),
            services.GetRequiredService<IInfoProvider<CMS.Activities.ActivityTypeInfo>>(),
            new CustomerDataPlatformGuard(cdpEnabled),
            ReadOnly.Writable,
            logger ?? NullLogger<AnalyticsModuleInstaller>.Instance);

    private static List<ActivityTypeInfo> SuiteTypes() =>
        [.. KenticoServices.Value.GetRequiredService<IInfoProvider<ActivityTypeInfo>>().Get()
            .WhereStartsWith(nameof(ActivityTypeInfo.ActivityTypeName), "lucenesuite_")
            .OrderBy(nameof(ActivityTypeInfo.ActivityTypeName))];

    private static void RemoveActivityTypes()
    {
        Execute("DELETE FROM OM_ActivityType WHERE ActivityTypeName LIKE 'lucenesuite[_]%'");
        ProviderHelper.ClearHashtables(ActivityTypeInfo.OBJECT_TYPE, false);
    }

    // Raw SQL because Kentico refuses to delete a class whose Info type is compiled in; the caches are cleared afterwards.
    private static void RemoveSuiteObjects(string[] keep)
    {
        string[] all = [RelevanceGradeInfo.CLASS_NAME, SegmentInfo.CLASS_NAME, TestDailyInfo.CLASS_NAME, TestVariantInfo.CLASS_NAME, TestInfo.CLASS_NAME, CuratedSuggestionInfo.CLASS_NAME, SearchDefinitionInfo.CLASS_NAME, IndexSettingsInfo.CLASS_NAME, StopwordSetInfo.CLASS_NAME, ItemDailyInfo.CLASS_NAME, BlockedSuggestionInfo.CLASS_NAME, SynonymInfo.CLASS_NAME, RuleInfo.CLASS_NAME, SearchDailyInfo.CLASS_NAME, SearchInteractionInfo.CLASS_NAME, SearchEventInfo.CLASS_NAME];
        foreach (string className in all.Except(keep))
        {
            Execute($"DROP TABLE IF EXISTS [{className.Replace('.', '_')}]; DELETE FROM CMS_Class WHERE ClassName = '{className}';");
            ClassStructureInfo.Remove(className, false);
        }

        if (keep.Length == 0)
        {
            RemoveActivityTypes();
            Execute(
                $"""
                DELETE FROM CMS_SettingsKey WHERE KeyName IN ('{AnalyticsModuleInstaller.VersionKeyName}', '{AnalyticsModuleInstaller.WatermarkKeyName}');
                DELETE FROM CMS_Resource WHERE ResourceName = '{AnalyticsModuleInstaller.ResourceName}';
                """);
        }

        foreach (string objectType in new[] { DataClassInfo.OBJECT_TYPE, ResourceInfo.OBJECT_TYPE, SettingsKeyInfo.OBJECT_TYPE })
        {
            ProviderHelper.ClearHashtables(objectType, false);
        }

        Assert.Equal(keep.Length, Scalar("SELECT COUNT(*) FROM sys.tables WHERE name LIKE 'LuceneSuite[_]%'"));
    }

    private static void SetInstalledVersion(int version)
    {
        var keys = KenticoServices.Value.GetRequiredService<IInfoProvider<SettingsKeyInfo>>();
        var key = keys.Get().WhereEquals(nameof(SettingsKeyInfo.KeyName), AnalyticsModuleInstaller.VersionKeyName).First();
        key.KeyValue = version.ToString(CultureInfo.InvariantCulture);
        keys.Set(key);
    }

    private static string ClassDefinition(string className)
    {
        using var connection = Open();
        using var command = new SqlCommand($"SELECT ClassFormDefinition FROM CMS_Class WHERE ClassName = '{className}'", connection);
        return (string)command.ExecuteScalar();
    }

    /// <summary>Asserts every Suite object exists exactly once at the current version; <paramref name="activityTypes"/> includes the activity types.</summary>
    private static void AssertInstalledOnce(bool activityTypes = true)
    {
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_Resource WHERE ResourceName = '{AnalyticsModuleInstaller.ResourceName}'"));
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_SettingsKey WHERE KeyName = '{AnalyticsModuleInstaller.VersionKeyName}' AND KeyValue = '{AnalyticsModuleInstaller.Version}'"));
        Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_SettingsKey WHERE KeyName = '{AnalyticsModuleInstaller.WatermarkKeyName}'"));
        foreach (string codeName in activityTypes ? new[] { SuiteActivityTypes.Search, SuiteActivityTypes.SearchNoResults, SuiteActivityTypes.ResultClick } : [])
        {
            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM OM_ActivityType WHERE ActivityTypeName = '{codeName}' AND ActivityTypeIsCustom = 1"));
        }
        foreach (var (className, indexName, columns, unique) in new[]
        {
            (SearchEventInfo.CLASS_NAME, AnalyticsModuleInstaller.ReceivedIndexName, 2, 0),
            (SearchInteractionInfo.CLASS_NAME, AnalyticsModuleInstaller.InteractionReceivedIndexName, 2, 0),
            (SearchDailyInfo.CLASS_NAME, AnalyticsModuleInstaller.DailyKeyIndexName, 6, 1),
            (RuleInfo.CLASS_NAME, AnalyticsModuleInstaller.RuleIndexName, 1, 0),
            (SynonymInfo.CLASS_NAME, AnalyticsModuleInstaller.SynonymIndexName, 1, 0),
            (BlockedSuggestionInfo.CLASS_NAME, AnalyticsModuleInstaller.BlockedSuggestionIndexName, 1, 0),
            (ItemDailyInfo.CLASS_NAME, AnalyticsModuleInstaller.ItemDailyKeyIndexName, 6, 1),
            (StopwordSetInfo.CLASS_NAME, AnalyticsModuleInstaller.StopwordSetIndexName, 1, 0),
            (IndexSettingsInfo.CLASS_NAME, AnalyticsModuleInstaller.IndexSettingsIndexName, 1, 1),
            (SearchDefinitionInfo.CLASS_NAME, AnalyticsModuleInstaller.SearchDefinitionIndexName, 1, 1),
            (CuratedSuggestionInfo.CLASS_NAME, AnalyticsModuleInstaller.CuratedSuggestionIndexName, 3, 1),
            (TestInfo.CLASS_NAME, AnalyticsModuleInstaller.TestGuidIndexName, 1, 1),
            (TestInfo.CLASS_NAME, AnalyticsModuleInstaller.RunningTestIndexName, 1, 1),
            (TestVariantInfo.CLASS_NAME, AnalyticsModuleInstaller.TestVariantKeyIndexName, 2, 1),
        })
        {
            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM CMS_Class WHERE ClassName = '{className}'"));
            Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM sys.tables WHERE name = '{className.Replace('.', '_')}'"));
            Assert.Equal(columns, Scalar(
                $"""
                SELECT COUNT(*) FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
                WHERE i.name = '{indexName}' AND ic.is_descending_key = 0 AND i.is_unique = {unique}
                """));
        }
    }

    /// <summary>The version 13 Did you mean columns per class, with their expected SQL type.</summary>
    private static readonly (string ClassName, Dictionary<string, string> Columns)[] DidYouMeanColumns =
    [
        (SearchEventInfo.CLASS_NAME, new()
        {
            [nameof(SearchEventInfo.DidYouMeanText)] = "nvarchar",
            [nameof(SearchEventInfo.DidYouMeanSource)] = "int",
            [nameof(SearchEventInfo.DidYouMeanOf)] = "uniqueidentifier",
        }),
        (SearchDailyInfo.CLASS_NAME, new()
        {
            [nameof(SearchDailyInfo.DidYouMeanShownSearches)] = "int",
            [nameof(SearchDailyInfo.DidYouMeanAcceptedSearches)] = "int",
            [nameof(SearchDailyInfo.DidYouMeanHelpedSearches)] = "int",
            [nameof(SearchDailyInfo.DidYouMeanPopularShownSearches)] = "int",
            [nameof(SearchDailyInfo.DidYouMeanPopularAcceptedSearches)] = "int",
            [nameof(SearchDailyInfo.DidYouMeanPopularHelpedSearches)] = "int",
            [nameof(SearchDailyInfo.DidYouMeanText)] = "nvarchar",
        }),
    ];

    /// <summary>Asserts every version 13 Did you mean column exists, nullable, with its type.</summary>
    private static void AssertDidYouMeanColumns()
    {
        foreach (var (className, columns) in DidYouMeanColumns)
        {
            Assert.Equal(
                string.Join(',', columns.OrderBy(column => column.Key, StringComparer.Ordinal).Select(column => $"{column.Key}:{column.Value}:1")),
                string.Join(',', Strings(
                    $"""
                    SELECT c.name + ':' + t.name + ':' + CAST(c.is_nullable AS nvarchar(1)) FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
                    WHERE c.object_id = OBJECT_ID('{className.Replace('.', '_')}') AND c.name LIKE 'DidYouMean%' ORDER BY c.name COLLATE Latin1_General_BIN
                    """)));
        }
    }

    private sealed class RecordingLogger : ILogger<AnalyticsModuleInstaller>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }
}
