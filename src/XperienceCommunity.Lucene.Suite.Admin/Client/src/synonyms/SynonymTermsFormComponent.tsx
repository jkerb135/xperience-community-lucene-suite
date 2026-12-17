import type { FormComponentProps } from "@kentico/xperience-admin-base";
import { fieldValue } from "../rules/state";
import { ChipEditor } from "./ChipEditor";
import { synonymSentence } from "./state";

/** Props the server sends to the terms component (SynonymTermsClientProperties). */
export interface SynonymTermsFormComponentProps extends FormComponentProps<string> {
  readonly maxTerms: number;
  readonly maxTermLength: number;
}

/**
 * Chip editor of a synonym's terms. Terms may be phrases, so a paste splits on commas and new lines only;
 * the form's Kind and Input go with every validation and the sentence on what a search does, and Create synonym takes a query
 * handed over by Search reports or the query tester.
 * @param props The form component's props.
 */
export const SynonymTermsFormComponent = (props: SynonymTermsFormComponentProps) => {
  const values = props.fieldValues as Record<string, unknown>;
  const kind = fieldValue(values, "Kind");
  const input = fieldValue(values, "Input");
  return (
    <ChipEditor
      field={props}
      maxTerms={props.maxTerms}
      maxLength={props.maxTermLength}
      validateCommand="ValidateTerms"
      extraFields={{ kind, input }}
      noun="term"
      splitOnSpaces={false}
      handoffKey="synonymCreate"
      describe={(terms) => synonymSentence(kind, input, terms)}
    />
  );
};
