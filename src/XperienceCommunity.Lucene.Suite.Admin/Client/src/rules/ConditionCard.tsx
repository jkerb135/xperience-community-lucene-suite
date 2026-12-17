import { type FocusEvent, type ReactNode } from "react";
import { BorderRadius, Headline, HeadlineSize, Icon, Paper, PaperElevation, Spacing, type IconName } from "@kentico/xperience-admin-components";
import { InlineError, RemoveButton } from "./shared";

/**
 * One condition of a group in its own card: the type's icon and name as a level 4 heading, its controls below, and a Remove button named
 * after the type. The card is a group labelled by its heading; `data-condition` and `data-body` let the conditions component move focus
 * into it.
 * @param conditionKey The condition's editor key.
 * @param headingId Id of the heading.
 * @param name The type's name, or what stands for an unknown type.
 * @param icon The type's icon.
 * @param removeLabel The Remove button's accessible name; no button when undefined (read-only).
 * @param onRemove Removes the condition.
 * @param errors Messages of the condition that no control shows.
 * @param onBlur Called when focus moves within or out of the card.
 * @param children The condition's controls.
 */
export const ConditionCard = ({
  conditionKey,
  headingId,
  name,
  icon,
  removeLabel,
  onRemove,
  errors,
  onBlur,
  children,
}: {
  readonly conditionKey: number;
  readonly headingId: string;
  readonly name: string;
  readonly icon: string;
  readonly removeLabel: string | undefined;
  readonly onRemove: () => void;
  readonly errors: string | undefined;
  readonly onBlur: (event: FocusEvent<HTMLElement>) => void;
  readonly children: ReactNode;
}) => (
  <div data-condition={conditionKey} role="group" aria-labelledby={headingId} onBlur={onBlur}>
    <Paper borderRadius={BorderRadius.RadiusL} elevation={PaperElevation.XS}>
      <div style={{ padding: Spacing.L }}>
        <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", gap: Spacing.S, marginBottom: Spacing.L }}>
          <div style={{ display: "flex", alignItems: "center", gap: Spacing.S, color: "var(--color-text-default-on-light)" }}>
            <Icon name={icon as IconName} aria-hidden />
            {/* Focus lands here after adding a condition that has no control to focus yet. */}
            <div role="heading" aria-level={4} id={headingId} tabIndex={-1} data-heading>
              <Headline size={HeadlineSize.S}>{name}</Headline>
            </div>
          </div>
          {removeLabel !== undefined && <RemoveButton label={removeLabel} onClick={onRemove} />}
        </div>
        <div data-body>{children}</div>
        <InlineError id={`${headingId}-error`}>{errors}</InlineError>
      </div>
    </Paper>
  </div>
);
