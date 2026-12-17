import { TextArea } from "@kentico/xperience-admin-components";
import { ACTION, customDataText, ofType, withCustomData, type ActionCardProps } from "./actions";
import { replaceAt } from "./state";
import { text } from "../text.ts";

/**
 * The custom data card's body: the data as JSON in a text box, its error under it. A rule has one custom data action; text that is not
 * JSON yet stays as typed and is refused on save.
 */
export const CustomDataAction = ({ entries, update, editable, id, error }: ActionCardProps) => {
  const [first] = ofType(entries, ACTION.customData);
  if (!first) {
    return null;
  }

  const { entry, index } = first;
  const { onBlur, ...shown } = error(index, "properties.data");
  return (
    // TextArea takes no onBlur; focus events bubble to this wrapper.
    <div onBlur={onBlur}>
      <TextArea
        id={id(entry.key, "data")}
        label={text("lucenesuite.client.rules.customdata.label")}
        explanationText={text("lucenesuite.client.rules.customdata.explanation")}
        value={customDataText(entry)}
        readOnly={!editable}
        minRows={4}
        {...shown}
        onChange={(event) => update(replaceAt(entries, index, withCustomData(entry, event.target.value)))}
      />
    </div>
  );
};
