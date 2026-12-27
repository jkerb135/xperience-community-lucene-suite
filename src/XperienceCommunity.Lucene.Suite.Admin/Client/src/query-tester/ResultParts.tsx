import type { CSSProperties, ReactElement } from "react";
import {
  BorderRadius,
  CellType,
  Colors,
  ColumnContentType,
  Icon,
  NotificationBarWarning,
  Spacing,
  Tag,
  type ComponentCell,
  type StringCell,
  type TableColumn,
} from "@kentico/xperience-admin-components";
import {
  appliedSynonymRows,
  correctionRows,
  firedRuleRows,
  removedStopwordRows,
  skippedRuleRows,
  type AppliedSynonym,
  type Correction,
  type DidYouMeanLine as DidYouMeanLineState,
  type FiredRule,
  type RemovedStopword,
  type SkippedRule,
} from "./state";
import { Trans } from "react-i18next";
import { text } from "../text.ts";
import type { Hit } from "./compare";

export const column = (name: string, caption: string, maxWidth = 40, minWidth = 12): TableColumn => ({
  name,
  caption,
  visible: true,
  minWidth,
  maxWidth,
  contentType: ColumnContentType.Text,
  sortable: false,
  searchable: false,
});

/** The # column of both views: wide enough for the highest position a search can reach. */
export const positionColumn = column("position", "#", 5, 4);

/** The Score column of both views, at least as wide as a score with its shortest bar. */
export const scoreColumn = () => column("score", text("lucenesuite.client.querytester.score"), 22, 11);

/** Every stored value of a field, joined; empty when the hit has none. */
export const fieldText = (hit: Hit, field: string) => (hit.fields[field] ?? []).join(", ");

/**
 * Opens a hit's details.
 * @param returnTo Finds the element that gets focus when the details close. It is looked up then, because the table can have rendered again.
 */
export type OpenHit = (hit: Hit, firedRules: readonly FiredRule[], returnTo: () => HTMLElement | null) => void;

/**
 * Id of the title button of the i-th hit. It follows the document rather than its position, so focus finds it after a new render;
 * several hits of one document (one per language) are numbered.
 */
export const titleButtonId = (table: string, hits: readonly Hit[], i: number) =>
  `${table}-title-${hits[i].itemGuid ?? "none"}-${hits.slice(0, i).filter((hit) => hit.itemGuid === hits[i].itemGuid).length}`;

// Stored fields can hold content HTML: they are only ever passed as plain strings (StringCell, TextWithLabel without valueAsHtml).
export const cell = (value: string, columnName: string): StringCell => ({ type: CellType.String, value, columnName });

/** The npm 31.9.1 ComponentCell renders `component` as a component type with no props: build it from the row's data only, inside a memo. */
export const componentCell = (columnName: string, component: () => ReactElement): ComponentCell => ({ type: CellType.Component, columnName, component });

const wrapStyle: CSSProperties = { display: "flex", flexWrap: "wrap", alignItems: "center", gap: Spacing.S };

const chipStyle: CSSProperties = {
  display: "inline-flex",
  alignItems: "center",
  gap: Spacing.XS,
  maxWidth: "100%",
  padding: `${Spacing.XS} 10px`,
  border: `${Spacing.Micro} solid var(--color-border-default)`,
  borderRadius: BorderRadius.RadiusM,
  color: "var(--color-product-hover)",
  textDecoration: "none",
};

/** One chip per fired rule, linking to its edit page; the icon is decorative, so the chip's name is its text. */
export const RuleChips = ({ rules }: { rules: readonly FiredRule[] }) => (
  <div style={wrapStyle}>
    {firedRuleRows(rules, window.location.pathname).map((rule) =>
      rule.href ? (
        <a key={rule.ruleId} href={rule.href} style={chipStyle}>
          <span aria-hidden="true" style={{ display: "inline-flex" }}>
            <Icon name={rule.icon} />
          </span>
          <span>
            <strong>{rule.label}</strong>
            {rule.summary && ` · ${rule.summary}`}
          </span>
        </a>
      ) : (
        <span key={rule.ruleId} style={{ ...chipStyle, color: "var(--color-text-low-emphasis)" }}>
          {text("lucenesuite.client.querytester.deleted", { name: rule.label })}
        </span>
      ),
    )}
  </div>
);

/**
 * One row per skipped rule: a chip like a fired rule's, with a warning icon, linking to the rule's edit page, followed by the reason and
 * the type in secondary text. A rule deleted since is plain text.
 */
export const SkippedRuleChips = ({ rules }: { rules: readonly SkippedRule[] }) => (
  <ul style={{ display: "flex", flexDirection: "column", gap: Spacing.S, listStyle: "none", margin: 0, padding: 0 }}>
    {skippedRuleRows(rules, window.location.pathname).map((rule) => (
      <li key={rule.ruleId} style={wrapStyle}>
        {rule.href ? (
          <a href={rule.href} style={chipStyle}>
            <span aria-hidden="true" style={{ display: "inline-flex" }}>
              <Icon name="xp-exclamation-triangle-inverted" />
            </span>
            <strong>{rule.label}</strong>
          </a>
        ) : (
          <span style={{ ...chipStyle, color: "var(--color-text-low-emphasis)" }}>{text("lucenesuite.client.querytester.deleted", { name: rule.label })}</span>
        )}
        <span style={{ color: "var(--color-text-low-emphasis)" }}>{rule.detail}</span>
      </li>
    ))}
  </ul>
);

/** Applied synonyms as Tags that open the synonym's edit page; a synonym deleted since is plain text. */
export const SynonymTags = ({ synonyms }: { synonyms: readonly AppliedSynonym[] }) => (
  <div style={wrapStyle}>
    {appliedSynonymRows(synonyms, window.location.pathname).map(({ key, label, href }) =>
      href ? (
        <Tag key={key} label={label} onClick={() => window.location.assign(href)} />
      ) : (
        <span key={key}>{text("lucenesuite.client.querytester.deleted", { name: label })}</span>
      ),
    )}
  </div>
);

/**
 * Removed stopwords as chips that open the set that removed each word, named "Stopword {word}, open set {set}";
 * a word whose set no longer exists is a plain, neutral Tag.
 * @param words Removed words in query order.
 */
export const StopwordTags = ({ words }: { words: readonly RemovedStopword[] }) => (
  <div style={wrapStyle}>
    {removedStopwordRows(words, window.location.pathname).map(({ key, label, href, accessibleName }) =>
      href ? (
        <a key={key} href={href} aria-label={accessibleName} title={accessibleName} style={chipStyle}>
          {label}
        </a>
      ) : (
        <Tag key={key} label={label} />
      ),
    )}
  </div>
);

/**
 * Typo corrections as plain Tags, "typed → corrected"; there is nothing to open, so they are not links.
 * @param corrections Corrections in query order.
 */
export const CorrectionTags = ({ corrections }: { corrections: readonly Correction[] }) => (
  <div style={wrapStyle}>
    {correctionRows(corrections).map(({ key, label }) => (
      <Tag key={key} label={label} />
    ))}
  </div>
);

// The suggestion runs a search in the page rather than navigating, so it is a button drawn as a text link.
const suggestionStyle: CSSProperties = {
  padding: 0,
  border: "none",
  background: "none",
  font: "inherit",
  color: Colors.Link,
  textDecoration: "underline",
  cursor: "pointer",
};

/**
 * The "Did you mean" line of a search: the suggestion with its source, or a warning when it could not be computed; nothing otherwise.
 * @param line The line state from didYouMeanLine.
 * @param onRun Runs the suggestion as the tester's query.
 */
export const DidYouMeanLine = ({ line, onRun }: { line: DidYouMeanLineState; onRun: (text: string) => void }) =>
  line.kind === "failed" ? (
    <NotificationBarWarning>{text("lucenesuite.client.querytester.didyoumean.failed")}</NotificationBarWarning>
  ) : line.kind === "shown" ? (
    // The admin colors unstyled text red on purpose, so the line sets the default text color itself.
    <span style={{ color: "var(--color-text-default-on-light)" }}>
      {/* The parts hold their own text, so a suggestion with tags in it is shown as typed. */}
      <Trans
        i18nKey="lucenesuite.client.querytester.didyoumean"
        components={{
          suggestion: (
            <button type="button" style={suggestionStyle} onClick={() => onRun(line.text)}>
              {line.text}
            </button>
          ),
          source: <span style={{ color: "var(--color-text-low-emphasis)" }}>{line.source}</span>,
        }}
      />
    </span>
  ) : null;

interface TitleCellProps {
  /** Id of the button, which focus returns to when the details close. */
  readonly id: string;
  readonly title: string;
  /** Position of a pinned hit; null for an organic one. */
  readonly pinnedAt: number | null;
  readonly pinnedBy: string | null;
  readonly onOpen: () => void;
}

// A column of results lists many titles, so only the link color marks them as buttons.
const titleButtonStyle: CSSProperties = {
  ...suggestionStyle,
  textDecoration: "none",
  textAlign: "left",
  minWidth: 0,
  overflow: "hidden",
  textOverflow: "ellipsis",
  whiteSpace: "nowrap",
};

/** Result title on one line, as a button that opens the hit's details, after a "Pinned #n" Tag when a rule pinned the hit. */
export const TitleCell = ({ id, title, pinnedAt, pinnedBy, onOpen }: TitleCellProps) => (
  <span style={{ display: "flex", alignItems: "center", gap: Spacing.S, minWidth: 0 }}>
    {pinnedAt !== null && (
      <span style={{ flexShrink: 0 }}>
        <Tag
          label={text("lucenesuite.client.querytester.pinned", { position: pinnedAt })}
          background={{ color: Colors.BackgroundSelected }}
          tooltipText={pinnedBy ? text("lucenesuite.client.querytester.pinnedby", { rule: pinnedBy }) : undefined}
        />
      </span>
    )}
    <button
      type="button"
      id={id}
      title={title}
      aria-haspopup="dialog"
      style={titleButtonStyle}
      onClick={(event) => {
        // The row opens the details on click too; without this they would open twice.
        event.stopPropagation();
        onOpen();
      }}
    >
      {title}
    </button>
  </span>
);
