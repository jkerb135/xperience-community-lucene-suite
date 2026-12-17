import { useEffect, useMemo, useRef, useState, type FocusEvent, type SyntheticEvent } from "react";
import { DateTimeInput, FormItemWrapper, Spacing, Stack } from "@kentico/xperience-admin-components";
import { InlineError } from "../rules/shared";
import { LOW_EMPHASIS } from "./shared";
import { fromIsoDate, toIsoDate } from "./state";
import { text } from "../text.ts";

interface DateBoundInputProps {
  /** Unique on the page; the texts' ids derive from it. */
  readonly id: string;
  readonly label: string;
  /** The ISO date (yyyy-MM-dd), or "" for none. */
  readonly value: string;
  readonly readOnly?: boolean;
  readonly explanationText?: string;
  /** The bound's problem, once it may show. */
  readonly validationMessage?: string;
  readonly onBlur?: (event: FocusEvent<HTMLElement>) => void;
  /** Receives the picked ISO date, or "" when the date is cleared or loses its day, month or year. */
  readonly onChange: (value: string) => void;
}

/** How much of a picker's day, month and year is filled in; a read-only picker, which has no editable parts, counts as "empty". */
const filled = (group: HTMLElement | null): "empty" | "incomplete" | "complete" => {
  const parts = [...(group?.querySelectorAll("[role=spinbutton]") ?? [])];
  const empty = parts.filter((part) => part.hasAttribute("data-placeholder")).length;
  return empty === parts.length ? "empty" : empty > 0 ? "incomplete" : "complete";
};

/**
 * One side of a date range: a clearable date picker in UTC, so the day is the same in every browser. The native picker has no explanation or
 * validation props, so both texts show under it and describe the group around it. Its own label would sit inside the box, hence the wrapper's.
 * An incomplete date is no limit: `onChange` gets "" as soon as one part is empty, and leaving the box then empties it with a message.
 */
export const DateBoundInput = ({ id, label, value, readOnly, explanationText, validationMessage, onBlur, onChange }: DateBoundInputProps) => {
  const group = useRef<HTMLDivElement>(null);
  const focused = useRef(false);
  // The last complete date while a part is empty, when `value` is "": without it the picker would empty the other parts too.
  const [kept, setKept] = useState("");
  const latest = useRef({ value, kept, onChange });
  latest.current = { value, kept, onChange };
  // The picker keeps the parts typed so far to itself; a new key starts it empty.
  const [pickerKey, setPickerKey] = useState(0);
  const [removed, setRemoved] = useState(false);

  // The picker reports complete dates only, so an emptied part shows just in its markup.
  useEffect(() => {
    const observer = new MutationObserver(() => {
      const state = filled(group.current);
      if (state !== "empty") {
        setRemoved(false);
      }
      if (state === "incomplete" && latest.current.value !== "") {
        setKept(latest.current.value);
        latest.current.onChange("");
      } else if (state === "complete" && latest.current.kept !== "") {
        // The picker shows its last complete date again without reporting it: typed again it is a limit, brought back by the calendar it is not.
        if (document.activeElement?.matches("[role=spinbutton]")) {
          latest.current.onChange(latest.current.kept);
        } else {
          setRemoved(true);
        }
        setKept("");
      }
    });
    observer.observe(group.current!, { subtree: true, attributeFilter: ["data-placeholder"] });
    return () => observer.disconnect();
  }, []);

  /** Empties an incomplete picker once focus has left it. React's focus events also come from the calendar, which is rendered outside the group. */
  const leave = (event: FocusEvent<HTMLElement>) => {
    onBlur?.(event);
    focused.current = false;
    const left = event.target;
    setTimeout(() => {
      // Switching to another window blurs the part too, but it stays the document's active element.
      if (!focused.current && document.activeElement !== left && filled(group.current) === "incomplete") {
        setKept("");
        setPickerKey((key) => key + 1);
        setRemoved(true);
      }
    });
  };

  /**
   * Empties an incomplete picker before its calendar opens. The picker would put its last complete date back, and the calendar would start at that
   * date's year, such as 2 after deleting 2026.
   */
  const beforeCalendar = (event: SyntheticEvent<HTMLElement>, opens: boolean) => {
    if (opens && kept !== "" && (event.target as Element).closest("[aria-haspopup=dialog]")) {
      setKept("");
      setRemoved(true);
    }
  };

  const shown = value || kept;
  // Memoized, because a picker rendered again puts its last complete date back in place of the parts typed so far.
  const picker = useMemo(
    () => (
      <DateTimeInput
        key={pickerKey}
        value={fromIsoDate(shown)}
        timeZone="UTC"
        showTime={false}
        allowClear
        readOnly={readOnly}
        onChange={(date) => {
          setKept("");
          setRemoved(false);
          latest.current.onChange(toIsoDate(date));
        }}
      />
    ),
    [pickerKey, shown, readOnly],
  );

  return (
    <div
      ref={group}
      role="group"
      aria-label={label}
      aria-describedby={explanationText ? `${id}-explanation ${id}-error` : `${id}-error`}
      onFocus={() => {
        focused.current = true;
      }}
      onBlur={leave}
      onPointerDownCapture={(event) => beforeCalendar(event, true)}
      onKeyDownCapture={(event) => beforeCalendar(event, event.key === "Enter" || event.key === " ")}
    >
      <FormItemWrapper label={label}>
        <Stack spacing={Spacing.XS}>
          {picker}
          {explanationText && (
            <span id={`${id}-explanation`} style={{ ...LOW_EMPHASIS, fontSize: "smaller" }}>
              {explanationText}
            </span>
          )}
          <InlineError id={`${id}-error`}>
            {validationMessage ?? (removed && value === "" ? text("lucenesuite.client.searches.date.removed") : undefined)}
          </InlineError>
        </Stack>
      </FormItemWrapper>
    </div>
  );
};
