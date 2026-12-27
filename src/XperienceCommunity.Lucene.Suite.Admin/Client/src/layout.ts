import type { CSSProperties } from "react";

/**
 * Root style of every custom Suite page template: the same right gutter native Kentico 31.9.1 pages keep between
 * their content and the scrollbar (listings and edit forms measure 104 px at every width; a 13 × 8 px column).
 */
export const pageStyle: CSSProperties = { paddingRight: "104px" };

/** Font sizes of the admin components (the admin defines no CSS variables for type): S labels and captions, M body, XL figures. */
export const FontSize = { S: "12px", M: "14px", XL: "24px" } as const;

/** Line heights of the admin components, for the font sizes above. */
export const LineHeight = { L: "20px", XXL: "32px" } as const;

/**
 * The shadows of Paper's XS and M elevations, for a surface that cannot be a Paper, such as a card that is a button or a
 * dragged row; the admin defines no shadow variables.
 */
export const Shadow = { XS: "0 0 8px rgba(38, 38, 38, 0.03)", M: "0 8px 16px rgba(38, 38, 38, 0.16), 0 0 8px rgba(38, 38, 38, 0.03)" } as const;
