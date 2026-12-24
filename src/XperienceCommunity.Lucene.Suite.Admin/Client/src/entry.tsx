import { withPageErrorBoundary } from "./PageErrorBoundary";
import { QueryTesterTemplate as QueryTester } from "./query-tester/QueryTesterTemplate";
import { SearchReportsTemplate as SearchReports } from "./reports/SearchReportsTemplate";
import { RuleListingTemplate as RuleListing } from "./rules/RuleListingTemplate";
import { TestResultsTemplate as TestResults } from "./tests/TestResultsTemplate";
import { RelevanceTemplate as Relevance } from "./relevance/RelevanceTemplate";

// Page templates the admin renders by export name; each is guarded so a render error shows an alert, not a blank page.
export const QueryTesterTemplate = withPageErrorBoundary(QueryTester);
export const SearchReportsTemplate = withPageErrorBoundary(SearchReports);
export const RuleListingTemplate = withPageErrorBoundary(RuleListing);
export const TestResultsTemplate = withPageErrorBoundary(TestResults);
export const RelevanceTemplate = withPageErrorBoundary(Relevance);

export * from "./rules/RuleConditionsFormComponent";
export { RuleActionsFormComponent } from "./rules/RuleActionsFormComponent";
export { PublishStatusFormComponent } from "./publish/PublishStatusFormComponent";
export { PublishEditTemplateActionComponent } from "./publish/PublishEditTemplateAction";
export * from "./synonyms/SynonymTermsFormComponent";
export * from "./stopwords/StopwordWordsFormComponent";
export { CuratedSuggestionTextFormComponent } from "./suggestions/CuratedSuggestionTextFormComponent";
export * from "./index-settings/FieldWeightsFormComponent";
export { RuleHiddenFormComponent, ServerValidatedValidationRule } from "./rules/shared";
export { SearchShowOnlyFormComponent } from "./searches/SearchShowOnlyFormComponent";
export { SearchFiltersFormComponent } from "./searches/SearchFiltersFormComponent";
export { SearchSortsFormComponent } from "./searches/SearchSortsFormComponent";
export { SearchStatusFormComponent } from "./searches/SearchStatusFormComponent";
export { SearchSampleFormComponent } from "./searches/SearchSampleFormComponent";
export { RankingMethodFormComponent } from "./index-settings/RankingMethodFormComponent";
export { TestStatusFormComponent } from "./tests/TestStatusFormComponent";
export { TestVariantsFormComponent } from "./tests/TestVariantsFormComponent";
