import { useEffect, useState } from "react";
import { DateTimeRangeInput, Spacing } from "@kentico/xperience-admin-components";
import { addDays, rangeProblem, toDay, toPickerDate, type DayRange } from "./report.ts";
import { FontSize } from "../layout.ts";
import { text } from "../text.ts";

/** How long the field waits after a change: each typed digit is one, and a half-typed date is not a range to load. */
const SETTLE_MS = 800;

interface CustomRangeProps {
  readonly range: DayRange;
  readonly today: string;
  readonly maxDays: number;
  /** Receives a new range the server accepts. */
  readonly onRange: (range: DayRange) => void;
}

/** The calendar field for the user's own range. It applies a range once the user stops changing it, and says why it refuses one. */
export const CustomRange = ({ range, today, maxDays, onRange }: CustomRangeProps) => {
  // What the field shows until it is applied; null while it shows the page's range.
  const [picked, setPicked] = useState<{ readonly from: Date; readonly to: Date } | null>(null);
  const [problem, setProblem] = useState<string | null>(null);

  // The range was changed elsewhere, such as with the arrows.
  useEffect(() => {
    setPicked(null);
    setProblem(null);
  }, [range]);

  useEffect(() => {
    if (!picked) {
      return;
    }
    const timer = setTimeout(() => {
      const next = { from: toDay(picked.from), to: toDay(picked.to) };
      const refused = rangeProblem(next, today, maxDays);
      setProblem(refused);
      if (refused === null && (next.from !== range.from || next.to !== range.to)) {
        onRange(next);
      }
    }, SETTLE_MS);
    return () => clearTimeout(timer);
    // Only a change of the field starts the wait again, not a new drawing of the page.
  }, [picked]);

  return (
    <div role="group" aria-label={text("lucenesuite.client.reports.customrange")}>
      <DateTimeRangeInput
        value={picked ?? { from: toPickerDate(range.from), to: toPickerDate(range.to) }}
        minDate={toPickerDate(addDays(today, 1 - maxDays))}
        maxDate={toPickerDate(today)}
        showTime={false}
        onChange={(value) => value && setPicked(value)}
      />
      <div role="alert" style={{ color: "var(--color-alert-text)", fontSize: FontSize.S, marginTop: problem ? Spacing.XS : undefined }}>
        {problem}
      </div>
    </div>
  );
};
