// Interchange Architect. Original work by TevBenji, 2026-11 (from Footbridge Builder). GPL-3.0.
export type ToolStage = "Closed" | "Drawing" | "Planning" | "Planned" | "Failed";
const STAGES: readonly ToolStage[] = ["Closed", "Drawing", "Planning", "Planned", "Failed"];

export interface Settings {
    /** The panel's top-left corner as a fraction of the screen; below 0 is its usual place. */
    panelX: number;
    panelY: number;
    panelCollapsed: boolean;
}

export interface PanelPlace { x: number; y: number; }

export interface ToolState {
    stage: ToolStage;
    corners: number;
    areaClosed: boolean;
    areaSquareMetres: number;
    /** Open road ends the tool found in the area. */
    openEnds: number;
    summary: string;
    messages: string[];
    /** A Discord link is set, so its buttons show. */
    discord: boolean;
    settings: Settings;
}

const object = (value: unknown): Record<string, unknown> =>
    value !== null && typeof value === "object" && !Array.isArray(value) ? value as Record<string, unknown> : {};
const text = (value: unknown): string => typeof value === "string" ? value : "";
const flag = (value: unknown, fallback: boolean): boolean => typeof value === "boolean" ? value : fallback;
const number = (value: unknown, fallback: number, minimum: number, maximum: number): number =>
    typeof value === "number" && Number.isFinite(value) ? Math.max(minimum, Math.min(maximum, value)) : fallback;
const whole = (value: unknown, fallback: number, minimum: number, maximum: number): number =>
    Math.round(number(value, fallback, minimum, maximum));

/** Never throws: a missing binding or broken JSON reads as a closed tool, so the panel can't take the game UI down. */
export function readState(raw: unknown): ToolState {
    let parsed = raw;
    try { if (typeof raw === "string") parsed = JSON.parse(raw); }
    catch { parsed = null; }
    const state = object(parsed);
    const settings = object(state.settings);
    return {
        stage: STAGES.includes(state.stage as ToolStage) ? state.stage as ToolStage : "Closed",
        corners: whole(state.corners, 0, 0, 1000),
        areaClosed: flag(state.areaClosed, false),
        areaSquareMetres: number(state.areaSquareMetres, 0, 0, 1e8),
        openEnds: whole(state.openEnds, 0, 0, 10000),
        summary: text(state.summary),
        messages: Array.isArray(state.messages) ? state.messages.filter((value): value is string => typeof value === "string") : [],
        discord: flag(state.discord, false),
        settings: {
            panelX: number(settings.panelX, -1, -1, 1),
            panelY: number(settings.panelY, -1, -1, 1),
            panelCollapsed: flag(settings.panelCollapsed, false),
        },
    };
}

export function statusLine(state: ToolState): string {
    switch (state.stage) {
        case "Drawing":
            if (state.areaClosed) return state.summary || "Area drawn";
            return state.corners === 0 ? "Draw the area" : "Click the first corner to close the area";
        case "Planning": return "Reading the area...";
        case "Planned": return state.summary || "Ready to build";
        case "Failed": return state.summary || "Something went wrong";
        default: return "";
    }
}

/** The small print under the status: what the mouse and keys do right now. */
export function hintLine(state: ToolState): string {
    if (state.corners === 0) return "Click to place corners · Esc to close";
    if (!state.areaClosed) return "Click to add a corner · Right-click to remove one · Esc to clear";
    return "Drag a corner or an edge to reshape · Ctrl+Z to undo · Esc to clear";
}

/** "12.4 ha", for the area chip. */
export function hectares(squareMetres: number): string {
    return `${(squareMetres / 10000).toFixed(1)} ha`;
}

/** The saved place, or null for the usual one. */
export function panelPlace(settings: Settings): PanelPlace | null {
    return settings.panelX < 0 || settings.panelY < 0 ? null : { x: settings.panelX, y: settings.panelY };
}

const within = (value: number, size: number, screen: number) => Math.max(0, Math.min(Math.max(0, screen - size), value));

/** The panel's top-left corner in pixels for a saved place, with all of the panel on screen. */
export function placeOnScreen(place: PanelPlace, width: number, height: number, screenWidth: number, screenHeight: number) {
    return { left: within(place.x * screenWidth, width, screenWidth), top: within(place.y * screenHeight, height, screenHeight) };
}

/** The place to save for a panel dragged to this corner, kept fully on screen. */
export function placeFromDrag(left: number, top: number, width: number, height: number, screenWidth: number, screenHeight: number): PanelPlace {
    return { x: within(left, width, screenWidth) / Math.max(1, screenWidth), y: within(top, height, screenHeight) / Math.max(1, screenHeight) };
}
