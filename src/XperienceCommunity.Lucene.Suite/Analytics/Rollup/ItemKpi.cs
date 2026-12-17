namespace XperienceCommunity.Lucene.Suite.Analytics.Rollup;

/// <summary>
/// Rollup output for one (UTC day, index, endpoint, language, item); maps onto <see cref="ItemDailyInfo"/>. A null endpoint is the page searches,
/// a null language the searches not limited to one.
/// </summary>
internal sealed record ItemKpi(DateOnly Day, string IndexName, Guid ItemGuid, int ClickedSearches, long ClickPositionSum, int Conversions, string? Endpoint = null, string? LanguageName = null);

/// <summary>One rolled day: query KPIs (SearchDaily) and item KPIs (ItemDaily) from the same attribution pass.</summary>
internal sealed record DailyRollup(IReadOnlyList<DailyKpi> Kpis, IReadOnlyList<ItemKpi> Items);
