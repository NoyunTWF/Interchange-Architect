// Bindings to Game/UI/PlacemakerUISystem (shapes: ../contract.ts, which is authoritative).
// Adapted from Placemaker (jackwrichards, GPL-3.0). Modified by TevBenji, 2026-11: one defensive JSON state binding and the Interchange Architect triggers; by way of Footbridge Builder.
import { useEffect, useMemo, useState } from "react";
import { subscribeLang } from "./lang";
import { bindValue, trigger, useValue, ValueBinding } from "cs2/api";
import { readState } from "./state";

const GROUP = "InterchangeArchitect";
const emptyBinding: ValueBinding<unknown> = {
    value: null,
    subscribe: () => ({ value: null, setChangeListener: () => undefined, dispose: () => undefined }),
    dispose: () => undefined,
};
const stateBinding = (() => {
    try { return bindValue<unknown>(GROUP, "state", null); }
    catch (error) { console.warn("[InterchangeArchitect] State binding unavailable", error); return emptyBinding; }
})();

export function useToolState() {
    const raw = useValue(stateBinding);
    return useMemo(() => readState(raw), [raw]);
}

export type Action = "toggleTool" | "close" | "clearArea" | "undo" | "build" | "removeLast" | "nextDesign" | "growArea";
export type TextTrigger = "openLink" | "setLanguage" | "setPriority" | "pickDesign" | "editDesign" | "saveDesign" | "deleteDesign";
export type ToggleTrigger = "setPanelCollapsed" | "setShapeGround" | "setPicking";
export type NumberTrigger = "setSize" | "stepLaneEnd";
export type PlaceTrigger = "setPanelPlace" | "setWayLanes";
export function act(name: Action): void;
export function act(name: TextTrigger, value: string): void;
export function act(name: ToggleTrigger, value: boolean): void;
export function act(name: NumberTrigger, value: number): void;
export function act(name: PlaceTrigger, x: number, y: number): void;
export function act(name: Action | TextTrigger | ToggleTrigger | NumberTrigger | PlaceTrigger, value?: string | boolean | number, second?: number): void {
    try {
        if (value === undefined) trigger(GROUP, name);
        else if (second !== undefined) trigger(GROUP, name, value, second);
        else trigger(GROUP, name, value);
    } catch (error) { console.error(`[InterchangeArchitect] Trigger ${name} failed`, error); }
}

/** The game's own UI sounds, through its audio binding; silent when the binding is missing. */
export function playSound(sound: "hover-item" | "select-item" | "toggle-on" | "toggle-off"): void {
    try { trigger("audio", "playSound", sound, 1); }
    catch { /* no audio binding */ }
}
