import { useEffect, useRef } from "react";
import { NameToggleButtons } from "@kentico/xperience-admin-components";
import { text } from "../text.ts";

/** The two views of a query tester search. */
export type View = "results" | "compare";

const VIEWS: readonly View[] = ["results", "compare"];

/** The Results and Compare buttons; the chosen one is announced as pressed. */
export const ViewToggle = ({ view, onChange }: { view: View; onChange: (view: View) => void }) => {
  const group = useRef<HTMLDivElement>(null);
  // Kentico's toggle buttons show the choice by color only and take no ARIA props; it is set on the native buttons.
  useEffect(() => {
    group.current?.querySelectorAll("button").forEach((button, i) => button.setAttribute("aria-pressed", String(VIEWS[i] === view)));
  });
  return (
    <div ref={group} role="group" aria-label={text("lucenesuite.client.querytester.view")}>
      <NameToggleButtons
        selectedItemId={view}
        items={[
          { id: "results", label: text("lucenesuite.client.querytester.view.results") },
          { id: "compare", label: text("lucenesuite.client.querytester.view.compare") },
        ]}
        onChange={(id) => onChange(id as View)}
      />
    </div>
  );
};
