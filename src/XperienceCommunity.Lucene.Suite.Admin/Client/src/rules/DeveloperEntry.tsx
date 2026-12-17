import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { Button, ButtonColor, ButtonSize, NotificationBarAlert, Spinner } from "@kentico/xperience-admin-components";
import { latestRequest } from "../query-tester/state";
import { visuallyHidden } from "../reports/dashboard";
import { jsonName, withEdits } from "./conditions";
import { PropertiesFields } from "./PropertiesFields";
import { errorOf, postedValues, type PropertyItem } from "./properties";
import { usePageCommand } from "./shared";
import { text } from "../text.ts";

/** The RuleEntryForm command's answer. */
interface EntryForm {
  readonly items: PropertyItem[];
  readonly error: string | null;
}

/** The RuleEntryValidate command's answer. */
interface EntryValidation {
  readonly errors: Readonly<Record<string, string>>;
  readonly error: string | null;
}

/**
 * A developer's condition's or action's settings form: loaded from the type's properties class with the stored values, shown with PropertiesFields,
 * checked with the type's rules whenever focus leaves a field. Edits are saved under the stored member names; fields left alone keep their
 * stored values as they are.
 * @param kind Whether the entry is a condition or an action.
 * @param type The registered type's identifier.
 * @param name The type's display name, for the loading and failure texts.
 * @param properties The stored settings.
 * @param onChange Saves the settings with the editor's edits.
 * @param editable Whether the fields take input.
 * @param idPrefix Makes the fields' ids unique on the page.
 * @param serverError The save check's visible error of a stored member, by its stored name; undefined when there is none.
 */
export const DeveloperEntry = ({
  kind,
  type,
  name,
  properties,
  onChange,
  editable,
  idPrefix,
  serverError,
}: {
  readonly kind: "condition" | "action";
  readonly type: string;
  readonly name: string;
  readonly properties: unknown;
  readonly onChange: (properties: Record<string, unknown>) => void;
  readonly editable: boolean;
  readonly idPrefix: string;
  readonly serverError: (member: string) => string | undefined;
}) => {
  const run = usePageCommand();
  // The form is loaded with the settings stored when the entry was opened; later edits live in `edits`.
  const stored = useRef(properties);
  const [form, setForm] = useState<EntryForm | null>();
  const [edits, setEdits] = useState<Readonly<Record<string, unknown>>>({});
  const [validated, setValidated] = useState<Readonly<Record<string, string>>>();
  const request = useMemo(() => latestRequest(), []);

  /** Loads the settings form holding the stored settings. */
  const load = useCallback(async () => {
    setForm(undefined);
    try {
      setForm((await run<EntryForm, object>("RuleEntryForm", { kind, type, stored: stored.current ?? null })) ?? null);
    } catch {
      setForm(null);
    }
  }, [run, kind, type]);

  useEffect(() => {
    void load();
  }, [load]);

  if (form === undefined) {
    return (
      <div role="status">
        <Spinner />
        <span style={visuallyHidden}>{text("lucenesuite.client.rules.entry.loading")}</span>
      </div>
    );
  }

  if (form === null || form.error) {
    return (
      <NotificationBarAlert
        actions={editable ? <Button label={text("lucenesuite.client.common.retry")} size={ButtonSize.S} color={ButtonColor.Secondary} onClick={() => void load()} /> : undefined}
      >
        {text("lucenesuite.client.rules.entry.failed", { type: name })}
      </NotificationBarAlert>
    );
  }

  const items = form.items.filter((item) => item.name);
  if (items.length === 0) {
    return <span style={{ color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.rules.entry.nosettings", { type: name })}</span>;
  }

  /** Checks the edited values with the type's rules and shows each field's error; a newer check drops an older answer. */
  const validate = async (values: Readonly<Record<string, unknown>>) => {
    const { latest, value } = await request((abort) =>
      run<EntryValidation, object>("RuleEntryValidate", { kind, type, values: postedValues(items, values) }, abort),
    );
    if (latest && value) {
      setValidated(value.errors);
    }
  };

  // The save check's error first: it is the newest after an edit; then the type's own check, or the stored value's rules before it ran.
  const errors: Record<string, string> = {};
  for (const item of items) {
    const message = serverError(jsonName(item.name!)) ?? (validated ? validated[item.name!] : errorOf(item, undefined));
    if (message) {
      errors[item.name!] = message;
    }
  }

  return (
    <div onBlur={editable ? () => void validate(edits) : undefined}>
      <PropertiesFields
        items={items}
        values={postedValues(items, edits)}
        errors={errors}
        editable={editable}
        idPrefix={idPrefix}
        onChange={(field, value) => {
          const next = { ...edits, [field]: value };
          setEdits(next);
          onChange(withEdits(properties, { [field]: value }));
        }}
      />
    </div>
  );
};
