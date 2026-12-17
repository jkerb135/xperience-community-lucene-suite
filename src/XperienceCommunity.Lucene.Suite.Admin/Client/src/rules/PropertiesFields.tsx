import { Checkbox, FormItemWrapper, Input, MenuItem, RadioButton, RadioGroup, Select, Spacing, Stack } from "@kentico/xperience-admin-components";
import { controlOf, errorOf, numberOf, type PropertyItem } from "./properties";
import { text } from "../text.ts";

/**
 * Renders the form items of a developer's properties class with the admin's own controls: text, number, checkbox, drop-down and
 * radio group. Any other editing component shows as a field that cannot be edited here; its value is left as stored.
 * @param items The form items, in order.
 * @param values Every field's current value by field name.
 * @param errors The last server validation's errors by field name; undefined before the first one.
 * @param editable Whether the fields take input.
 * @param idPrefix Makes the inputs' ids unique on the page.
 * @param onChange Called with a field's name and new value.
 */
export const PropertiesFields = ({
  items,
  values,
  errors,
  editable,
  idPrefix,
  onChange,
}: {
  readonly items: readonly PropertyItem[];
  readonly values: Readonly<Record<string, unknown>>;
  readonly errors: Readonly<Record<string, string>> | undefined;
  readonly editable: boolean;
  readonly idPrefix: string;
  readonly onChange: (name: string, value: unknown) => void;
}) => (
  <Stack spacing={Spacing.L}>
    {items
      .filter((item) => item.name)
      .map((item) => (
        <PropertyField
          key={item.name}
          item={item}
          value={values[item.name!]}
          error={errorOf(item, errors)}
          editable={editable}
          id={`${idPrefix}-${item.name}`}
          onChange={(value) => onChange(item.name!, value)}
        />
      ))}
  </Stack>
);

/** One form item in the control its editing component maps to. */
const PropertyField = ({
  item,
  value,
  error,
  editable,
  id,
  onChange,
}: {
  readonly item: PropertyItem;
  readonly value: unknown;
  readonly error: string | undefined;
  readonly editable: boolean;
  readonly id: string;
  readonly onChange: (value: unknown) => void;
}) => {
  const shared = {
    label: item.label,
    explanationText: item.explanationText,
    markAsRequired: item.required,
    invalid: error !== undefined,
    validationMessage: error,
  };
  switch (controlOf(item)) {
    case "text":
      return <Input id={id} {...shared} value={(value as string | null) ?? ""} readOnly={!editable} onChange={(event) => onChange(event.target.value)} />;
    case "number":
      return (
        <Input
          id={id}
          {...shared}
          type="number"
          value={(value as number | null) ?? ""}
          readOnly={!editable}
          onChange={(event) => onChange(numberOf(event.target.value))}
        />
      );
    case "checkbox":
      return (
        <FormItemWrapper {...shared} labelId={`${id}-label`}>
          <Checkbox aria-label={item.label} checked={value === true} disabled={!editable} onChange={(_, checked) => onChange(checked)} />
        </FormItemWrapper>
      );
    case "select":
      return (
        <Select id={id} {...shared} value={(value as string | null) ?? ""} disabled={!editable} onChange={(next) => onChange(next ?? "")}>
          {(item.options ?? []).map((option) => (
            <MenuItem key={option.value} value={option.value} primaryLabel={option.text ?? option.value} />
          ))}
        </Select>
      );
    case "radio":
      return (
        <RadioGroup {...shared} name={id} value={(value as string | null) ?? ""} inline={item.inline} readOnly={!editable} onChange={onChange}>
          {(item.options ?? []).map((option) => (
            <RadioButton key={option.value} value={option.value}>
              {option.label ?? option.value}
            </RadioButton>
          ))}
        </RadioGroup>
      );
    default:
      return (
        <FormItemWrapper label={item.label} explanationText={text("lucenesuite.client.rules.properties.unsupported")}>
          <span />
        </FormItemWrapper>
      );
  }
};
