import { Button, ButtonColor, Inline, MenuItem, Select, SidePanel, SidePanelSize, Spacing, Stack } from "@kentico/xperience-admin-components";
import { focusOnMount } from "./dashboard.tsx";
import {
  ALL_LANGUAGES,
  ALL_SEARCHES,
  ALL_SEGMENTS,
  NO_FILTERS,
  NO_LANGUAGE,
  PAGE_SEARCHES,
  languageFromValue,
  languageValue,
  offersLanguages,
  segmentLabel,
  segmentSince,
  sourceFromValue,
  sourceValue,
  type FilterChoices,
  type ReportFilters,
} from "./report.ts";
import { text } from "../text.ts";

interface FiltersPanelProps {
  readonly choices: FilterChoices;
  /** The panel's working copy of the filters; undefined while the panel is closed. */
  readonly draft: ReportFilters | undefined;
  readonly locale: string | undefined;
  readonly onChange: (draft: ReportFilters) => void;
  /** Closes the panel; true applies the draft. */
  readonly onClose: (apply: boolean) => void;
}

/** The report's Filters side panel: source, segment and language, edited as a draft and applied together. A filter without choices is left out. */
export const FiltersPanel = ({ choices, draft, locale, onChange, onClose }: FiltersPanelProps) => {
  const { endpoints, segments, languages, hasSearchesWithoutLanguage } = choices;
  return (
    <SidePanel
      headline={text("lucenesuite.client.reports.filters")}
      size={SidePanelSize.Stackable}
      isVisible={draft !== undefined}
      tooltips={{ close: text("lucenesuite.client.common.close") }}
      onClose={() => onClose(false)}
      footer={
        <div style={{ display: "flex", justifyContent: "space-between", width: "100%" }}>
          <Button label={text("lucenesuite.client.reports.filters.clear")} icon="xp-times-circle" color={ButtonColor.Secondary} onClick={() => onChange(NO_FILTERS)} />
          <Inline spacingX={Spacing.S}>
            <Button label={text("lucenesuite.client.reports.filters.cancel")} color={ButtonColor.Secondary} onClick={() => onClose(false)} />
            <Button label={text("lucenesuite.client.reports.filters.apply")} color={ButtonColor.Primary} onClick={() => onClose(true)} />
          </Inline>
        </div>
      }
    >
      {draft && (
        <div ref={focusOnMount} tabIndex={-1} style={{ outline: "none" }}>
          <Stack spacing={Spacing.XL}>
            {endpoints.length > 0 && (
              <Select
                label={text("lucenesuite.client.reports.source")}
                value={sourceValue(draft.source)}
                onChange={(value) => value && onChange({ ...draft, source: sourceFromValue(value) })}
              >
                <MenuItem primaryLabel={text("lucenesuite.client.reports.source.all")} value={sourceValue(ALL_SEARCHES)} selected={draft.source.kind === "all"} />
                <MenuItem primaryLabel={text("lucenesuite.client.reports.source.pages")} value={sourceValue(PAGE_SEARCHES)} selected={draft.source.kind === "pages"} />
                {endpoints.map((endpoint) => (
                  <MenuItem
                    key={endpoint}
                    primaryLabel={endpoint}
                    value={sourceValue({ kind: "endpoint", endpoint })}
                    selected={draft.source.kind === "endpoint" && draft.source.endpoint === endpoint}
                  />
                ))}
              </Select>
            )}
            {segments.length > 0 && (
              <Select
                label={text("lucenesuite.client.reports.segment")}
                value={draft.segment}
                onChange={(value) => value && onChange({ ...draft, segment: value })}
                explanationText={segmentSince(segments.find((choice) => String(choice.id) === draft.segment), locale) ?? undefined}
              >
                <MenuItem primaryLabel={text("lucenesuite.client.reports.segment.all")} value={ALL_SEGMENTS} selected={draft.segment === ALL_SEGMENTS} />
                {segments.map((choice) => (
                  <MenuItem key={choice.id} primaryLabel={segmentLabel(choice)} value={String(choice.id)} selected={draft.segment === String(choice.id)} />
                ))}
              </Select>
            )}
            {offersLanguages(languages, hasSearchesWithoutLanguage) && (
              <Select
                label={text("lucenesuite.client.common.language")}
                value={languageValue(draft.language)}
                onChange={(value) => value && onChange({ ...draft, language: languageFromValue(value) })}
              >
                <MenuItem primaryLabel={text("lucenesuite.client.common.language.all")} value={languageValue(ALL_LANGUAGES)} selected={draft.language.kind === "all"} />
                {languages.map((choice) => (
                  <MenuItem
                    key={choice.name}
                    primaryLabel={choice.displayName}
                    value={languageValue({ kind: "language", name: choice.name })}
                    selected={draft.language.kind === "language" && draft.language.name === choice.name}
                  />
                ))}
                {hasSearchesWithoutLanguage && (
                  <MenuItem primaryLabel={text("lucenesuite.client.reports.language.none")} value={languageValue(NO_LANGUAGE)} selected={draft.language.kind === "none"} />
                )}
              </Select>
            )}
          </Stack>
        </div>
      )}
    </SidePanel>
  );
};
