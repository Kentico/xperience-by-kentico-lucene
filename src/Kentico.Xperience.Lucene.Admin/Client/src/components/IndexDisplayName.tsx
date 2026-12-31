import {
  Colors,
  getDataTestId,
  Tag,
} from "@kentico/xperience-admin-components";
import type React from "react";

const NOT_SET_TOOLTIP =
  "This index has no display name, so its code name is shown. Set a display name in Configuration > Index settings.";

const codeNameStyle: React.CSSProperties = {
  color: Colors.TextLowEmphasis,
  fontStyle: "italic",
};

const wrapperStyle: React.CSSProperties = {
  display: "inline-flex",
  alignItems: "center",
  flexWrap: "wrap",
  gap: "0.5em",
};

/** True when an index has a display name (stored names are trimmed; empty means not set). */
export const hasDisplayName = (
  displayName: string | null | undefined,
): boolean => (displayName ?? "").trim() !== "";

/** Tag marking an index without a display name. */
export const NoDisplayNameTag = (): React.JSX.Element => (
  <Tag
    label="No display name"
    readOnly
    tooltipText={NOT_SET_TOOLTIP}
    dataTestId={getDataTestId("no-display-name")}
  />
);

/**
 * Name of an index: its display name, or, when none is set, its code name in muted italics with a
 * "No display name" tag.
 */
export const IndexDisplayName = ({
  displayName,
  indexName,
}: {
  readonly displayName: string;
  readonly indexName: string;
}): React.JSX.Element =>
  hasDisplayName(displayName) ? (
    <>{displayName}</>
  ) : (
    <span style={wrapperStyle} data-display-name-set="false">
      <span style={codeNameStyle}>{indexName}</span>
      <NoDisplayNameTag />
    </span>
  );
