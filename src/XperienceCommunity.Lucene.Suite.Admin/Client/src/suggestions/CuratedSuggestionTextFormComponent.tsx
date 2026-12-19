import { useEffect, useId, useState } from "react";
import type { FormComponentProps } from "@kentico/xperience-admin-base";
import { FormEditMode, Input } from "@kentico/xperience-admin-components";
import { clear, peek } from "../reports/handoff";
import { isEditable } from "../rules/shared";

/**
 * The text of a curated suggestion: Kentico's text input with the form's label, explanation and error slot. On Add suggestion, an empty field
 * takes the query a Search reports row action handed over, once, as plain text; the server checks it like a typed one.
 * @param props The form component's props.
 */
export const CuratedSuggestionTextFormComponent = (props: FormComponentProps<string>) => {
  const id = useId();
  const editable = isEditable(props);
  const [handed] = useState(() => (editable && !props.value ? peek("suggestionCreate", window.location.pathname) : null));
  useEffect(() => {
    clear("suggestionCreate", window.location.pathname);
    if (handed !== null) {
      props.onChange?.(handed);
    }
    // Runs once on mount: the handoff is a one-time prefill.
  }, []);

  return (
    <Input
      id={id}
      label={props.label}
      markAsRequired={props.required}
      explanationText={props.explanationText}
      inactiveMessage={props.inactiveMessage}
      value={props.value ?? ""}
      disabled={props.editMode === FormEditMode.Disabled}
      readOnly={!editable}
      invalid={props.invalid}
      validationMessage={props.validationMessage}
      autoComplete="off"
      onChange={(event) => props.onChange?.(event.target.value)}
    />
  );
};
