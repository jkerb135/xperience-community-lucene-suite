import { useEffect, useId, useMemo, useRef, useState } from "react";
import type { FormComponentProps } from "@kentico/xperience-admin-base";
import {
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
  Select,
  Spacing,
  Stack,
  Switch,
  SwitchSize,
} from "@kentico/xperience-admin-components";
import { FieldWeightsFormComponent } from "../index-settings/FieldWeightsFormComponent";
import { RankingMethodSelect, type RankingMethodOption } from "../index-settings/RankingMethodFormComponent";
import { openTarget } from "../reports/QueryTable";
import { AddButton, InlineError, ROW_ACTION_STYLE, RemoveButton, fieldError, grid, isEditable, useFocusTargets, usePageCommand, useTouched } from "../rules/shared";
import { debounce, replaceAt, type RuleError } from "../rules/state.ts";
import { BLOCK, LOW_EMPHASIS } from "../searches/shared";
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
        void run<{ errors: RuleError[] }, { name: string; variants: string }>("ValidateTest", { name: typeof name === "string" ? name : "", variants: json }).then(
          (result) => result && setErrors(result.errors),
        );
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
    <FormItemWrapper label={props.label} labelId={labelId} {...fieldError(props, [])} editMode={props.editMode}>
      <div role="group" aria-labelledby={labelId}>
        <Stack spacing={Spacing.L}>
          {props.locked && (
            <Callout type={CalloutType.QuickTip} placement={CalloutPlacementType.OnPaper}>
              {props.locked === "running" ? text("lucenesuite.client.tests.locked.running") : text("lucenesuite.client.tests.locked.ended")}
            </Callout>
          )}
          <div onBlur={leaveGroup("split")}>
            <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.M }}>
              <span>{splitText(variants)}</span>
              {structureEditable && (
                <Button label={text("lucenesuite.client.tests.spliteven")} color={ButtonColor.Tertiary} onClick={() => update(splitEvenly(variants))} />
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
            const legend = isControl ? text("lucenesuite.client.tests.control") : text("lucenesuite.client.tests.variant", { key: keyLabel(variant.key) });
            const top = shown(block) ? [...exact(`${at}.key`), ...blockErrors(errors, index, variant)] : [];
            const used = new Set(variant.settings.map((row) => row.key));
            return (
              <fieldset key={index} onBlur={leaveGroup(block)} style={{ ...BLOCK, margin: 0, minWidth: 0 }}>
                <legend>
                  <div role="heading" aria-level={3}>
                    <Headline size={HeadlineSize.S}>{legend}</Headline>
                  </div>
                </legend>
                <Stack spacing={Spacing.M}>
                  {top.length > 0 && <InlineError id={`${labelId}-${index}-top`}>{top.join(" ")}</InlineError>}
                  {changesNothing(variant) && (
                    <span style={LOW_EMPHASIS}>{text("lucenesuite.client.tests.aa", { key: keyLabel(variant.key) })}</span>
                  )}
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
                      <div style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.M }}>
                        <Button
                          label={text("lucenesuite.client.tests.view", { key: keyLabel(variant.key) })}
                          icon="xp-magnifier"
                          color={ButtonColor.Tertiary}
                          title={text("lucenesuite.client.tests.view.tooltip")}
                          disabled={!props.testId || !props.testerPath}
                          onClick={() => props.testId && props.testerPath && openTarget("queryTesterVariant", props.testerPath, `${props.testId}:${variant.key}`)}
                        />
                        {structureEditable && (
                          <div style={{ display: "flex", alignItems: "center", gap: Spacing.S }}>
                            <Button
                              icon="xp-bin"
                              size={ButtonSize.S}
                              color={ButtonColor.Quinary}
                              borderless
                              destructive
                              aria-label={text("lucenesuite.client.tests.remove", { key: keyLabel(variant.key) })}
                              title={text("lucenesuite.client.tests.remove", { key: keyLabel(variant.key) })}
                              disabled={removeLimit !== null}
                              buttonRef={ref(`remove-${index}`) as React.RefObject<HTMLButtonElement>}
                              onClick={() => remove(index)}
                            />
                            {removeLimit !== null && (
                              <span id={`${reasonId}-remove-${index}`} style={LOW_EMPHASIS}>
                                {removeLimit}
                              </span>
                            )}
                          </div>
                        )}
                      </div>
                      {!props.testId && <span style={LOW_EMPHASIS}>{text("lucenesuite.client.tests.view.unsaved")}</span>}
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
                            <div key={n} style={grid("minmax(0,4fr) minmax(0,6fr) auto")}>
                              <Select
                                label={text("lucenesuite.client.tests.setting")}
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
                              <Stack spacing={Spacing.XS}>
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
                                ) : (
                                  <span />
                                )}
                                {option?.kind === "switch" && rowMessages.length > 0 && <InlineError id={`${labelId}-${index}-${n}`}>{rowMessages.join(" ")}</InlineError>}
                                {option && <span style={LOW_EMPHASIS}>{text("lucenesuite.client.tests.setting.current", { value: option.current })}</span>}
                              </Stack>
                              {structureEditable ? (
                                <div style={ROW_ACTION_STYLE}>
                                  <RemoveButton
                                    label={text("lucenesuite.client.common.remove.name", { name: settingLabel || text("lucenesuite.client.tests.setting") })}
                                    onClick={() => change(index, { ...variant, settings: variant.settings.filter((_, i) => i !== n) })}
                                  />
                                </div>
                              ) : (
                                <span />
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
                </Stack>
              </fieldset>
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
