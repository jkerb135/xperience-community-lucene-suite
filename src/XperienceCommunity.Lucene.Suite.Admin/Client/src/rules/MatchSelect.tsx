import { useEffect, useRef } from "react";
import { MenuItem, Select, Spacing } from "@kentico/xperience-admin-components";
import { matchOptions, type Match } from "./conditions";

/**
 * The Any/All choice inside an operator sentence ("Matches when [all] of these conditions are true."). It has no visible label of its own:
 * the sentence around it names it.
 * @param id The select's id.
 * @param labelledBy Ids of the sentence's text before and after the select.
 * @param value The current match.
 * @param editable Whether the match can be changed.
 * @param onChange Called with the chosen match.
 */
export const MatchSelect = ({
  id,
  labelledBy,
  value,
  editable,
  onChange,
}: {
  readonly id: string;
  readonly labelledBy: string;
  readonly value: Match;
  readonly editable: boolean;
  readonly onChange: (match: Match) => void;
}) => {
  const input = useRef<HTMLInputElement>(null);
  // Select takes no aria-labelledby prop; it is set on its native input.
  useEffect(() => input.current?.setAttribute("aria-labelledby", labelledBy), [labelledBy]);
  return (
    // Wide enough for the longer choice; the sentence's segments do not stretch.
    <div style={{ minWidth: `calc(${Spacing.XXXXL} * 2)` }}>
      <Select id={id} value={value} readOnly={!editable} inputRef={input} onChange={(selected) => selected && onChange(selected as Match)}>
        {matchOptions().map((option) => (
          <MenuItem key={option.value} primaryLabel={option.label} value={option.value} selected={option.value === value} />
        ))}
      </Select>
    </div>
  );
};
