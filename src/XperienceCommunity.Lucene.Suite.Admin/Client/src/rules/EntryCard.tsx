import { type ReactNode } from "react";
import { BorderRadius, Headline, HeadlineSize, Icon, Paper, PaperElevation, Spacing, type IconName } from "@kentico/xperience-admin-components";
import { InlineError, RemoveButton } from "./shared";

/**
 * One condition or action in its own card: the type's icon and name as a heading, its controls below, and a Remove button named after
 * the type. The card is a group labelled by its heading; `data-entry`, `data-body` and `data-remove` let the editor move focus into it.
 * @param entryKey The entry's editor key.
 * @param level The heading's level in the page outline.
 * @param headingId Id of the heading.
 * @param name The type's name, or what stands for an unknown type.
 * @param icon The type's icon.
 * @param removeLabel The Remove button's accessible name; no button when undefined (read-only).
 * @param onRemove Removes the entry.
 * @param errors Messages of the entry that no control shows.
 * @param children The entry's controls.
 */
export const EntryCard = ({
  entryKey,
  level,
  headingId,
  name,
  icon,
  removeLabel,
  onRemove,
  errors,
  children,
}: {
  readonly entryKey: number | string;
  readonly level: 3 | 4;
  readonly headingId: string;
  readonly name: string;
  readonly icon: string;
  readonly removeLabel: string | undefined;
  readonly onRemove: () => void;
  readonly errors: string | undefined;
  readonly children: ReactNode;
}) => (
  <div data-entry={entryKey} role="group" aria-labelledby={headingId}>
    <Paper borderRadius={BorderRadius.RadiusL} elevation={PaperElevation.XS}>
      <div style={{ padding: Spacing.L }}>
        <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", gap: Spacing.S, marginBottom: Spacing.L }}>
          <div style={{ display: "flex", alignItems: "center", gap: Spacing.S, color: "var(--color-text-default-on-light)" }}>
            <Icon name={icon as IconName} aria-hidden />
            {/* Focus lands here after adding an entry that has no control to focus yet. */}
            <div role="heading" aria-level={level} id={headingId} tabIndex={-1} data-heading>
              <Headline size={HeadlineSize.S}>{name}</Headline>
            </div>
          </div>
          {removeLabel !== undefined && (
            <span data-remove>
              <RemoveButton label={removeLabel} onClick={onRemove} />
            </span>
          )}
        </div>
        <div data-body>{children}</div>
        <InlineError id={`${headingId}-error`}>{errors}</InlineError>
      </div>
    </Paper>
  </div>
);
