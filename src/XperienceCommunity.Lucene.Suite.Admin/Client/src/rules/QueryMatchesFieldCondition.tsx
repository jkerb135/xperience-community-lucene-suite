import { Input, MenuItem, Select } from "@kentico/xperience-admin-components";
import type { EntryControlProps } from "./conditions";
import { grid } from "./shared";
import { text } from "../text.ts";

/** The rule edit pages' IndexFields command answer. */
export interface IndexFieldsResult {
  readonly fields: string[];
  readonly readable: boolean;
}

/**
 * The "query matches a field" condition's control: the field, picked from the index's fields (a stored field the index no longer holds stays
 * listed and is marked), or typed when the index lists none or could not be read.
 * @param fields The index's fields: undefined while loading, null when the command failed.
 */
export const QueryMatchesFieldCondition = ({ properties, onChange, editable, id, error, touch, fields: result }: EntryControlProps & { readonly fields: IndexFieldsResult | null | undefined }) => {
  const field = typeof properties.field === "string" ? properties.field : "";
  const loading = result === undefined;
  /** Saves the settings with `value` as the field. */
  const set = (value: string) => onChange({ ...properties, field: value });

  // An index never built (or emptied) lists no fields either; the editor then types the name.
  if (!loading && !(result?.readable && result.fields.length > 0)) {
    return (
      <div style={grid("minmax(0,1fr) minmax(0,1fr)")}>
        <Input
          id={id("field")}
          label={text("lucenesuite.client.rules.field")}
          explanationText={text("lucenesuite.client.rules.fields.failed")}
          value={field}
          readOnly={!editable}
          {...error("field")}
          onChange={(event) => set(event.target.value)}
        />
      </div>
    );
  }

  const fields = result?.fields ?? [];
  const options = field === "" || fields.includes(field) ? fields : [...fields, field];
  return (
    <div style={grid("minmax(0,1fr) minmax(0,1fr)")}>
      <Select
        id={id("field")}
        label={text("lucenesuite.client.rules.field")}
        value={field}
        readOnly={!editable}
        disabled={loading}
        explanationText={loading ? text("lucenesuite.client.common.loading") : undefined}
        {...error("field")}
        onChange={(value) => {
          touch("field");
          set(value ?? "");
        }}
      >
        {options.map((option) => (
          <MenuItem
            key={option}
            primaryLabel={option}
            secondaryLabel={!loading && !fields.includes(option) ? text("lucenesuite.client.rules.facet.stale") : undefined}
            value={option}
            selected={option === field}
          />
        ))}
      </Select>
    </div>
  );
};
