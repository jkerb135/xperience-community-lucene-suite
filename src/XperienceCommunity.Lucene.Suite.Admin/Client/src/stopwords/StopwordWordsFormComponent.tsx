import type { FormComponentProps } from "@kentico/xperience-admin-base";
import { fieldValue } from "../rules/state";
import { ChipEditor } from "../synonyms/ChipEditor";
import { text } from "../text.ts";

/** Props the server sends to the words component (StopwordWordsClientProperties). */
export interface StopwordWordsFormComponentProps extends FormComponentProps<string> {
  readonly maxWords: number;
  readonly maxWordLength: number;
}

/**
 * Chip editor of a stopword set's words. Every entry is one word, so a paste also splits on spaces.
 * When the stored words could not be read, the explanation shows the stored text (as text) so it is not lost from view.
 * @param props The form component's props.
 */
export const StopwordWordsFormComponent = (props: StopwordWordsFormComponentProps) => {
  const unreadable = fieldValue(props.fieldValues as Record<string, unknown>, "UnreadableWords");
  return (
    <ChipEditor
      field={props}
      maxTerms={props.maxWords}
      maxLength={props.maxWordLength}
      validateCommand="ValidateWords"
      noun="word"
      splitOnSpaces
      explanationText={
        unreadable ? text("lucenesuite.client.stopwords.unreadable", { explanation: props.explanationText ?? "", words: unreadable }).trim() : undefined
      }
    />
  );
};
