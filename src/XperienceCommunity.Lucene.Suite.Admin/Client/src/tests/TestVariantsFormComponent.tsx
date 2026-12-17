import { useEffect, useId, useMemo, useRef, useState } from "react";
import type { FormComponentProps } from "@kentico/xperience-admin-base";
import {
  BorderRadius,
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  FormItemWrapper,
  Headline,
  HeadlineSize,
  Input,
  MenuItem,
  Paper,
  PaperElevation,
  Select,
  Spacing,
  Stack,
  Switch,
  SwitchSize,
  Tooltip,
} from "@kentico/xperience-admin-components";
import { FieldWeightsFormComponent } from "../index-settings/FieldWeightsFormComponent";
import { RankingMethodSelect, type RankingMethodOption } from "../index-settings/RankingMethodFormComponent";
import { visuallyHidden } from "../reports/dashboard";
import { openTarget } from "../reports/QueryTable";
import {
  AddButton,
  InlineError,
  ROW_ACTION_STYLE,
  RemoveButton,
  fieldError,
  grid,
  isEditable,
  useFocusTargets,
  usePageCommand,
  useTouched,
} from "../rules/shared";
import { debounce, replaceAt, type RuleError } from "../rules/state.ts";
import { LOW_EMPHASIS, TEXT } from "../searches/shared";
import { text } from "../text.ts";
import { RulePicker, type RuleOption } from "./RulePicker";
import {
  CONTROL,
  addReason,
  addVariant,
  blockErrors,
  changesNothing,
  errorsAt,
  errorsUnder,
  keyLabel,
  listErrors,
  parseVariants,
  removeReason,
  removeVariant,
  serializeVariants,
  settingPath,
  splitEvenly,
  splitText,
  type SettingKind,
  type VariantDraft,
} from "./variants.ts";

/** An index setting a variant can change (TestSettingOption). */
interface SettingOption {
  readonly key: string;
  readonly label: string;
  readonly kind: SettingKind;
  readonly min?: number | null;
  readonly max?: number | null;
  readonly decimal: boolean;
  /** The index's value in force now, as text. */
  readonly current: string;
}

/** Props the server sends to the variants editor (TestVariantsClientProperties). */
interface TestVariantsProps extends FormComponentProps<string> {
  readonly keys: readonly string[];
  readonly minVariants: number;
  readonly methods: readonly RankingMethodOption[];
  readonly settings: readonly SettingOption[];
  readonly rules: readonly RuleOption[];
  readonly hasRules: boolean;
  readonly availableFields: string[];
  readonly maxFields: number;
  readonly maxFieldNameLength: number;
  readonly maxWeight: number;
  readonly errors: readonly RuleError[];
  /** "running" locks the variants and split but not the names; "ended" locks everything. */
  readonly locked?: "running" | "ended" | null;
  readonly testId?: number | null;
  readonly testerPath?: string | null;
}

/**
 * A button with the kit's tooltip. A disabled button's reason is also visually hidden text the button names as its description, so a keyboard
 * or screen reader user gets it too.
 * @param tooltip The tooltip, which is the reason while disabled.
 * @param reasonId Id of the hidden reason.
 */
const TooltipButton = ({
  tooltip,
  reasonId,
  disabled,
  buttonRef,
  children,
}: {
  readonly tooltip: string;
  readonly reasonId: string;
  readonly disabled: boolean;
  readonly buttonRef: React.RefObject<HTMLButtonElement>;
  readonly children: React.ReactElement;
}) => {
  // Button takes no aria-describedby prop; it is set on the native button.
  useEffect(() => {
    if (disabled) {
      buttonRef.current?.setAttribute("aria-describedby", reasonId);
    } else {
      buttonRef.current?.removeAttribute("aria-describedby");
    }
  }, [buttonRef, disabled, reasonId]);
  return (
    <>
      {/* A disabled button gets no pointer events, so the tooltip hangs on a wrapper. */}
      <Tooltip tooltipText={tooltip}>
        <span style={{ display: "inline-flex" }}>{children}</span>
      </Tooltip>
      {disabled && (
        <span id={reasonId} style={visuallyHidden}>
          {tooltip}
        </span>
      )}
    </>
  );
};

/**
 * The variants a test compares: the split line with Split evenly, one fieldset per variant (name, traffic and, for B–D, ranking method, index
 * settings and rules), Add variant and Remove variant. The form's other values are checked with the server's test checks while editing; errors
 * show under their control once its block was left or a save failed, and a saved test's problems show at once.
 * @param props The form component's props.
 */
export const TestVariantsFormComponent = (props: TestVariantsProps) => {
  const keys = props.keys ?? [];
  const kinds = useMemo(() => Object.fromEntries((props.settings ?? []).map((setting) => [setting.key, setting.kind])), [props.settings]);
  const [variants, setVariants] = useState<VariantDraft[]>(() => parseVariants(props.value) ?? []);
  const sent = useRef(props.value);
  useEffect(() => {
    if (props.value !== sent.current) {
      sent.current = props.value;
      setVariants(parseVariants(props.value) ?? []);
    }
  }, [props.value]);

  const [errors, setErrors] = useState<readonly RuleError[]>(props.errors ?? []);
  useEffect(() => setErrors(props.errors ?? []), [props.errors]);
  // A saved test's problems show at once, as after a failed save.
  const [storedProblems] = useState(() => (props.errors ?? []).length > 0);
  const { visible, leaveGroup } = useTouched(props);
  const shown = (path: string) => storedProblems || visible(path);

  const editable = isEditable(props) && props.locked !== "ended";
  const structureEditable = editable && !props.locked;
  const run = usePageCommand();
  const validate = useMemo(
    () =>
      debounce((name: unknown, json: string) => {
        void run<{ errors: RuleError[] }, { name: string; variants: string }>("ValidateTest", {
          name: typeof name === "string" ? name : "",
          variants: json,
        }).then((result) => result && setErrors(result.errors));
      }, 400),
    [run],
  );

  const update = (next: VariantDraft[]) => {
    setVariants(next);
    sent.current = serializeVariants(next, kinds);
    props.onChange?.(sent.current);
    if (structureEditable) {
      validate(props.fieldValues?.Name, sent.current);
    }
  };

  // Rules picked in this session join the ones the server named, so their Tags keep a name.
  const [picked, setPicked] = useState<readonly RuleOption[]>([]);
  const known = useMemo(() => new Map([...(props.rules ?? []), ...picked].map((rule) => [rule.guid.toLowerCase(), rule])), [props.rules, picked]);

  const { ref, focus } = useFocusTargets();
  const labelId = useId();
  const reasonId = useId();
  const count = variants.length;
  const addLimit = addReason(count, keys.length);
  const removeLimit = removeReason(count, props.minVariants);
  const onlyStandard = (props.methods ?? []).length <= 1;

  const add = () => {
    update(addVariant(variants, keys));
    focus(`name-${count}`);
  };
  const remove = (index: number) => {
    update(removeVariant(variants, index, keys, props.minVariants));
    focus(index - 1 > 0 ? `remove-${index - 1}` : "add");
  };
  const change = (index: number, variant: VariantDraft) => update(replaceAt(variants, index, variant));

  const splitMessages = shown("split") ? listErrors(errors, count) : [];

  return (
    // The category heading above already reads "Variants", so the field's label is for screen readers only.
    <FormItemWrapper {...fieldError(props, [])} editMode={props.editMode}>
      <div role="group" aria-labelledby={labelId}>
        <span id={labelId} style={visuallyHidden}>
          {props.label}
        </span>
        <Stack spacing={Spacing.L}>
          {props.locked && (
            <Callout type={CalloutType.QuickTip} placement={CalloutPlacementType.OnPaper}>
              {props.locked === "running" ? text("lucenesuite.client.tests.locked.running") : text("lucenesuite.client.tests.locked.ended")}
            </Callout>
          )}
          <div onBlur={leaveGroup("split")}>
            <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.M }}>
              <span style={TEXT}>{splitText(variants)}</span>
              {structureEditable && (
                <Button
                  label={text("lucenesuite.client.tests.spliteven")}
                  color={ButtonColor.Tertiary}
                  onClick={() => update(splitEvenly(variants))}
                />
              )}
            </div>
            <InlineError id={`${labelId}-split`}>{splitMessages.join(" ") || undefined}</InlineError>
          </div>
          {variants.map((variant, index) => {
            const at = `variants[${index}]`;
            const block = `block-${index}`;
            const messages = (path: string) => (shown(block) ? errorsUnder(errors, path) : []);
            const exact = (path: string) => (shown(block) ? errorsAt(errors, path) : []);
            const isControl = variant.key === CONTROL;
            const legend = isControl
              ? text("lucenesuite.client.tests.control")
              : text("lucenesuite.client.tests.variant", { key: keyLabel(variant.key) });
            const top = shown(block) ? [...exact(`${at}.key`), ...blockErrors(errors, index, variant)] : [];
            const used = new Set(variant.settings.map((row) => row.key));
            return (
              <Paper key={index} borderRadius={BorderRadius.RadiusL} elevation={PaperElevation.XS}>
                <fieldset onBlur={leaveGroup(block)} style={{ border: 0, margin: 0, padding: Spacing.L, minWidth: 0 }}>
                  {/* A floated legend sits inside the padding, beside the block's actions, instead of on the border. */}
                  <legend style={{ float: "left", width: "100%", padding: 0, marginBottom: Spacing.L }}>
                    <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", justifyContent: "space-between", gap: Spacing.S }}>
                      <div role="heading" aria-level={3} style={{ color: "var(--color-text-default-on-light)" }}>
                        <Headline size={HeadlineSize.S}>{legend}</Headline>
                      </div>
                      {!isControl && (
                        <div style={{ display: "flex", alignItems: "center", gap: Spacing.S }}>
                          <TooltipButton
                            tooltip={props.testId ? text("lucenesuite.client.tests.view.tooltip") : text("lucenesuite.client.tests.view.unsaved")}
                            reasonId={`${reasonId}-view-${index}`}
                            disabled={!props.testId || !props.testerPath}
                            buttonRef={ref(`view-${index}`) as React.RefObject<HTMLButtonElement>}
                          >
                            <Button
                              label={text("lucenesuite.client.tests.view", { key: keyLabel(variant.key) })}
                              icon="xp-magnifier"
                              size={ButtonSize.S}
                              color={ButtonColor.Tertiary}
                              disabled={!props.testId || !props.testerPath}
                              buttonRef={ref(`view-${index}`) as React.RefObject<HTMLButtonElement>}
                              onClick={() =>
                                props.testId &&
                                props.testerPath &&
                                openTarget("queryTesterVariant", props.testerPath, `${props.testId}:${variant.key}`)
                              }
                            />
                          </TooltipButton>
                          {structureEditable && (
                            <TooltipButton
                              tooltip={removeLimit ?? text("lucenesuite.client.tests.remove", { key: keyLabel(variant.key) })}
                              reasonId={`${reasonId}-remove-${index}`}
                              disabled={removeLimit !== null}
                              buttonRef={ref(`remove-${index}`) as React.RefObject<HTMLButtonElement>}
                            >
                              <Button
                                icon="xp-bin"
                                size={ButtonSize.S}
                                color={ButtonColor.Quinary}
                                borderless
                                destructive
                                aria-label={text("lucenesuite.client.tests.remove", { key: keyLabel(variant.key) })}
                                disabled={removeLimit !== null}
                                buttonRef={ref(`remove-${index}`) as React.RefObject<HTMLButtonElement>}
                                onClick={() => remove(index)}
                              />
                            </TooltipButton>
                          )}
                        </div>
                      )}
                    </div>
                  </legend>
                  <div style={{ clear: "both" }} />
                  <Stack spacing={Spacing.M}>
                    {top.length > 0 && <InlineError id={`${labelId}-${index}-top`}>{top.join(" ")}</InlineError>}
                    <div style={grid("minmax(0,8fr) minmax(0,4fr)")}>
                      <Input
                        label={text("lucenesuite.client.common.name")}
                        value={variant.name}
                        readOnly={!editable}
                        invalid={messages(`${at}.name`).length > 0}
                        validationMessage={messages(`${at}.name`).join(" ") || undefined}
                        inputRef={ref(`name-${index}`) as React.RefObject<HTMLInputElement>}
                        onChange={(event) => change(index, { ...variant, name: event.target.value })}
                      />
                      <Input
                        label={text("lucenesuite.client.tests.traffic")}
                        type="number"
                        min={1}
                        max={100}
                        value={variant.traffic}
                        readOnly={!structureEditable}
                        invalid={messages(`${at}.trafficPercent`).length > 0}
                        validationMessage={messages(`${at}.trafficPercent`).join(" ") || undefined}
                        onChange={(event) => change(index, { ...variant, traffic: event.target.value })}
                      />
                    </div>
                    {isControl ? (
                      <span style={LOW_EMPHASIS}>{text("lucenesuite.client.tests.control.text")}</span>
                    ) : (
                      <>
                        <Stack spacing={Spacing.M}>
                          <RankingMethodSelect
                            label={text("lucenesuite.client.tests.rankingmethod")}
                            value={variant.rankingMethod}
                            methods={props.methods ?? []}
                            disabled={!structureEditable}
                            explanationText={onlyStandard ? text("lucenesuite.client.tests.rankingmethod.onlystandard") : undefined}
                            validationMessage={messages(`${at}.changes.rankingMethod`).join(" ") || undefined}
                            onChange={(identifier) => change(index, { ...variant, rankingMethod: identifier })}
                          />
                          <Headline size={HeadlineSize.S}>{text("lucenesuite.client.tests.settings")}</Headline>
                          {variant.settings.length === 0 && <span style={LOW_EMPHASIS}>{text("lucenesuite.client.tests.settings.none")}</span>}
                          {variant.settings.map((row, n) => {
                            const option = (props.settings ?? []).find((setting) => setting.key === row.key);
                            const path = settingPath(at, row.key);
                            const rowMessages = row.key ? messages(path) : [];
                            const settingLabel = option?.label ?? row.key;
                            const setRow = (next: typeof row) =>
                              change(index, { ...variant, settings: variant.settings.map((existing, i) => (i === n ? next : existing)) });
                            return (
                              <div
                                key={n}
                                style={{ display: "flex", flexWrap: "wrap", alignItems: "flex-start", gap: Spacing.L }}
                                onBlur={(event) => {
                                  // A row left without a chosen setting goes away; a click into the Select's menu (rendered outside the row) is not leaving it.
                                  const next = event.relatedTarget as HTMLElement | null;
                                  if (
                                    row.key === "" &&
                                    next &&
                                    !event.currentTarget.contains(next) &&
                                    !next.closest('[role="listbox"],[role="menu"],[role="option"]')
                                  ) {
                                    change(index, { ...variant, settings: variant.settings.filter((_, i) => i !== n) });
                                  }
                                }}
                              >
                                <div style={{ flex: "1 1 12rem", minWidth: 0 }}>
                                  <Select
                                    label={text("lucenesuite.client.tests.setting")}
                                    placeholder={text("lucenesuite.client.tests.setting.choose")}
                                    value={row.key}
                                    disabled={!structureEditable}
                                    onChange={(key) => setRow({ key: key ?? "", value: "" })}
                                  >
                                    {(props.settings ?? [])
                                      .filter((setting) => setting.key === row.key || !used.has(setting.key))
                                      .map((setting) => (
                                        <MenuItem key={setting.key} value={setting.key} primaryLabel={setting.label} />
                                      ))}
                                    {row.key && !option && <MenuItem value={row.key} primaryLabel={row.key} />}
                                  </Select>
                                </div>
                                {/* The value, then the index's value beside it; the hint wraps under the value when the block is narrow. */}
                                <div
                                  style={{
                                    flex: "2 1 16rem",
                                    minWidth: 0,
                                    display: "flex",
                                    flexWrap: "wrap",
                                    alignItems: "flex-start",
                                    columnGap: Spacing.L,
                                    rowGap: Spacing.XS,
                                  }}
                                >
                                  <div style={{ flex: "1 1 12rem", minWidth: 0 }}>
                                    {option?.kind === "switch" ? (
                                      <Switch
                                        size={SwitchSize.M}
                                        label={settingLabel}
                                        value={row.value === "true"}
                                        disabled={!structureEditable}
                                        onChange={(on) => setRow({ ...row, value: String(on) })}
                                      />
                                    ) : option?.kind === "weights" ? (
                                      <FieldWeightsFormComponent
                                        {...props}
                                        name={`${props.name}-weights-${index}`}
                                        label={settingLabel}
                                        explanationText={undefined}
                                        value={row.value}
                                        editMode={structureEditable ? props.editMode : undefined}
                                        disabled={!structureEditable}
                                        invalid={rowMessages.length > 0}
                                        validationMessage={rowMessages.join(" ") || undefined}
                                        availableFields={props.availableFields ?? []}
                                        testerPath={null}
                                        withoutTester
                                        onChange={(value) => setRow({ ...row, value: value || "{}" })}
                                      />
                                    ) : row.key ? (
                                      <Input
                                        label={settingLabel}
                                        type="number"
                                        min={option?.min ?? undefined}
                                        max={option?.max ?? undefined}
                                        value={row.value}
                                        readOnly={!structureEditable}
                                        invalid={rowMessages.length > 0}
                                        validationMessage={rowMessages.join(" ") || undefined}
                                        onChange={(event) => setRow({ ...row, value: event.target.value })}
                                      />
                                    ) : null}
                                    {option?.kind === "switch" && rowMessages.length > 0 && (
                                      <InlineError id={`${labelId}-${index}-${n}`}>{rowMessages.join(" ")}</InlineError>
                                    )}
                                  </div>
                                  {option && (
                                    <span style={{ ...LOW_EMPHASIS, ...(option.kind === "number" ? ROW_ACTION_STYLE : {}) }}>
                                      {text("lucenesuite.client.tests.setting.current", { value: option.current })}
                                    </span>
                                  )}
                                </div>
                                {structureEditable && (
                                  <div style={ROW_ACTION_STYLE}>
                                    <RemoveButton
                                      label={text("lucenesuite.client.common.remove.name", {
                                        name: settingLabel || text("lucenesuite.client.tests.setting"),
                                      })}
                                      onClick={() => change(index, { ...variant, settings: variant.settings.filter((_, i) => i !== n) })}
                                    />
                                  </div>
                                )}
                              </div>
                            );
                          })}
                          {structureEditable && used.size < (props.settings ?? []).length && !used.has("") && (
                            <div>
                              <Button
                                label={text("lucenesuite.client.tests.setting.add")}
                                icon="xp-plus"
                                color={ButtonColor.Tertiary}
                                onClick={() => change(index, { ...variant, settings: [...variant.settings, { key: "", value: "" }] })}
                              />
                            </div>
                          )}
                          <Headline size={HeadlineSize.S}>{text("lucenesuite.client.tests.rules")}</Headline>
                          {!props.hasRules && variant.rulesOff.length === 0 && variant.rulesOn.length === 0 ? (
                            <span style={LOW_EMPHASIS}>{text("lucenesuite.client.tests.rules.none")}</span>
                          ) : (
                            (["rulesOff", "rulesOn"] as const).map((list) => (
                              <RulePicker
                                key={list}
                                label={list === "rulesOff" ? text("lucenesuite.client.tests.rulesoff") : text("lucenesuite.client.tests.ruleson")}
                                explanation={list === "rulesOn" ? text("lucenesuite.client.tests.ruleson.explanation") : undefined}
                                emptyText={list === "rulesOff" ? text("lucenesuite.client.tests.rulesoff.empty") : undefined}
                                enabled={list === "rulesOff"}
                                chosen={variant[list]}
                                taken={[...variant.rulesOff, ...variant.rulesOn]}
                                known={known}
                                errors={variant[list].map((_, n) => messages(`${at}.changes.${list}[${n}]`))}
                                editable={structureEditable}
                                onChange={(chosen, rule) => {
                                  if (rule) {
                                    setPicked((current) => [...current, rule]);
                                  }
                                  change(index, { ...variant, [list]: chosen });
                                }}
                              />
                            ))
                          )}
                        </Stack>
                      </>
                    )}
                    {changesNothing(variant) && (
                      <span style={LOW_EMPHASIS}>{text("lucenesuite.client.tests.aa", { key: keyLabel(variant.key) })}</span>
                    )}
                  </Stack>
                </fieldset>
              </Paper>
            );
          })}
          {structureEditable && (
            <AddButton
              id={`${reasonId}-add`}
              label={text("lucenesuite.client.tests.add")}
              limit={addLimit}
              buttonRef={ref("add") as React.RefObject<HTMLButtonElement>}
              onClick={add}
            />
          )}
        </Stack>
      </div>
    </FormItemWrapper>
  );
};
