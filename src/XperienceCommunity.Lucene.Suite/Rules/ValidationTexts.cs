using System.Globalization;

namespace XperienceCommunity.Lucene.Suite.Rules;

/// <summary>A failure reason: a stable code, which the admin words in the editor's language, and the English text developers read.</summary>
/// <param name="Code">The reason's code, unique among <see cref="ValidationTexts"/>.</param>
/// <param name="English">The English text, a composite format whose placeholders take the arguments of <see cref="At"/>.</param>
internal sealed record ValidationText(string Code, string English)
{
    /// <summary>The error at a path, worded in English with the given values.</summary>
    /// <param name="path">Path of the offending value.</param>
    /// <param name="arguments">The values the text names, in placeholder order.</param>
    /// <returns>The error, carrying the code and the values so the admin can word it.</returns>
    public RuleError At(string path, params object[] arguments) =>
        new(path, string.Format(CultureInfo.CurrentCulture, English, arguments)) { Code = Code, Arguments = arguments };
}

/// <summary>Every failure reason the validators report, so the admin can word each one.</summary>
internal static class ValidationTexts
{
    /// <summary>A required value is missing.</summary>
    public static readonly ValidationText Required = new("required", "Required.");

    /// <summary>A value is not a JSON object.</summary>
    public static readonly ValidationText MustBeObject = new("mustbeobject", "Must be an object.");

    /// <summary>A value is not a JSON array.</summary>
    public static readonly ValidationText MustBeArray = new("mustbearray", "Must be an array.");

    /// <summary>A text is missing or too long; takes the most characters.</summary>
    public static readonly ValidationText RequiredMaxLength = new("requiredmaxlength", "Required, at most {0} characters.");

    /// <summary>A number is outside 1 to a maximum; takes the maximum.</summary>
    public static readonly ValidationText OneTo = new("oneto", "Must be 1–{0}.");

    /// <summary>A rule member has the wrong JSON type.</summary>
    public static readonly ValidationText WrongType = new("wrongtype", "Has the wrong type.");

    /// <summary>A boost strength is out of range or 0; takes the largest strength.</summary>
    public static readonly ValidationText Strength = new("strength", "Must be −{0}..{0} and not 0.");

    /// <summary>A rule priority is below 1.</summary>
    public static readonly ValidationText PriorityMin = new("prioritymin", "Must be 1 or greater.");

    /// <summary>An item's unpublish date is not later than its publish date.</summary>
    public static readonly ValidationText UnpublishAfterPublish = new("unpublishafterpublish", "Must be later than publishedFromUtc.");

    /// <summary>An item has an unpublish date but no publish date.</summary>
    public static readonly ValidationText UnpublishWithoutPublish = new("unpublishwithoutpublish", "Needs publishedFromUtc.");

    /// <summary>A rule date is in local time.</summary>
    public static readonly ValidationText NotUtc = new("notutc", "Must be UTC, not local time.");

    /// <summary>A rule has too many conditions; takes the most.</summary>
    public static readonly ValidationText TooManyConditions = new("conditions.toomany", "At most {0} conditions.");

    /// <summary>A rule has too many condition groups; takes the most.</summary>
    public static readonly ValidationText TooManyGroups = new("groups.toomany", "At most {0} condition groups.");

    /// <summary>A rule or group's match is neither "any" nor "all".</summary>
    public static readonly ValidationText Match = new("match", "Must be \"any\" or \"all\".");

    /// <summary>A condition has an anchoring without a pattern.</summary>
    public static readonly ValidationText PatternRequired = new("pattern.required", "Required when anchoring is set.");

    /// <summary>A condition has a pattern without an anchoring.</summary>
    public static readonly ValidationText AnchoringRequired = new("anchoring.required", "Required when pattern is set.");

    /// <summary>An empty pattern with an anchoring other than "is".</summary>
    public static readonly ValidationText EmptyPattern = new("pattern.empty", "An empty pattern is only allowed with \"is\" (the browse query).");

    /// <summary>A pattern is too long; takes the most characters.</summary>
    public static readonly ValidationText PatternTooLong = new("pattern.toolong", "At most {0} characters.");

    /// <summary>A condition has too many facet pairs; takes the most.</summary>
    public static readonly ValidationText TooManyFacets = new("facets.toomany", "At most {0} facet pairs.");

    /// <summary>A contact group condition has too many contact groups; takes the most.</summary>
    public static readonly ValidationText TooManyContactGroups = new("contactgroups.toomany", "At most {0} contact groups.");

    /// <summary>A contact group condition has no contact groups.</summary>
    public static readonly ValidationText NoContactGroups = new("contactgroups.required", "Choose at least one contact group.");

    /// <summary>A contact group condition names a contact group that does not exist; takes the name.</summary>
    public static readonly ValidationText UnknownContactGroup = new("contactgroup.unknown", "No contact group is named '{0}'.");

    /// <summary>A member role condition has too many member roles; takes the most.</summary>
    public static readonly ValidationText TooManyMemberRoles = new("memberroles.toomany", "At most {0} member roles.");

    /// <summary>A member role condition has no member roles.</summary>
    public static readonly ValidationText NoMemberRoles = new("memberroles.required", "Choose at least one member role.");

    /// <summary>A member role condition names a member role that does not exist; takes the name.</summary>
    public static readonly ValidationText UnknownMemberRole = new("memberrole.unknown", "No member role is named '{0}'.");

    /// <summary>A contact group or member role code name breaks the naming rule.</summary>
    public static readonly ValidationText CodeName = new("codename", "1–200 letters, digits, '_', '.' or '-'.");

    /// <summary>A rule has no action.</summary>
    public static readonly ValidationText NoActions = new("actions.none", "Add at least one action.");

    /// <summary>A rule has too many pins; takes the most.</summary>
    public static readonly ValidationText TooManyPins = new("pins.toomany", "At most {0} pins.");

    /// <summary>A rule pins an item twice.</summary>
    public static readonly ValidationText AlreadyPinned = new("pins.duplicateitem", "Item is already pinned by this rule.");

    /// <summary>A rule pins two items to one position.</summary>
    public static readonly ValidationText PositionUsed = new("pins.duplicateposition", "Position is already used by this rule.");

    /// <summary>A rule has too many hides; takes the most.</summary>
    public static readonly ValidationText TooManyHides = new("hides.toomany", "At most {0} hides.");

    /// <summary>A rule hides an item twice.</summary>
    public static readonly ValidationText AlreadyHidden = new("hides.duplicate", "Item is already hidden by this rule.");

    /// <summary>A rule hides an item it pins.</summary>
    public static readonly ValidationText HiddenAndPinned = new("hides.pinned", "Item is also pinned by this rule.");

    /// <summary>A rule has too many boosts; takes the most.</summary>
    public static readonly ValidationText TooManyBoosts = new("boosts.toomany", "At most {0} boosts.");

    /// <summary>A rule boosts a field and value twice.</summary>
    public static readonly ValidationText AlreadyBoosted = new("boosts.duplicate", "Field and value are already boosted by this rule.");

    /// <summary>Custom data is not a JSON object.</summary>
    public static readonly ValidationText UserDataObject = new("userdata.object", "Must be a JSON object.");

    /// <summary>A rule has too many actions of types other than the built-in ones; takes the most.</summary>
    public static readonly ValidationText TooManyTypedActions = new("typedactions.toomany", "At most {0} actions of other types.");

    /// <summary>A rule has a second custom data action.</summary>
    public static readonly ValidationText UserDataOnce = new("userdata.once", "A rule can have only one custom data action.");

    /// <summary>Custom data is too large; takes the most bytes.</summary>
    public static readonly ValidationText UserDataTooLarge = new("userdata.toolarge", "At most {0} bytes.");

    /// <summary>A condition's or action's settings are too large; takes the most bytes.</summary>
    public static readonly ValidationText PropertiesTooLarge = new("properties.toolarge", "The settings must not exceed {0} bytes.");

    /// <summary>No Lucene index has a rule's index name.</summary>
    public static readonly ValidationText UnknownIndex = new("rule.index.unknown", "No Lucene index has this name.");

    /// <summary>A rule's condition or action class is not registered; takes the class name.</summary>
    public static readonly ValidationText UnregisteredType = new("rule.type.unregistered", "{0} is not registered with RegisterRuleCondition or RegisterRuleAction.");

    /// <summary>No stored rule has the GUID an update names.</summary>
    public static readonly ValidationText UnknownRule = new("rule.unknown", "No rule has this GUID.");

    /// <summary>A new rule's GUID is already another rule's.</summary>
    public static readonly ValidationText RuleGuidTaken = new("rule.guidtaken", "Another rule already has this GUID.");

    /// <summary>A synonym kind is unknown; takes the two kinds.</summary>
    public static readonly ValidationText SynonymKind = new("synonyms.kind", "Must be \"{0}\" or \"{1}\".");

    /// <summary>A two-way synonym has an input term.</summary>
    public static readonly ValidationText InputOnTwoWay = new("synonyms.input.twoway", "Must be empty for a two-way synonym.");

    /// <summary>A synonym has too few or too many terms; takes the fewest and the most.</summary>
    public static readonly ValidationText TermCount = new("synonyms.terms.count", "Must have {0}–{1} terms.");

    /// <summary>A one-way synonym lists its input among its terms.</summary>
    public static readonly ValidationText TermSameAsInput = new("synonyms.terms.sameasinput", "Must differ from the input.");

    /// <summary>A synonym lists a term twice.</summary>
    public static readonly ValidationText DuplicateTerm = new("synonyms.terms.duplicate", "Duplicate term.");

    /// <summary>A synonym term is missing or too long; takes the most characters and words.</summary>
    public static readonly ValidationText TermLength = new("synonyms.term.length", "Required, at most {0} characters and {1} words.");

    /// <summary>A synonym term has no letter or digit.</summary>
    public static readonly ValidationText TermLetter = new("synonyms.term.letter", "Must contain a letter or digit.");

    /// <summary>A stopword set has too many words; takes the most.</summary>
    public static readonly ValidationText TooManyWords = new("stopwords.toomany", "At most {0} words.");

    /// <summary>A stopword is missing, too long or has no letter or digit; takes the most characters.</summary>
    public static readonly ValidationText WordLength = new("stopwords.word.length", "Required, at most {0} characters, with a letter or digit.");

    /// <summary>A stopword holds more than one word.</summary>
    public static readonly ValidationText OneWord = new("stopwords.word.one", "One word only.");

    /// <summary>A stopword set lists a word twice.</summary>
    public static readonly ValidationText DuplicateWord = new("stopwords.word.duplicate", "Duplicate word.");

    /// <summary>A weight is not above 0 or above its maximum; takes the maximum.</summary>
    public static readonly ValidationText WeightRange = new("settings.weight", "Must be greater than 0 and at most {0}.");

    /// <summary>A boost factor is not above its minimum or above its maximum; takes both.</summary>
    public static readonly ValidationText BoostFactorRange = new("settings.boostfactor", "Must be greater than {0} and at most {1}.");

    /// <summary>A whole-number setting is outside its range; takes the bounds.</summary>
    public static readonly ValidationText Between = new("settings.between", "Must be between {0} and {1}.");

    /// <summary>Field weights are not a JSON object.</summary>
    public static readonly ValidationText FieldWeightsObject = new("settings.fieldweights.object", "Must be an object of field names and weights.");

    /// <summary>Field weights list too few or too many fields; takes the most.</summary>
    public static readonly ValidationText FieldWeightsCount = new("settings.fieldweights.count", "Between 1 and {0} fields.");

    /// <summary>A field weight's name is missing or too long; takes the most characters.</summary>
    public static readonly ValidationText FieldName = new("settings.fieldweights.name", "Field name required, at most {0} characters.");

    /// <summary>Field weights list a field twice.</summary>
    public static readonly ValidationText DuplicateField = new("settings.fieldweights.duplicate", "Duplicate field (names ignore case).");

    /// <summary>A field weight is out of range; takes the maximum.</summary>
    public static readonly ValidationText FieldWeight = new("settings.fieldweights.weight", "Weight must be a number greater than 0 and at most {0}.");

    /// <summary>A stored search is larger than allowed; takes the most kilobytes.</summary>
    public static readonly ValidationText SearchTooLarge = new("searches.toolarge", "Is larger than {0} KB.");

    /// <summary>A stored search is empty.</summary>
    public static readonly ValidationText SearchEmpty = new("searches.empty", "Is empty.");

    /// <summary>A stored search has no version.</summary>
    public static readonly ValidationText VersionRequired = new("searches.version.required", "Required: the definition version.");

    /// <summary>A stored search was written by a newer build; takes its version and the version this build reads.</summary>
    public static readonly ValidationText VersionNewer = new("searches.version.newer", "Version {0} is newer than this site reads ({1}); update the Lucene Suite packages.");

    /// <summary>A stored search has a version no build writes; takes the version.</summary>
    public static readonly ValidationText VersionUnknown = new("searches.version.unknown", "Version {0} is not a definition version.");

    /// <summary>A stored search is not JSON or has an unknown member.</summary>
    public static readonly ValidationText SearchJson = new("searches.json", "Is not valid JSON or has a member this site does not know.");

    /// <summary>A stored search member has the wrong type or is unknown.</summary>
    public static readonly ValidationText SearchMember = new("searches.member", "Has the wrong type or is not a known member.");

    /// <summary>Show-only conditions need the index's document definition.</summary>
    public static readonly ValidationText ShowOnlyUnregistered = new("searches.showonly.unregistered", "Needs this index's document definition; ask a developer to register it for the index's indexing strategy.");

    /// <summary>A result field can only change with the index's document definition.</summary>
    public static readonly ValidationText HitUnregistered = new("searches.hits.unregistered", "Needs this index's document definition to change; ask a developer to register it for the index's indexing strategy.");

    /// <summary>A result field is not shown to visitors; takes the field.</summary>
    public static readonly ValidationText HitNotShown = new("searches.hits.notshown", "{0} is not a text field this index's document definition shows to visitors; ask a developer to mark it for display.");

    /// <summary>A search has too many filters; takes the most.</summary>
    public static readonly ValidationText TooManyFilters = new("searches.filters.toomany", "A search can have up to {0} filters.");

    /// <summary>A filter's key is a sort option's.</summary>
    public static readonly ValidationText FilterKeyOfSorts = new("searches.filters.keysorts", "The name is used by the sort options; choose another.");

    /// <summary>Two filters share a key; takes the key.</summary>
    public static readonly ValidationText FilterKeyTaken = new("searches.filters.keytaken", "Another filter already uses the key \"{0}\".");

    /// <summary>A filter kind is unknown.</summary>
    public static readonly ValidationText FilterKind = new("searches.filters.kind", "Must be values, range or yesNo.");

    /// <summary>A field does not support a filter's kind; takes the field's display name.</summary>
    public static readonly ValidationText FilterKindUnsupported = new("searches.filters.kindunsupported", "{0} does not support this kind of filter.");

    /// <summary>A filter other than a range has bounds.</summary>
    public static readonly ValidationText BoundsOnlyOnRange = new("searches.filters.boundsrange", "Only a range filter has bounds.");

    /// <summary>A range's lowest bound is above its highest.</summary>
    public static readonly ValidationText BoundsOrder = new("searches.filters.boundsorder", "Must not be above the highest bound.");

    /// <summary>A range bound does not fit a whole-number field; takes the bounds.</summary>
    public static readonly ValidationText WholeNumberBound = new("searches.filters.wholenumber", "Must be a whole number between {0} and {1}.");

    /// <summary>A range bound does not fit a date field; takes the bounds in ticks.</summary>
    public static readonly ValidationText TicksBound = new("searches.filters.ticks", "Must be a whole number of UTC ticks between {0} and {1}.");

    /// <summary>A search has too many sort options; takes the most.</summary>
    public static readonly ValidationText TooManySorts = new("searches.sorts.toomany", "A search can have up to {0} sort options besides relevance.");

    /// <summary>Two sort options share a key; takes the key.</summary>
    public static readonly ValidationText SortKeyTaken = new("searches.sorts.keytaken", "Another sort option already uses the key \"{0}\".");

    /// <summary>A field cannot be sorted on; takes the field's display name.</summary>
    public static readonly ValidationText NotSortable = new("searches.sorts.notsortable", "{0} cannot be sorted on.");

    /// <summary>A row's field left the document definition; takes the field.</summary>
    public static readonly ValidationText FieldGone = new("searches.field.gone", "{0} is no longer in this index's document definition. Choose another field or remove this row.");

    /// <summary>A label is blank, too long or has control characters; takes the most characters.</summary>
    public static readonly ValidationText Label = new("searches.label", "Must be 1–{0} characters, not blank, without control characters.");

    /// <summary>A stored search's name breaks the naming rule; takes the most characters.</summary>
    public static readonly ValidationText SearchNameRule = new("searches.name.rule", "Must be 1–{0} characters: letters, digits, spaces, '-' and '_', starting with a letter; no double or trailing spaces.");

    /// <summary>A stored search's name is declared in code; takes the name.</summary>
    public static readonly ValidationText SearchNameInCode = new("searches.name.incode", "The site's code already defines a search named \"{0}\". Choose another name.");

    /// <summary>Another stored search has the name; takes the name.</summary>
    public static readonly ValidationText SearchNameTaken = new("searches.name.taken", "Another search is already named \"{0}\".");

    /// <summary>A filter name breaks the URL-key rule; follows the name, so it starts in lower case.</summary>
    public static readonly ValidationText FilterKeyFormat = new("filterkeys.format", "filter names are lowercase letters, digits and hyphens, start with a letter and have at most 40 characters.");

    /// <summary>A filter name is a URL key the page search uses; follows the name, so it starts in lower case.</summary>
    public static readonly ValidationText FilterKeyReserved = new("filterkeys.reserved", "the name is used by the Suite's page search; choose another.");

    /// <summary>Show-only tests too many fields; takes the most.</summary>
    public static readonly ValidationText ShowOnlyTooMany = new("showonly.toomany", "Show-only may test at most {0} fields.");

    /// <summary>A show-only field name is blank.</summary>
    public static readonly ValidationText ShowOnlyBlank = new("showonly.blank", "A show-only field name is blank.");

    /// <summary>A show-only field is given twice; takes the field.</summary>
    public static readonly ValidationText ShowOnlyTwice = new("showonly.twice", "Show-only field '{0}' is given twice.");

    /// <summary>A show-only field is not a keyword field; takes the field and the document type.</summary>
    public static readonly ValidationText ShowOnlyNotKeyword = new("showonly.notkeyword", "Show-only field '{0}' is not a Keyword string field of {1} or ContentTypeName.");

    /// <summary>A show-only field has too few or too many values; takes the field and the most values.</summary>
    public static readonly ValidationText ShowOnlyValueCount = new("showonly.values", "Show-only field '{0}' needs 1 to {1} values.");

    /// <summary>A show-only value is empty or too long; takes the field and the most characters.</summary>
    public static readonly ValidationText ShowOnlyValueLength = new("showonly.valuelength", "Show-only field '{0}' has an empty value or one longer than {1} characters.");

    /// <summary>A test has too few or too many variants; takes the fewest and the most.</summary>
    public static readonly ValidationText TestVariantCount = new("tests.variants.count", "Must have {0}–{1} variants.");

    /// <summary>A test has no control variant.</summary>
    public static readonly ValidationText TestControl = new("tests.variants.control", "Exactly one variant must be the control.");

    /// <summary>A variant key is not one of the fixed keys; takes the keys.</summary>
    public static readonly ValidationText TestVariantKey = new("tests.variant.key", "Must be one of: {0}.");

    /// <summary>Two variants of a test have one key; takes the key.</summary>
    public static readonly ValidationText TestVariantKeyTaken = new("tests.variant.keytaken", "Another variant already uses the key \"{0}\".");

    /// <summary>A test's traffic percents do not add up to 100; takes their sum.</summary>
    public static readonly ValidationText TestPercentSum = new("tests.variants.sum", "The traffic percents must add up to 100 (they add up to {0}).");

    /// <summary>A JSON member is not one the reader knows.</summary>
    public static readonly ValidationText UnknownMember = new("member.unknown", "Is not a known member.");

    /// <summary>The control variant has changes.</summary>
    public static readonly ValidationText TestControlChanges = new("tests.control.changes", "The control keeps the index as it is and cannot have changes.");

    /// <summary>A variant names a ranking method nobody registered; takes the identifier.</summary>
    public static readonly ValidationText TestRankingUnregistered = new("tests.ranking.unregistered", "{0} is not registered with RegisterRankingMethod.");

    /// <summary>A variant turns off a rule that is not published.</summary>
    public static readonly ValidationText TestRuleNotEnabled = new("tests.rules.notenabled", "Only a published rule of this index can be turned off.");

    /// <summary>A variant turns on a rule that is already published.</summary>
    public static readonly ValidationText TestRuleNotDisabled = new("tests.rules.notdisabled", "Only a rule of this index that is not published can be turned on for a variant.");

    /// <summary>A variant lists one rule both on and off.</summary>
    public static readonly ValidationText TestRuleOnAndOff = new("tests.rules.both", "A rule cannot be both turned on and turned off.");

    /// <summary>A report segment uses a condition that needs the searched index, which segments do not have.</summary>
    public static readonly ValidationText NotInSegments = new("segments.condition", "Segments can't use this condition.");
}
