import { Spacing, Stack, TextArea } from "@kentico/xperience-admin-components";
import { accessError, accessFields, accessOf, accessSentences, withAccess, type AccessFilter, type AssumedAccess } from "./access";
import { DateBoundInput } from "../searches/DateBoundInput";
import { text } from "../text.ts";

const LOW_EMPHASIS = { color: "var(--color-text-low-emphasis)" } as const;

/**
 * The site's access filters as a list: each with its class name and what it lets through, or why it shows nothing. The list sets its own
 * text color, because text directly on an admin page inherits red.
 */
export const AccessFilterList = ({ filters }: { readonly filters: readonly AccessFilter[] }) => (
  // A Stack's gap is a margin on its child, which the list's own margin would cancel.
  <div>
    <ul style={{ color: "var(--color-text-default-on-light)", display: "grid", gap: Spacing.S, listStyle: "none", margin: 0, padding: 0, overflowWrap: "anywhere" }}>
      {filters.map((filter, index) => (
        <li key={`${filter.name}-${index}`}>
          <strong>{filter.name}</strong>
          {accessSentences(filter).map((sentence) => (
            <div key={sentence}>{sentence}</div>
          ))}
        </li>
      ))}
    </ul>
  </div>
);

interface AssumedAccessFieldsProps {
  readonly filters: readonly AccessFilter[];
  readonly assumed: readonly AssumedAccess[];
  readonly onChange: (assumed: readonly AssumedAccess[]) => void;
}

/** The site's access filters and, for each field they test, the values to assume instead of the filters' own: one per line, or a range of days. */
export const AssumedAccessFields = ({ filters, assumed, onChange }: AssumedAccessFieldsProps) => (
  <Stack spacing={Spacing.L}>
    <span style={LOW_EMPHASIS}>{text("lucenesuite.client.access.intro")}</span>
    <AccessFilterList filters={filters} />
    {accessFields(filters).map(({ name, isDate }) => {
      const access = accessOf(assumed, name);
      const error = accessError(access);
      return isDate ? (
        // A nested Stack takes its own gap above it instead of the outer one's.
        <div key={name}>
          <Stack spacing={Spacing.S}>
            <div style={{ display: "grid", gridTemplateColumns: "repeat(auto-fit, minmax(200px, 1fr))", gap: Spacing.M, alignItems: "start" }}>
              <DateBoundInput
                id={`assumed-access-${name}-from`}
                label={text("lucenesuite.client.access.from", { field: name })}
                value={access.from}
                onChange={(from) => onChange(withAccess(assumed, name, { from }))}
              />
              <DateBoundInput
                id={`assumed-access-${name}-to`}
                label={text("lucenesuite.client.access.to", { field: name })}
                value={access.to}
                validationMessage={error}
                onChange={(to) => onChange(withAccess(assumed, name, { to }))}
              />
            </div>
            <span style={{ ...LOW_EMPHASIS, fontSize: "smaller" }}>{text("lucenesuite.client.access.dates.hint")}</span>
          </Stack>
        </div>
      ) : (
        <TextArea
          key={name}
          label={text("lucenesuite.client.access.values", { field: name })}
          explanationText={text("lucenesuite.client.access.values.hint")}
          value={access.values.join("\n")}
          minRows={2}
          maxRows={8}
          invalid={error !== undefined}
          validationMessage={error}
          onChange={(event) => onChange(withAccess(assumed, name, { values: event.target.value.split("\n") }))}
        />
      );
    })}
  </Stack>
);
