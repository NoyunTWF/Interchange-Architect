// Interchange Architect. Original work by TevBenji, 2026-11 (from Footbridge Builder). GPL-3.0.
export type ToolStage = "Closed" | "Drawing" | "Planning" | "Planned" | "Building" | "Built" | "Failed";
const STAGES: readonly ToolStage[] = ["Closed", "Drawing", "Planning", "Planned", "Building", "Built", "Failed"];

export type Priority = "Balanced" | "TrafficFlow" | "Looks" | "Compact" | "Cheapest" | "LowProfile" | "Quiet" | "FitsTheLand" | "RoomToGrow" | "Safety";

/** Every priority in the order the stepper walks them, with its name and what it favours. */
export const PRIORITIES: readonly { id: Priority; label: string; meaning: string }[] = [
    { id: "Balanced", label: "Balanced", meaning: "A bit of everything." },
    { id: "TrafficFlow", label: "Traffic flow", meaning: "Fast ramps, flyovers over loops, no weaving, long merges." },
    { id: "Looks", label: "Looks", meaning: "Symmetry, smooth curves, real-world proportions." },
    { id: "Compact", label: "Compact", meaning: "The smallest footprint that passes the rules." },
    { id: "Cheapest", label: "Cheapest", meaning: "Fewest and shortest bridges, least earthwork." },
    { id: "LowProfile", label: "Low profile", meaning: "Fewest levels, lowest heights." },
    { id: "Quiet", label: "Quiet", meaning: "Ramps low and away from homes." },
    { id: "FitsTheLand", label: "Fits the land", meaning: "Least reshaping, follows the hill." },
    { id: "RoomToGrow", label: "Room to grow", meaning: "Space to widen roads later." },
    { id: "Safety", label: "Safety", meaning: "Gentle loops, long merges, no tight curves at speed." },
];

export interface Settings {
    /** The panel's top-left corner as a fraction of the screen; below 0 is its usual place. */
    panelX: number;
    panelY: number;
    panelCollapsed: boolean;
    priority: Priority;
    /** 0 Compact … 1 Realistic. */
    size: number;
    shapeGround: boolean;
}

export interface PanelPlace { x: number; y: number; }

/** A turn's form: loops and flyovers between highways, diagonals and loops on a service interchange. */
export type TurnForm = "Loop" | "Flyover" | "Sweep" | "Diagonal" | "Both";
const FORMS: readonly TurnForm[] = ["Loop", "Flyover", "Sweep", "Diagonal", "Both"];

/** One entry of the design picker: a named family or a saved design, and whether it fits the site. */
export interface DesignOption {
    name: string;
    /** The kind of site it is for; "Custom" for saved designs. */
    group: string;
    /** Other words to find it by, e.g. "SPUI". */
    also: string;
    saved: boolean;
    /** Made for this kind of site. */
    applies: boolean;
    fits: boolean;
    /** Fits only with the shortest ramps and tightest curves. */
    squeezed: boolean;
    reason: string;
}

export interface PickerState {
    /** "" for Auto, "family:<name>", "saved:<name>", or "edit" for changed turns. */
    pick: string;
    options: DesignOption[];
    /** Why the pick can't be built here; empty when it can. */
    failed: string;
    /** Names of families to try instead. */
    others: string[];
    /** Why the pick would look cramped; empty when it looks fine. */
    cramped: string;
    canSave: boolean;
    /** The design on show is no named type. */
    custom: boolean;
    canEdit: boolean;
    /** The editor's turns, in words, with each one's form; the forms a turn may take. */
    turns: { label: string; form: TurnForm }[];
    choices: { form: TurnForm; label: string }[];
    collectorsShown: boolean;
    collectors: boolean;
    /** The most levels the design may stack, 0 for any, up to mostLevels. */
    levels: number;
    mostLevels: number;
    longestName: number;
}

export interface ToolState {
    stage: ToolStage;
    corners: number;
    areaClosed: boolean;
    areaSquareMetres: number;
    /** Open road ends the tool found in the area. */
    openEnds: number;
    /** What the ends make, e.g. "4 open ends: two highways crossing at 72°". */
    endsLine: string;
    summary: string;
    /** The shown design's nearest named type, its one-line reason and what it is made of. */
    label: string;
    reason: string;
    description: string;
    /** 1-based index of the shown design (0 = none) and how many there are. */
    design: number;
    designs: number;
    ramps: number;
    bridges: number;
    levels: number;
    /** 0..1 while building. */
    progress: number;
    canBuild: boolean;
    canRemove: boolean;
    /** What Remove last interchange would take away. */
    removeSummary: string;
    /** The last build's or removal's report, in plain words. */
    report: string[];
    /** One warning to show apart, e.g. Traffic mod lane connections; empty when none. */
    warning: string;
    messages: string[];
    /** A Discord link is set, so its buttons show. */
    discord: boolean;
    settings: Settings;
    picker: PickerState;
}

const object = (value: unknown): Record<string, unknown> =>
    value !== null && typeof value === "object" && !Array.isArray(value) ? value as Record<string, unknown> : {};
const text = (value: unknown): string => typeof value === "string" ? value : "";
const texts = (value: unknown): string[] => Array.isArray(value) ? value.filter((item): item is string => typeof item === "string") : [];
const flag = (value: unknown, fallback: boolean): boolean => typeof value === "boolean" ? value : fallback;
const number = (value: unknown, fallback: number, minimum: number, maximum: number): number =>
    typeof value === "number" && Number.isFinite(value) ? Math.max(minimum, Math.min(maximum, value)) : fallback;
const whole = (value: unknown, fallback: number, minimum: number, maximum: number): number =>
    Math.round(number(value, fallback, minimum, maximum));
const list = (value: unknown): Record<string, unknown>[] => Array.isArray(value) ? value.map(object) : [];
const form = (value: unknown): TurnForm | null => FORMS.includes(value as TurnForm) ? value as TurnForm : null;

/** The picker's part of the state; never throws, like readState. Lists are cut to sizes the panel can show. */
export function readPicker(raw: unknown): PickerState {
    const picker = object(raw);
    const mostLevels = whole(picker.mostLevels, 6, 1, 20);
    return {
        pick: text(picker.pick),
        options: list(picker.options).slice(0, 500).map(option => ({
            name: text(option.name), group: text(option.group), also: text(option.also), saved: flag(option.saved, false),
            applies: flag(option.applies, false), fits: flag(option.fits, false), squeezed: flag(option.squeezed, false), reason: text(option.reason),
        })).filter(option => option.name.length > 0),
        failed: text(picker.failed),
        others: texts(picker.others).slice(0, 3),
        cramped: text(picker.cramped),
        canSave: flag(picker.canSave, false),
        custom: flag(picker.custom, false),
        canEdit: flag(picker.canEdit, false),
        turns: list(picker.turns).slice(0, 8).filter(turn => form(turn.form) !== null)
            .map(turn => ({ label: text(turn.label), form: form(turn.form) as TurnForm })),
        choices: list(picker.choices).slice(0, FORMS.length).filter(choice => form(choice.form) !== null)
            .map(choice => ({ form: form(choice.form) as TurnForm, label: text(choice.label) || text(choice.form) })),
        collectorsShown: flag(picker.collectorsShown, false),
        collectors: flag(picker.collectors, false),
        levels: whole(picker.levels, 0, 0, mostLevels),
        mostLevels,
        longestName: whole(picker.longestName, 32, 1, 200),
    };
}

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
        endsLine: text(state.endsLine),
        summary: text(state.summary),
        label: text(state.label),
        reason: text(state.reason),
        description: text(state.description),
        design: whole(state.design, 0, 0, 1000),
        designs: whole(state.designs, 0, 0, 1000),
        ramps: whole(state.ramps, 0, 0, 10000),
        bridges: whole(state.bridges, 0, 0, 10000),
        levels: whole(state.levels, 0, 0, 10000),
        progress: number(state.progress, 0, 0, 1),
        canBuild: flag(state.canBuild, false),
        canRemove: flag(state.canRemove, false),
        removeSummary: text(state.removeSummary),
        report: texts(state.report),
        warning: text(state.warning),
        messages: texts(state.messages),
        discord: flag(state.discord, false),
        picker: readPicker(state.picker),
        settings: {
            panelX: number(settings.panelX, -1, -1, 1),
            panelY: number(settings.panelY, -1, -1, 1),
            panelCollapsed: flag(settings.panelCollapsed, false),
            priority: PRIORITIES.some(entry => entry.id === settings.priority) ? settings.priority as Priority : "Balanced",
            size: number(settings.size, 0.5, 0, 1),
            shapeGround: flag(settings.shapeGround, true),
        },
    };
}

export function statusLine(state: ToolState): string {
    switch (state.stage) {
        case "Drawing":
            if (state.areaClosed) return state.summary || "Area drawn";
            return state.corners === 0 ? "Draw the area" : "Click the first corner to close the area";
        case "Planning": return "Designing the interchange...";
        case "Planned": return state.summary || "Ready to build";
        case "Building": return state.summary || "Building...";
        case "Built": return state.summary || "Built";
        case "Failed": return state.summary || "Something went wrong";
        default: return "";
    }
}

/** The small print under the status: what the mouse and keys do right now. */
export function hintLine(state: ToolState): string {
    if (state.stage === "Building") return "Wait until the build is done";
    if (state.corners === 0) return "Click to place corners · Esc to close";
    if (!state.areaClosed) return "Click to add a corner · Right-click to remove one · Esc to clear";
    return "Drag a corner or an edge to reshape · Ctrl+Z to undo · Esc to clear";
}

/** "12.4 ha", for the area chip. */
export function hectares(squareMetres: number): string {
    return `${(squareMetres / 10000).toFixed(1)} ha`;
}

/** "1 of 4", or "" when there is no design. */
export function designLine(design: number, designs: number): string {
    return design > 0 && designs > 0 ? `${Math.min(design, designs)} of ${designs}` : "";
}

/** The priority's entry; Balanced for anything unknown. */
export function priorityInfo(priority: string) {
    return PRIORITIES.find(entry => entry.id === priority) ?? PRIORITIES[0];
}

/** The priority one step along (wrapping round), for the stepper's arrows. */
export function stepPriority(priority: string, step: number): Priority {
    const index = Math.max(0, PRIORITIES.findIndex(entry => entry.id === priority));
    const count = PRIORITIES.length;
    return PRIORITIES[((index + step) % count + count) % count].id;
}

/** What the size slider says for a value: its end's name at the ends, a lean in between. */
export function sizeLine(size: number): string {
    if (size <= 0.05) return "Compact";
    if (size >= 0.95) return "Realistic";
    if (Math.abs(size - 0.5) < 0.05) return "Middle";
    return size < 0.5 ? "Nearer compact" : "Nearer realistic";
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
