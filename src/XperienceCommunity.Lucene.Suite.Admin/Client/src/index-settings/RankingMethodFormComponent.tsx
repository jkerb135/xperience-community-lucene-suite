import type { FormComponentProps } from "@kentico/xperience-admin-base";
import { MenuItem, Select } from "@kentico/xperience-admin-components";
import { isEditable } from "../rules/shared";
import { text } from "../text.ts";

/** A registered ranking method (RankingMethodOption); the standard ranking has an empty identifier. */
export interface RankingMethodOption {
  readonly identifier: string;
  readonly name: string;
  readonly description?: string | null;
}

/** Whether an identifier is one of the registered methods, ignoring case; empty is the standard ranking. */
export const isRegistered = (methods: readonly RankingMethodOption[], identifier: string) =>
  methods.some((method) => method.identifier.toLowerCase() === identifier.toLowerCase());

/** The select's value for the standard ranking: an empty value would read as no choice. */
const STANDARD = "__standard";

/** Props of {@link RankingMethodSelect}. */
export interface RankingMethodSelectProps {
  readonly label: string;
  /** The chosen identifier; empty for the standard ranking. */
  readonly value: string;
  readonly methods: readonly RankingMethodOption[];
  readonly disabled?: boolean;
  readonly explanationText?: string;
  readonly validationMessage?: string;
  readonly onChange: (identifier: string) => void;
}

/**
 * The registered ranking methods by name, each with its description, the standard ranking first. A chosen method that is not registered stays
 * listed as "{identifier} (not registered)", so its error makes sense.
 * @param props The select's props.
 */
export const RankingMethodSelect = (props: RankingMethodSelectProps) => {
  const registered = isRegistered(props.methods, props.value);
  return (
    <Select
      label={props.label}
      value={props.value || STANDARD}
      disabled={props.disabled}
      explanationText={props.explanationText}
      invalid={!!props.validationMessage}
      validationMessage={props.validationMessage}
      onChange={(value) => props.onChange(!value || value === STANDARD ? "" : value)}
    >
      {props.methods.map((method) => (
        <MenuItem
          key={method.identifier}
          value={method.identifier || STANDARD}
          primaryLabel={method.name}
          secondaryLabel={method.description ?? undefined}
        />
      ))}
      {!registered && <MenuItem value={props.value} primaryLabel={text("lucenesuite.client.ranking.notregistered", { identifier: props.value })} />}
    </Select>
  );
};

/** Props the server sends to the index's ranking method field (RankingMethodClientProperties). */
interface RankingMethodFormComponentProps extends FormComponentProps<string> {
  readonly methods: readonly RankingMethodOption[];
  /** The stored method's error when it is no longer registered. */
  readonly error?: string | null;
}

/**
 * The index's ranking method on Index settings: the registered methods, the standard ranking as the empty value.
 * @param props The form component's props.
 */
export const RankingMethodFormComponent = (props: RankingMethodFormComponentProps) => (
  <RankingMethodSelect
    label={props.label ?? ""}
    value={props.value ?? ""}
    methods={props.methods ?? []}
    disabled={!isEditable(props)}
    explanationText={props.explanationText}
    // The stored method's error applies only while it is still chosen.
    validationMessage={props.validationMessage || (isRegistered(props.methods ?? [], props.value ?? "") ? undefined : (props.error ?? undefined))}
    onChange={(identifier) => props.onChange?.(identifier)}
  />
);
