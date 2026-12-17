import type { CSSProperties, ReactNode } from "react";
import { Headline, HeadlineSize, Spacing } from "@kentico/xperience-admin-components";
import type { Tone } from "./report.ts";
import { text } from "../text.ts";

// Only tokens the admin runtime defines (checked with getComputedStyle); the kit repo has newer ones that resolve to nothing there.
// npm Spacing values are strings ("1px"), so they are used as-is, never with a unit appended.
export const TONE_COLOR: Record<Tone, string> = {
  good: "var(--color-success-text)",
  bad: "var(--color-alert-text)",
  neutral: "var(--color-text-low-emphasis)",
};
/** The hidden word that says whether a change is good or bad, so the meaning is never color-only; none for a neutral change. */
const toneWord = (tone: Tone): string =>
  tone === "good" ? text("lucenesuite.client.reports.tone.better") : tone === "bad" ? text("lucenesuite.client.reports.tone.worse") : "";
export const ACCENT = "linear-gradient(135deg, var(--color-product), var(--color-product-hover))";
export const BORDER = `${Spacing.Micro} solid var(--color-paper-border)`;

const eyebrowStyle: CSSProperties = {
  display: "block",
  textTransform: "uppercase",
  letterSpacing: "0.12em",
  fontSize: "smaller",
  fontWeight: 600,
  color: "var(--color-text-low-emphasis)",
};

export const visuallyHidden: CSSProperties = {
  position: "absolute",
  width: 1,
  height: 1,
  margin: -1,
  padding: 0,
  overflow: "hidden",
  clip: "rect(0 0 0 0)",
  whiteSpace: "nowrap",
  border: 0,
};

export const Eyebrow = ({ children, color }: { children: ReactNode; color?: string }) => (
  <span style={color ? { ...eyebrowStyle, color } : eyebrowStyle}>{children}</span>
);

/**
 * A section title: an optional eyebrow line above the heading. Pass it as a Card `headline`, which styles the title itself
 * and adds no heading role; elsewhere (side panels) pass `size` to style it as a Headline.
 */
export const SectionTitle = ({ eyebrow, title, level = 2, size }: { eyebrow?: string; title: string; level?: 2 | 3; size?: HeadlineSize }) => (
  <div>
    {eyebrow && <Eyebrow>{eyebrow}</Eyebrow>}
    <div role="heading" aria-level={level}>
      {size ? <Headline size={size}>{title}</Headline> : title}
    </div>
  </div>
);

/** Signed change text plus a hidden better/worse, so the meaning is never colour-only. */
export const DeltaText = ({ text, tone, onAccent }: { text: string; tone: Tone; onAccent?: boolean }) => (
  <span style={{ color: onAccent ? "inherit" : TONE_COLOR[tone], fontWeight: tone === "neutral" ? 400 : 600 }}>
    {text}
    {tone !== "neutral" && <span style={visuallyHidden}>{` ${toneWord(tone)}`}</span>}
  </span>
);

// Module-level so the callback ref is stable: it focuses a panel's content once, when it mounts.
export const focusOnMount = (element: HTMLElement | null) => element?.focus();
