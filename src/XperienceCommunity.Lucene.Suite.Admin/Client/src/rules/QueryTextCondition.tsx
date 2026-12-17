import { Input, MenuItem, Select } from "@kentico/xperience-admin-components";
import { anchoringOptions, type EntryControlProps } from "./conditions";
import { grid } from "./shared";
import { text } from "../text.ts";

/**
 * The query text condition's controls: how the query must match (is, starts with, ends with, contains) and the words. Stored settings
 * without a match (every query) show no choice until the editor picks one.
 */
export const QueryTextCondition = ({ properties, onChange, editable, id, error, touch }: EntryControlProps) => {
  const anchoring = typeof properties.anchoring === "string" ? properties.anchoring : "";
  const pattern = typeof properties.pattern === "string" ? properties.pattern : "";
  return (
    <div style={grid("minmax(0,1fr) minmax(0,2fr)")}>
      <Select
        id={id("anchoring")}
        label={text("lucenesuite.client.querytester.query")}
        value={anchoring}
        readOnly={!editable}
        {...error("anchoring")}
        onChange={(value) => {
          touch("anchoring");
          onChange({ ...properties, anchoring: value || undefined });
        }}
      >
        {anchoringOptions().map((option) => (
          <MenuItem key={option.value} primaryLabel={option.label} value={option.value} selected={option.value === anchoring} />
        ))}
      </Select>
      <Input
        id={id("pattern")}
        label={text("lucenesuite.client.rules.querytext.words")}
        value={pattern}
        readOnly={!editable}
        explanationText={anchoring === "is" ? text("lucenesuite.client.rules.pattern.is") : text("lucenesuite.client.rules.pattern.words")}
        {...error("pattern")}
        onChange={(event) => onChange({ ...properties, pattern: event.target.value })}
      />
    </div>
  );
};
