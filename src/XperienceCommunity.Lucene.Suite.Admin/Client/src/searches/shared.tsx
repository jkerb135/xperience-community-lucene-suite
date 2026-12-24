import { useEffect, useMemo, useRef, useState, type CSSProperties, type ReactNode, type RefObject } from "react";
import { useFormFieldValue, usePageCommandProvider, type FormComponentProps } from "@kentico/xperience-admin-base";
import {
  BorderRadius,
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  Headline,
  HeadlineSize,
  Link,
  Spacing,
  Stack,
} from "@kentico/xperience-admin-components";
import { latestRequest } from "../query-tester/state";
import { RemoveButton, isEditable, useFocusTargets, useTouched } from "../rules/shared";
import { debounce, type RuleError } from "../rules/state";
import { draftArguments, errorsAt, focusAfterMove, limitReason, rowOf, type FieldOption, type SearchDraftArguments } from "./state";
import { text } from "../text.ts";

/** Props the server sends to the row components (SearchRowsClientProperties). */
export interface SearchRowsProps extends FormComponentProps<string> {
  readonly fields: readonly FieldOption[];
  readonly maxRows: number;
  readonly maxValues: number;
  readonly maxValueLength: number;
  readonly maxLabelLength: number;
  /** The callout shown, with the rows empty and read-only, when the index's strategy has no registered document. */
  readonly unregistered: string | null;
  /** The stored or submitted search's problems at this component's paths. */
  readonly errors: readonly RuleError[];
}

/** One hit as the admin shows it (SearchHitView); `url` is already checked by the server. */
export interface HitView {
  readonly title: string;
  readonly url: string | null;
  readonly summary: string | null;
}

export const LOW_EMPHASIS: CSSProperties = { color: "var(--color-text-low-emphasis)" };
export const TEXT: CSSProperties = { color: "var(--color-text-default-on-light)" };

/** The rule editor's bordered row block. */
export const BLOCK: CSSProperties = { border: `${Spacing.Micro} solid var(--color-paper-border)`, borderRadius: BorderRadius.RadiusM, padding: Spacing.L };

/** Row controls side by side, stacking once a control would get narrower than 192 px (the 8 px grid's 4 × XXXXL). */
export const STACKING = `repeat(auto-fit, minmax(calc(4 * ${Spacing.XXXXL}), 1fr))`;

export const grid = (columns: string): CSSProperties => ({ display: "grid", gridTemplateColumns: columns, gap: Spacing.L, alignItems: "start" });

/**
 * The current (unsaved) values of the search form's fields that the page's commands take, by field name. Renders the component again when one
 * of them changes.
 */
export const useDraftValues = (): Readonly<Record<string, unknown>> => ({
  Name: useFormFieldValue("Name"),
  PageSize: useFormFieldValue("PageSize"),
  Track: useFormFieldValue("Track"),
  TitleField: useFormFieldValue("TitleField"),
  UrlField: useFormFieldValue("UrlField"),
  SummaryField: useFormFieldValue("SummaryField"),
  ShowOnly: useFormFieldValue("ShowOnly"),
  Filters: useFormFieldValue("Filters"),
  Sorts: useFormFieldValue("Sorts"),
});

/**
 * The editor's problems for one row component: the server's (stored search or failed save) until the page's Validate command answers for
 * the current rows, then Validate's, 400 ms after the last change; stale answers are dropped. A page command, because a form component
 * command puts Save in progress. Read-only viewers never validate (Validate needs Manage searches).
 */
export const useRowErrors = (props: SearchRowsProps, member: "showOnly" | "filters" | "sorts", json: string) => {
  const { executeCommand } = usePageCommandProvider();
  const [errors, setErrors] = useState<readonly RuleError[]>(props.errors ?? []);
  const executeRef = useRef(executeCommand);
  executeRef.current = executeCommand;
  const values = useDraftValues();
  const valuesRef = useRef(values);
  valuesRef.current = values;
  const editable = isEditable(props) && !props.unregistered;

  // A failed save brings the server's problems for the submitted rows.
  useEffect(() => setErrors(props.errors ?? []), [props.errors]);

  const validate = useMemo(() => {
    const request = latestRequest();
    return debounce(async (value: string) => {
      const args = draftArguments(valuesRef.current, { [member]: value });
      const { latest, value: result } = await request((abort) =>
        executeRef.current<{ errors: RuleError[] }, SearchDraftArguments>("Validate", args, undefined, abort),
      );
      if (latest && result) {
        setErrors(errorsAt(result.errors ?? [], member));
      }
    }, 400);
  }, [member]);

  const first = useRef(true);
  useEffect(() => {
    // The loaded rows already carry the server's problems; validate from the first change on.
    if (first.current) {
      first.current = false;
      return;
    }
    if (editable) {
      validate(json);
    }
  }, [json, validate, editable]);

  return errors;
};

/**
 * Touch tracking plus the stored problems: a row the server reported (a needs-attention search, a failed save) shows its errors at once;
 * any other error waits until the user left the control or the row, or a save failed.
 */
export const useVisibleErrors = (props: SearchRowsProps) => {
  const touched = useTouched(props);
  const { touch } = touched;
  useEffect(() => {
    for (const error of props.errors ?? []) {
      touch(rowOf(error.path) ?? error.path);
    }
  }, [props.errors, touch]);
  return touched;
};

/** Focus targets of row components, plus the moves that keep focus on the moved row. */
export const useRowFocus = () => {
  const { ref, focus } = useFocusTargets();
  const buttonRef = (name: string) => ref(name) as RefObject<HTMLButtonElement>;
  const inputRef = (name: string) => ref(name) as RefObject<HTMLInputElement>;
  const afterMove = (index: number, delta: -1 | 1, count: number) => {
    const target = focusAfterMove(index, delta, count);
    focus(`${target.button}-${target.index}`);
  };
  return { buttonRef, inputRef, focus, afterMove };
};

/** A row block: a group named by its level-3 heading, with the row's Up, Down and Remove buttons beside the heading. */
export const RowBlock = ({
  id,
  title,
  name,
  index,
  count,
  editable,
  buttonRef,
  dragHandle,
  onMove,
  onRemove,
  onBlur,
  children,
}: {
  readonly id: string;
  readonly title: string;
  /** Names the row in the buttons' accessible names, unique on the page: "Move filter 1 (Year) up". */
  readonly name: string;
  readonly index: number;
  readonly count: number;
  readonly editable: boolean;
  readonly buttonRef: (name: string) => RefObject<HTMLButtonElement>;
  /** The row's drag handle from SortableList, shown before the heading; omitted for rows that are not dragged. */
  readonly dragHandle?: ReactNode;
  /** Omitted for rows whose order doesn't matter. */
  readonly onMove?: (delta: -1 | 1) => void;
  readonly onRemove: () => void;
  readonly onBlur: (event: React.FocusEvent<HTMLElement>) => void;
  readonly children: ReactNode;
}) => (
  <div role="group" aria-labelledby={`${id}-title`} onBlur={onBlur} style={BLOCK}>
    <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", gap: Spacing.S, marginBottom: Spacing.L }}>
      <div style={{ display: "flex", alignItems: "center", gap: Spacing.XS, minWidth: 0 }}>
        {dragHandle}
        <div role="heading" aria-level={3} id={`${id}-title`} style={TEXT}>
          <Headline size={HeadlineSize.S}>{title}</Headline>
        </div>
      </div>
      {editable && (
        <div style={{ display: "flex", flexWrap: "nowrap", gap: Spacing.XS }}>
          {onMove && (
            <>
              <Button
                icon="xp-arrow-up"
                size={ButtonSize.S}
                color={ButtonColor.Quinary}
                borderless
                aria-label={text("lucenesuite.client.common.moveup.name", { name })}
                title={text("lucenesuite.client.common.moveup")}
                disabled={index === 0}
                buttonRef={buttonRef(`up-${index}`)}
                onClick={() => onMove(-1)}
              />
              <Button
                icon="xp-arrow-down"
                size={ButtonSize.S}
                color={ButtonColor.Quinary}
                borderless
                aria-label={text("lucenesuite.client.common.movedown.name", { name })}
                title={text("lucenesuite.client.common.movedown")}
                disabled={index === count - 1}
                buttonRef={buttonRef(`down-${index}`)}
                onClick={() => onMove(1)}
              />
            </>
          )}
          <RemoveButton label={text("lucenesuite.client.common.remove.name", { name })} buttonRef={buttonRef(`remove-${index}`)} onClick={onRemove} />
        </div>
      )}
    </div>
    <Stack spacing={Spacing.L}>{children}</Stack>
  </div>
);

/**
 * The Add button, and while the limit is reached the reason as visible text: a disabled button can't take focus, so the reason is
 * reachable in reading order instead of a tooltip.
 */
export const AddRow = ({
  label,
  count,
  max,
  reason,
  buttonRef,
  onClick,
}: {
  readonly label: string;
  readonly count: number;
  readonly max: number;
  readonly reason: (max: number) => string;
  readonly buttonRef: RefObject<HTMLButtonElement>;
  readonly onClick: () => void;
}) => {
  const why = limitReason(count, max, reason);
  return (
    <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.M }}>
      <Button label={label} icon="xp-plus" color={ButtonColor.Secondary} disabled={why !== null} buttonRef={buttonRef} onClick={onClick} />
      {why && <span style={LOW_EMPHASIS}>{why}</span>}
    </div>
  );
};

/** The registration callout of an index without a document definition; the row sections then render empty and read-only. */
export const UnregisteredCallout = ({ message }: { readonly message: string }) => (
  <Callout type={CalloutType.QuickTip} placement={CalloutPlacementType.OnPaper}>
    {message}
  </Callout>
);

/** Result cards with the mapped title, link and summary; a link only from the server's checked URL, plain text otherwise. */
export const HitList = ({ hits, label }: { readonly hits: readonly HitView[]; readonly label: string }) => (
  <ul aria-label={label} style={{ listStyle: "none", margin: 0, padding: 0, display: "flex", flexDirection: "column", gap: Spacing.M }}>
    {hits.map((hit, i) => (
      <li key={i} style={BLOCK}>
        <Stack spacing={Spacing.XS}>
          {hit.url ? <Link href={hit.url} text={hit.title} target="_blank" /> : <strong style={TEXT}>{hit.title}</strong>}
          {hit.url && <span style={{ ...LOW_EMPHASIS, overflowWrap: "anywhere" }}>{hit.url}</span>}
          {hit.summary && <span style={TEXT}>{hit.summary}</span>}
        </Stack>
      </li>
    ))}
  </ul>
);
