import { useEffect, useMemo, useRef, useState } from "react";
import { usePageCommandProvider } from "@kentico/xperience-admin-base";
import { FormItemWrapper, Spacing, Stack } from "@kentico/xperience-admin-components";
import { PropertiesFields } from "./PropertiesFields";
import { postedValues, type PropertyItem } from "./properties";
import { debounce } from "./state";
import { text } from "../text.ts";

/** The local storage entry that shows the preview in this browser when set to 1. */
const ENABLED = "lucenesuite.propertiesPreview";
/** The session storage entry holding the last valid values, so a reload shows them loaded back. */
const STORED = "lucenesuite.propertiesPreview.stored";

/** Whether this browser opted in to the properties preview; false where storage is unavailable. */
export const propertiesPreviewEnabled = (): boolean => {
  try {
    return localStorage.getItem(ENABLED) === "1";
  } catch {
    return false;
  }
};

/**
 * A sample properties class rendered by the rule editor's field renderer: loaded from the page's preview command with the values last
 * stored in this browser session, validated by the server 400 ms after each change. The stored JSON shows below the fields; nothing
 * reaches the rule.
 * @param editable Whether the fields take input.
 * @param idPrefix Makes the inputs' ids unique on the page.
 */
export const PropertiesPreview = ({ editable, idPrefix }: { readonly editable: boolean; readonly idPrefix: string }) => {
  const { executeCommand } = usePageCommandProvider();
  // executeCommand's identity changes with the form values; loading and validating must not repeat with it.
  const executeRef = useRef(executeCommand);
  executeRef.current = executeCommand;
  const [items, setItems] = useState<readonly PropertyItem[]>([]);
  const [edits, setEdits] = useState<Readonly<Record<string, unknown>>>({});
  const [errors, setErrors] = useState<Readonly<Record<string, string>>>();
  const [stored, setStored] = useState(() => sessionStorage.getItem(STORED));

  useEffect(() => {
    void executeRef
      .current<{ items: PropertyItem[] }, { stored: unknown }>("PropertiesPreviewForm", { stored: stored ? JSON.parse(stored) : null })
      .then((result) => setItems(result?.items ?? []));
    // Loads once; later values are validated, not reloaded.
  }, []);

  const validate = useMemo(
    () =>
      debounce(async (values: Record<string, unknown>) => {
        const result = await executeRef.current<{ values: unknown; errors: Record<string, string> }, { values: Record<string, unknown> }>(
          "PropertiesPreviewValidate",
          { values },
        );
        setErrors(result?.errors ?? {});
        if (result?.values != null) {
          const json = JSON.stringify(result.values);
          sessionStorage.setItem(STORED, json);
          setStored(json);
        }
      }, 400),
    [],
  );

  const values = postedValues(items, edits);
  const change = (name: string, value: unknown) => {
    const next = { ...edits, [name]: value };
    setEdits(next);
    validate(postedValues(items, next));
  };

  return (
    <FormItemWrapper label={text("lucenesuite.client.rules.properties.preview")}>
      <Stack spacing={Spacing.M}>
        <PropertiesFields items={items} values={values} errors={errors} editable={editable} idPrefix={idPrefix} onChange={change} />
        <pre style={{ whiteSpace: "pre-wrap", margin: 0 }}>{stored ?? ""}</pre>
      </Stack>
    </FormItemWrapper>
  );
};
