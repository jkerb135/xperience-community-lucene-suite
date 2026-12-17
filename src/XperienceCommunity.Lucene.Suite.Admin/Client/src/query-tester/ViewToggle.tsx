import { useEffect, useRef } from "react";
import { NameToggleButtons } from "@kentico/xperience-admin-components";

/** The two views of a query tester search. */
export type View = "results" | "compare";

const VIEWS: readonly { readonly id: View; readonly label: string }[] = [
  { id: "results", label: "Results" },
  { id: "compare", label: "Compare" },
];

/** The Results and Compare buttons; the chosen one is announced as pressed. */
export const ViewToggle = ({ view, onChange }: { view: View; onChange: (view: View) => void }) => {
  const group = useRef<HTMLDivElement>(null);
  // Kentico's toggle buttons show the choice by color only and take no ARIA props; it is set on the native buttons.
  useEffect(() => {
    group.current?.querySelectorAll("button").forEach((button, i) => button.setAttribute("aria-pressed", String(VIEWS[i].id === view)));
  });
  return (
    <div ref={group} role="group" aria-label="View">
      <NameToggleButtons selectedItemId={view} items={[...VIEWS]} onChange={(id) => onChange(id as View)} />
    </div>
  );
};
