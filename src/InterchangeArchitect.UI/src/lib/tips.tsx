// Native hover tooltips. Same bubble as the game's tool tooltips (cs2/ui Tooltip) with the vanilla DescriptionTooltip
// title/description styling.
// Adapted from Grid Road Generator (Ti4goc). Note: a plain HTML title attribute shows nothing in
// Gameface, so every hint must go through a Tooltip.
// Adapted from Placemaker (jackwrichards, GPL-3.0). Modified by TevBenji, 2026-11: the toolbar tooltip with a hotkey footer and a description for every row; by way of Footbridge Builder.
import React from "react";
import * as ui from "cs2/ui";
import styles from "../Panel.module.css";

/** What each row does, shown when the pointer rests on it. Keyed by the row's label. */
export const TIPS: Record<string, string> = {
    "Open road ends": "Ends of roads in the area with nothing joined to them: where the interchange will connect. On the map, green ends bring traffic in, orange ends take it out, blue ends do both.",
    "Area": "The size of the area you drew.",
    "Clear area": "Removes the area so you can draw a new one. Ctrl+Z brings it back.",
    "Report a bug": "Opens a new issue on GitHub. Add a screenshot and your InterchangeArchitect.log.",
    "Discord": "Questions, ideas and news.",
};

export function Tip({ label, children }: { label?: string; children: React.ReactElement }) {
    const text = label ? TIPS[label] : undefined;
    if (!text || !ui.Tooltip) return children;
    return <ui.Tooltip direction="right" delayTime={400} hideOnInteraction tooltip={<div className={styles.tip}>
        <strong>{label}</strong>
        <div>{text}</div>
    </div>}>{children}</ui.Tooltip>;
}

export function ToolbarTip({ children }: { children: React.ReactElement }) {
    if (!ui.Tooltip) return children;
    return <ui.Tooltip direction="up" delayTime={250} tooltip={<div className={styles.tip}>
        <strong>Interchange Architect</strong>
        <div>Draw an area over the open ends of the highways to join. The tool finds every open road end inside it.</div>
        <div className={styles.hotkey}>Ctrl+Shift+J</div>
    </div>}>{children}</ui.Tooltip>;
}
