import type { FormComponentProps } from "@kentico/xperience-admin-base";
import { fieldValue } from "../rules/state";
import { ChipEditor } from "./ChipEditor";

/** Props the server sends to the terms component (SynonymTermsClientProperties). */
export interface SynonymTermsFormComponentProps extends FormComponentProps<string> {
  readonly maxTerms: number;
  readonly maxTermLength: number;
}

/**
 * Chip editor of a synonym's terms. Terms may be phrases, so a paste splits on commas and new lines only;
 * the form's Kind and Input go with every validation, and Create synonym takes a query handed over by Search reports.
 * @param props The form component's props.
 */
export const SynonymTermsFormComponent = (props: SynonymTermsFormComponentProps) => {
  const values = props.fieldValues as Record<string, unknown>;
  return (
    <ChipEditor
      field={props}
      maxTerms={props.maxTerms}
      maxLength={props.maxTermLength}
      validateCommand="ValidateTerms"
      extraFields={{ kind: fieldValue(values, "Kind"), input: fieldValue(values, "Input") }}
      noun="term"
      splitOnSpaces={false}
      handoffKey="synonymCreate"
      explanationText="Two-way: searching for any term also finds the others. One-way: searching for the input term also finds these terms."
    />
  );
};
