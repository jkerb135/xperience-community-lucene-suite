import { useState } from "react";
import { useGlobalization } from "@kentico/xperience-admin-base";
import { Input, MenuItem, Select, Spacing, Stack } from "@kentico/xperience-admin-components";
import type { Facet } from "../query-tester/state";
import type { EntryControlProps } from "./conditions";
import { grid, useFocusTargets } from "./shared";
import { TYPED, dimensionOptions, facetChoice, facetFromSelect, facetSelectValue, facetValueOptions } from "./state";
import { text } from "../text.ts";

/** The conditions component's FacetValues command answer: the index's facets, or why there are none. */
export interface FacetValuesResult {
  readonly facets: Facet[];
  readonly error: string | null;
}

/**
 * The facet value condition's controls: the facet and its value, picked from the index's facets with "Other value…" for a value the index
 * does not list, or typed when the facets could not be loaded.
 * @param facets The index's facets: undefined while loading, null when they could not be loaded.
 */
export const FacetCondition = ({ properties, onChange, editable, id, error, touch, leave, facets: result }: EntryControlProps & { readonly facets: FacetValuesResult | null | undefined }) => {
  const { uiLocale: locale } = useGlobalization();
  const { ref, focus } = useFocusTargets<HTMLInputElement>();
  // Whether the editor chose "Other value…"; UI state only.
  const [typed, setTyped] = useState(false);
  const dimension = typeof properties.dimension === "string" ? properties.dimension : "";
  const value = typeof properties.value === "string" ? properties.value : "";
  const facets = result && !result.error ? result.facets : undefined;
  const loading = result === undefined;
  const pick = loading || (facets !== undefined && facets.length > 0);
  /** Saves the settings with `change` applied. */
  const set = (change: Record<string, unknown>) => onChange({ ...properties, ...change });

  /** The typed value's input, under `label`. */
  const valueInput = (label: string) => (
    <Input id={id("value")} label={label} value={value} readOnly={!editable} inputRef={ref("value")} {...error("value")} onChange={(event) => set({ value: event.target.value })} />
  );

  if (!pick) {
    return (
      <div style={grid("minmax(0,1fr) minmax(0,1fr)")}>
        <Input id={id("dimension")} label={text("lucenesuite.client.rules.facet")} value={dimension} readOnly={!editable} {...error("dimension")} onChange={(event) => set({ dimension: event.target.value })} />
        {valueInput(text("lucenesuite.client.rules.facet.value"))}
      </div>
    );
  }

  const selectValue = facetSelectValue(dimension, value, facets ?? [], typed);
  return (
    <div style={grid("minmax(0,1fr) minmax(0,1fr)")}>
      <Select
        id={id("dimension")}
        label={text("lucenesuite.client.rules.facet")}
        value={dimension}
        readOnly={!editable}
        disabled={loading}
        explanationText={loading ? text("lucenesuite.client.common.loading") : undefined}
        {...error("dimension")}
        onChange={(selected) => {
          touch("dimension");
          if ((selected ?? "") !== dimension) {
            setTyped(false);
            set({ dimension: selected ?? "", value: "" });
          }
        }}
      >
        {dimensionOptions(dimension, facets).map((option) => (
          <MenuItem key={option.value} primaryLabel={option.primary} secondaryLabel={option.secondary} value={option.value} selected={option.value === dimension} />
        ))}
      </Select>
      <Stack spacing={Spacing.S}>
        <Select
          id={id("value-choice")}
          label={text("lucenesuite.client.rules.facet.value")}
          value={selectValue}
          readOnly={!editable}
          disabled={loading || dimension === ""}
          explanationText={loading ? text("lucenesuite.client.common.loading") : undefined}
          // With "Other value…" the typed value's input below shows the error.
          {...(facetChoice(dimension, value, facets ?? [], typed) === "other" ? { onBlur: leave("value") } : error("value"))}
          onChange={(selected) => {
            touch("value");
            const next = facetFromSelect(selected, dimension, value, facets ?? []);
            setTyped(next.typed);
            if (next.value !== value) {
              set({ value: next.value });
            }

            if (next.typed) {
              focus("value");
            }
          }}
        >
          {facetValueOptions(dimension, value, facets, typed, locale).map((option) => (
            <MenuItem key={option.value} primaryLabel={option.primary} secondaryLabel={option.secondary} value={option.value} selected={option.value === selectValue} />
          ))}
        </Select>
        {selectValue === TYPED && valueInput(text("lucenesuite.client.rules.facet.typed"))}
      </Stack>
    </div>
  );
};
