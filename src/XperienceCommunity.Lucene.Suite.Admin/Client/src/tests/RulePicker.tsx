import { useEffect, useId, useMemo, useState } from "react";
import { useLocation, useNavigate } from "react-router-dom";
import { Button, ButtonColor, ButtonSize, Icon, Input, Spacing, Spinner, Stack, Tag } from "@kentico/xperience-admin-components";
import { adminHref, latestRequest } from "../query-tester/state.ts";
import { InlineError, usePageCommand } from "../rules/shared";
import { debounce } from "../rules/state.ts";
import { text } from "../text.ts";

/** A rule as the pickers show it (TestRuleOption). */
export interface RuleOption {
  readonly guid: string;
  readonly name: string;
  readonly enabled: boolean;
  readonly editPath: string;
}

/** Props of {@link RulePicker}. */
export interface RulePickerProps {
  readonly label: string;
  /** True lists published rules (to turn off), false the others (to turn on). */
  readonly enabled: boolean;
  readonly explanation?: string;
  /** Shown when nothing is chosen. */
  readonly emptyText?: string;
  /** The chosen rules' GUIDs, in order. */
  readonly chosen: readonly string[];
  /** Rules the picker can't offer: those chosen in either list of the variant. */
  readonly taken: readonly string[];
  /** Every rule known by GUID; a chosen GUID missing here is a deleted rule. */
  readonly known: ReadonlyMap<string, RuleOption>;
  /** The error of each chosen rule, by its position. */
  readonly errors: ReadonlyArray<readonly string[]>;
  readonly editable: boolean;
  readonly onChange: (chosen: string[], picked?: RuleOption) => void;
}

const same = (a: string, b: string) => a.toLowerCase() === b.toLowerCase();

/**
 * A search box over the index's published or unpublished rules with the matches listed below, and the chosen rules as Tags that open the rule and
 * have a remove button. Read-only, it shows the Tags only.
 * @param props The picker's props.
 */
export const RulePicker = (props: RulePickerProps) => {
  const run = usePageCommand();
  const navigate = useNavigate();
  const location = useLocation();
  const request = useMemo(() => latestRequest(), []);
  const [search, setSearch] = useState("");
  const [open, setOpen] = useState(false);
  // undefined while loading, null when the search failed.
  const [matches, setMatches] = useState<readonly RuleOption[] | null>();
  const [attempt, setAttempt] = useState(0);
  const errorId = useId();

  const load = useMemo(
    () =>
      debounce((query: string, enabled: boolean) => {
        void (async () => {
          const { latest, value } = await request((abort) =>
            run<{ rules: RuleOption[] }, { search: string; enabled: boolean }>("SearchRules", { search: query, enabled }, abort),
          );
          if (latest) {
            setMatches(value?.rules ?? null);
          }
        })();
      }, 300),
    [request, run],
  );
  useEffect(() => {
    if (open) {
      setMatches(undefined);
      load(search, props.enabled);
    }
  }, [open, search, props.enabled, attempt, load]);

  const offered = (matches ?? []).filter((rule) => !props.taken.some((guid) => same(guid, rule.guid)));
  const pick = (rule: RuleOption) => props.onChange([...props.chosen, rule.guid], rule);

  return (
    <Stack spacing={Spacing.S}>
      {props.editable ? (
        <div
          onFocus={() => setOpen(true)}
          onBlur={(event) => {
            if (!event.currentTarget.contains(event.relatedTarget as Node | null)) {
              setOpen(false);
            }
          }}
        >
          <Input
            label={props.label}
            explanationText={props.explanation}
            value={search}
            placeholder={text("lucenesuite.client.tests.rules.find")}
            actionElement={<Icon name="xp-magnifier" aria-hidden />}
            onChange={(event) => setSearch(event.target.value)}
          />
          {open && (
            <div aria-live="polite" style={{ marginTop: Spacing.S }}>
              {matches === undefined ? (
                <Spinner />
              ) : matches === null ? (
                <div style={{ display: "flex", alignItems: "center", gap: Spacing.M }}>
                  <span style={{ color: "var(--color-alert-text)" }}>{text("lucenesuite.client.tests.rules.failed")}</span>
                  <Button
                    label={text("lucenesuite.client.common.retry")}
                    size={ButtonSize.S}
                    color={ButtonColor.Secondary}
                    onClick={() => setAttempt((n) => n + 1)}
                  />
                </div>
              ) : offered.length === 0 ? (
                <span style={{ color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.tests.rules.nomatch")}</span>
              ) : (
                <ul style={{ listStyle: "none", margin: 0, padding: 0 }}>
                  {offered.map((rule) => (
                    <li key={rule.guid}>
                      <Button
                        label={text("lucenesuite.client.tests.rules.match", {
                          name: rule.name,
                          status: rule.enabled ? text("lucenesuite.client.tests.rules.enabled") : text("lucenesuite.client.tests.rules.disabled"),
                        })}
                        size={ButtonSize.S}
                        color={ButtonColor.Tertiary}
                        borderless
                        onClick={() => pick(rule)}
                      />
                    </li>
                  ))}
                </ul>
              )}
            </div>
          )}
        </div>
      ) : (
        <span>{props.label}</span>
      )}
      {props.chosen.length === 0 ? (
        props.emptyText && <span style={{ color: "var(--color-text-low-emphasis)" }}>{props.emptyText}</span>
      ) : (
        <div style={{ display: "flex", flexWrap: "wrap", gap: Spacing.S }}>
          {props.chosen.map((guid, n) => {
            const rule = props.known.get(guid.toLowerCase());
            const errors = props.errors[n] ?? [];
            return (
              <div key={guid}>
                <Tag
                  label={rule?.name ?? text("lucenesuite.client.tests.rules.deleted")}
                  onClick={rule ? () => navigate(adminHref(rule.editPath, location.pathname)) : undefined}
                  onRemoveClick={props.editable ? () => props.onChange(props.chosen.filter((_, i) => i !== n)) : undefined}
                  readOnly={!rule && !props.editable}
                />
                {errors.length > 0 && <InlineError id={`${errorId}-${n}`}>{errors.join(" ")}</InlineError>}
              </div>
            );
          })}
        </div>
      )}
    </Stack>
  );
};
