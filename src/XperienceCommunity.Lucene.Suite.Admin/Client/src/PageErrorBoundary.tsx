import { Component, Fragment, type ComponentType, type ReactNode } from "react";
import { Button, ButtonColor, ButtonSize, NotificationBarAlert } from "@kentico/xperience-admin-components";
import { text } from "./text.ts";

interface PageErrorBoundaryState {
  readonly failed: boolean;
  /** Bumped by Retry so the page mounts afresh instead of reusing the state that failed. */
  readonly attempt: number;
}

/**
 * Catches a render error anywhere in a page template and shows a Kentico alert with Retry in its place,
 * so one failing part never leaves the admin page blank. Retry mounts the page again from scratch.
 */
class PageErrorBoundary extends Component<{ readonly children: ReactNode }, PageErrorBoundaryState> {
  state: PageErrorBoundaryState = { failed: false, attempt: 0 };

  /** Switches to the alert after a descendant throws while rendering. */
  static getDerivedStateFromError(): Partial<PageErrorBoundaryState> {
    return { failed: true };
  }

  /** Renders the page, or the alert with Retry after a render error; the error itself stays in React's console log. */
  render() {
    if (!this.state.failed) {
      return <Fragment key={this.state.attempt}>{this.props.children}</Fragment>;
    }
    return (
      <NotificationBarAlert
        actions={
          <Button
            label={text("lucenesuite.client.common.retry")}
            color={ButtonColor.Secondary}
            size={ButtonSize.S}
            onClick={() => this.setState((s) => ({ failed: false, attempt: s.attempt + 1 }))}
          />
        }
      >
        {text("lucenesuite.client.common.pageerror")}
      </NotificationBarAlert>
    );
  }
}

/**
 * Wraps a page template so a render error inside it shows an alert with Retry instead of a blank page.
 * @param Template The page template the admin renders.
 * @returns A template with the same props, guarded by the error boundary.
 */
export const withPageErrorBoundary = <P extends object>(Template: ComponentType<P>): ComponentType<P> => {
  const Guarded = (props: P) => (
    <PageErrorBoundary>
      <Template {...props} />
    </PageErrorBoundary>
  );
  Guarded.displayName = `withPageErrorBoundary(${Template.displayName ?? Template.name})`;
  return Guarded;
};
