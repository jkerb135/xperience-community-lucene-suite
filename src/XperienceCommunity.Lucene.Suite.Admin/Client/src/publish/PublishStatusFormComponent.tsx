import { useState } from "react";
import { useGlobalization, type FormComponentProps } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  Dialog,
  NotificationBarAlert,
  SimpleStatusDefault,
  SimpleStatusSize,
  SimpleStatusSuccess,
  Spacing,
  Stack,
} from "@kentico/xperience-admin-components";
import { text } from "../text.ts";
import { publishBar, type PublishStatus } from "./state.ts";

/** Props the server sends to the status line (PublishStatusClientProperties). */
interface PublishStatusProps extends FormComponentProps<string> {
  readonly status?: PublishStatus;
  readonly fromUtc?: string | null;
  readonly untilUtc?: string | null;
  /** The create page: the item can be published once saved. */
  readonly isNew?: boolean;
  /** Set by the server when the last save was refused because someone else changed the item. */
  readonly conflict?: boolean;
  /** Lines of a tip above the status, such as what a running A/B test does with a rule. */
  readonly notices?: ReadonlyArray<string>;
}

/**
 * Display only, at the top of the edit form of a rule, synonym, stopword set or curated suggestion: the publish status badge with its
 * dates. The publish actions are in the page's toolbar beside Save (PublishEditTemplateAction). Never calls onChange.
 */
export const PublishStatusFormComponent = (props: PublishStatusProps) => {
  const { uiLocale: locale } = useGlobalization();
  const [reloading, setReloading] = useState(false);
  const bar = publishBar(props.status ?? "Draft", props.fromUtc, props.untilUtc, false, locale);
  const Badge = bar.success ? SimpleStatusSuccess : SimpleStatusDefault;

  // The default text color, so plain lines never take the form's inherited (error) color.
  return (
    <div style={{ color: "var(--color-text-default-on-light)" }}>
      <Stack spacing={Spacing.M}>
        {(props.notices?.length ?? 0) > 0 && (
          <Callout type={CalloutType.QuickTip} placement={CalloutPlacementType.OnPaper}>
            <Stack spacing={Spacing.XS}>
              {props.notices!.map((line) => (
                <span key={line}>{line}</span>
              ))}
            </Stack>
          </Callout>
        )}
        {/* Stays mounted so the stale-save notice is announced. */}
        <div aria-live="polite">
          {props.conflict && (
            <NotificationBarAlert
              actions={
                <Button
                  label={text("lucenesuite.client.rules.reload")}
                  aria-label={text("lucenesuite.client.publish.reload.name")}
                  size={ButtonSize.S}
                  color={ButtonColor.Secondary}
                  onClick={() => setReloading(true)}
                />
              }
            >
              {text("lucenesuite.client.publish.conflict")}
            </NotificationBarAlert>
          )}
        </div>
        <div role="status" style={{ display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.M }}>
          <Badge size={SimpleStatusSize.S} content={{ label: bar.label, iconName: bar.icon }} />
          {bar.detail && <span style={{ color: "var(--color-text-low-emphasis)" }}>{bar.detail}</span>}
          {props.isNew && <span style={{ color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.publish.savefirst")}</span>}
        </div>
        <Dialog
          isOpen={reloading}
          headline={text("lucenesuite.client.publish.reload.headline")}
          headerCloseButton={{ tooltipText: text("lucenesuite.client.common.close") }}
          isDismissable
          shouldReturnFocusAfterClose
          onClose={() => setReloading(false)}
          cancelAction={{ label: text("lucenesuite.client.common.cancel"), onClick: () => setReloading(false) }}
          confirmAction={{ label: text("lucenesuite.client.rules.reload"), onClick: () => window.location.reload() }}
        >
          {text("lucenesuite.client.rules.reload.text")}
        </Dialog>
      </Stack>
    </div>
  );
};
