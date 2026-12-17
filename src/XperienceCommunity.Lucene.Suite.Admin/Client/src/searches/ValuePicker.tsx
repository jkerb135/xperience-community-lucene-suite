import { useEffect, useMemo, useRef, useState } from "react";
import { useGlobalization, usePageCommandProvider } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  Callout,
  CalloutPlacementType,
  CalloutType,
  Checkbox,
  Inline,
  Input,
  NotificationBarAlert,
  SidePanel,
  SidePanelSize,
  Spacing,
  Spinner,
  Stack,
} from "@kentico/xperience-admin-components";
import { latestRequest } from "../query-tester/state";
import { keepEnterInside } from "../rules/shared";
import { debounce } from "../rules/state";
import { LOW_EMPHASIS } from "./shared";
import { pickerLabel, pickerValues, toggleValue, typedValue, valueLimit, type PickerResult } from "./state";
import { text } from "../text.ts";

/** The FieldValues command's arguments (SearchFieldValuesArguments). */
interface FieldValuesArguments {
  readonly field: string;
  readonly search: string;
  /** Exact values to look up: the typed text and the chosen values. */
  readonly check: readonly string[];
}

/** What the open panel edits. */
interface Draft {
  readonly field: string;
  readonly search: string;
  readonly chosen: readonly string[];
}

// Module-level so the callback ref is stable: focuses the search field once, when the panel content mounts.
const focusInputOnMount = (element: HTMLElement | null) => element?.querySelector("input")?.focus();

/** The search box's id, also used to return focus to it. */
const searchId = (field: string) => `value-picker-${field}-search`;

interface ValuePickerProps {
  /** The field's Lucene name; undefined while the panel is closed. */
  readonly field: string | undefined;
  readonly fieldLabel: string;
  /** The row's values when the panel opened. */
  readonly initial: readonly string[];
  readonly maxValues: number;
  readonly maxValueLength: number;
  readonly onApply: (values: string[]) => void;
  /** Every close path (X, Escape, Cancel, Apply) ends here; the opener returns focus. */
  readonly onClose: () => void;
}

/**
 * The show-only value picker (the rule editor's item picker UI): the field's 12 most frequent values with counts, a search over all its
 * values as you type, and the typed text as a value, with a warning when no document has it. Reads through the page's FieldValues command;
 * changes nothing until Apply.
 */
export const ValuePicker = ({ field, fieldLabel, initial, maxValues, maxValueLength, onApply, onClose }: ValuePickerProps) => {
  const { uiLocale: locale } = useGlobalization();
  const { executeCommand } = usePageCommandProvider();
  const executeRef = useRef(executeCommand);
  executeRef.current = executeCommand;
  // undefined while loading.
  const [result, setResult] = useState<PickerResult>();
  const [draft, setDraft] = useState<Draft>({ field: "", search: "", chosen: [] });
  // The newest draft, so a delayed load reads the values chosen while it waited.
  const draftRef = useRef(draft);
  const { search, chosen } = draft;

  /** Changes part of the draft, for the next render and for a load that starts before it. */
  const change = (next: Partial<Draft>) => {
    draftRef.current = { ...draftRef.current, ...next };
    setDraft(draftRef.current);
  };

  const load = useMemo(() => {
    const request = latestRequest();
    const run = async () => {
      setResult(undefined);
      const current = draftRef.current;
      const searched = current.search.trim();
      const { latest, value } = await request((abort) =>
        executeRef.current<Omit<PickerResult, "search">, FieldValuesArguments>(
          "FieldValues",
          // The typed text first: the server reads only as many values as a condition holds, plus one.
          { field: current.field, search: searched, check: searched === "" ? current.chosen : [searched, ...current.chosen] },
          undefined,
          abort,
        ),
      );
      if (latest) {
        setResult({ ...(value ?? { values: [], missing: [], error: text("lucenesuite.client.searches.values.failed") }), search: searched });
      }
    };
    return { now: run, typing: debounce(run, 300) };
  }, []);

  useEffect(() => {
    if (field !== undefined) {
      change({ field, search: "", chosen: initial });
      void load.now();
    }
    // Reset only when the panel opens for a field; `initial` is a snapshot of that moment.
  }, [field, load]);

  const full = chosen.length >= maxValues;
  const typed = typedValue(search, result, chosen, maxValueLength);
  const noValues = result !== undefined && !result.error && result.values.length === 0 && result.search === "";

  return (
    <SidePanel
      headline={
        <span role="heading" aria-level={2}>
          {text("lucenesuite.client.searches.values.headline", { field: fieldLabel })}
        </span>
      }
      size={SidePanelSize.Stackable}
      isVisible={field !== undefined}
      tooltips={{ close: text("lucenesuite.client.common.close") }}
      onClose={onClose}
      footer={
        <div style={{ display: "flex", justifyContent: "flex-end", width: "100%" }}>
          <Inline spacingX={Spacing.S}>
            <Button label={text("lucenesuite.client.common.cancel")} color={ButtonColor.Secondary} onClick={onClose} />
            <Button label={text("lucenesuite.client.searches.values.apply", { number: chosen.length })} color={ButtonColor.Primary} onClick={() => onApply([...chosen])} />
          </Inline>
        </div>
      }
    >
      {field !== undefined && (
        <div ref={focusInputOnMount} onKeyDown={keepEnterInside()}>
          <Stack spacing={Spacing.L}>
            <div>
              <div role="search">
                <Input
                  id={searchId(field)}
                  label={text("lucenesuite.client.searches.values.search")}
                  explanationText={text("lucenesuite.client.searches.values.search.explanation", { max: 12 })}
                  value={search}
                  onChange={(event) => {
                    change({ search: event.target.value });
                    load.typing();
                  }}
                />
              </div>
              {/* Always rendered, so screen readers announce a message that appears in it. */}
              <div role="status" style={noValues || typed?.missing ? { marginTop: Spacing.L } : undefined}>
                {noValues && <span style={LOW_EMPHASIS}>{text("lucenesuite.client.searches.values.none")}</span>}
                {typed?.missing && (
                  <Callout type={CalloutType.FriendlyWarning} placement={CalloutPlacementType.OnPaper}>
                    {text("lucenesuite.client.searches.values.missing", { value: typed.value })}
                  </Callout>
                )}
              </div>
            </div>
            {typed && (
              <div>
                <Button
                  label={text("lucenesuite.client.searches.values.use", { value: typed.value })}
                  color={ButtonColor.Secondary}
                  disabled={full}
                  onClick={() => {
                    change({ search: "", chosen: toggleValue(chosen, typed.value, true, maxValues) });
                    void load.now();
                    // The button is gone after the click.
                    document.getElementById(searchId(field))?.focus();
                  }}
                />
              </div>
            )}
            {full && <span style={LOW_EMPHASIS}>{valueLimit(maxValues)}</span>}
            {result?.error && <NotificationBarAlert>{result.error}</NotificationBarAlert>}
            {result === undefined && <Spinner />}
            {result !== undefined && (
              <div role="group" aria-label={text("lucenesuite.client.searches.values")}>
                <Stack spacing={Spacing.S}>
                  {pickerValues(result, chosen).map((item) => {
                    const checked = chosen.includes(item.value);
                    return (
                      <Checkbox
                        key={item.value}
                        label={pickerLabel(item, locale)}
                        checked={checked}
                        disabled={!checked && full}
                        onChange={(_, on) => change({ chosen: toggleValue(chosen, item.value, on, maxValues) })}
                      />
                    );
                  })}
                </Stack>
              </div>
            )}
          </Stack>
        </div>
      )}
    </SidePanel>
  );
};
