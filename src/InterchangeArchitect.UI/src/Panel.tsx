// Interchange Architect. Original work by TevBenji, 2026-11 (from Footbridge Builder's panel). GPL-3.0.
// The layout follows Placemaker's panel (jackwrichards, GPL-3.0): docked on the right. The look is the game's own: its panel
// colours and font, and pill buttons. Plain elements rather than cs2/ui components, so nothing depends on the vanilla themes.
import React, { useEffect, useLayoutEffect, useRef, useState } from "react";
import { act, playSound, useToolState } from "./lib/bindings";
import { ErrorBoundary } from "./lib/errorBoundary";
import { hectares, hintLine, PanelPlace, panelPlace, placeFromDrag, placeOnScreen, statusLine, ToolState } from "./lib/state";
import { Tip } from "./lib/tips";
import icon from "./assets/interchange-architect.svg";
import closeIcon from "./assets/close.svg";
import chevronIcon from "./assets/chevron.svg";
import bugIcon from "./assets/bug.svg";
import chatIcon from "./assets/chat.svg";
import styles from "./Panel.module.css";

const classes = (...names: (string | false | undefined)[]) => names.filter(Boolean).join(" ");

const stopEvent = (event: React.SyntheticEvent) => event.stopPropagation();

const LINKS = [
    { key: "bug", label: "Report a bug", icon: bugIcon },
    { key: "discord", label: "Discord", icon: chatIcon },
];

function Button({ children, onSelect, disabled = false, className, label }: React.PropsWithChildren<{
    onSelect: () => void; disabled?: boolean; className?: string; label?: string;
}>) {
    return <button type="button" aria-label={label}
        className={classes(styles.button, className, disabled && styles.disabled)}
        onMouseEnter={() => { if (!disabled) playSound("hover-item"); }}
        onClick={event => {
            event.stopPropagation();
            if (disabled) return;
            playSound("select-item");
            onSelect();
        }}>{children}</button>;
}

function Stat({ label, value }: { label: string; value: string }) {
    return <Tip label={label}><div className={styles.stat}>
        <div className={styles.statLabel}>{label}</div>
        <div className={styles.statValue}>{value}</div>
    </div></Tip>;
}

function statusTone(state: ToolState) {
    if (state.stage === "Failed") return styles.toneBad;
    if (state.stage === "Planning") return styles.toneBusy;
    if (state.stage === "Planned") return styles.toneGood;
    return styles.toneIdle;
}

/**
 * Where the panel sits. The docked place comes from the CSS; a drag only offsets the panel from it, so the docked height
 * limit still applies and the body still scrolls. Checked after every render, because the panel's height changes.
 */
function usePanelPlace(saved: PanelPlace | null, closed: boolean) {
    const dock = useRef<HTMLDivElement>(null);
    const panel = useRef<HTMLDivElement>(null);
    const stopDragging = useRef<(() => void) | null>(null);
    const [place, setPlace] = useState(saved);
    useEffect(() => setPlace(saved), [saved?.x, saved?.y]);
    useEffect(() => () => stopDragging.current?.(), [closed]);
    // A new resolution: render again, so the check below keeps the panel on the new screen.
    const [, setResized] = useState(0);
    useEffect(() => {
        const resized = () => setResized(count => count + 1);
        window.addEventListener("resize", resized);
        return () => window.removeEventListener("resize", resized);
    }, []);
    useLayoutEffect(() => {
        if (!panel.current || !dock.current) return;
        const home = dock.current.getBoundingClientRect();
        const box = panel.current.getBoundingClientRect();
        const at = place ? placeOnScreen(place, box.width, box.height, window.innerWidth, window.innerHeight) : home;
        panel.current.style.left = `${at.left - home.left}px`;
        panel.current.style.top = `${at.top - home.top}px`;
    });

    // Gameface has no HTML drag and drop. A press with no real movement stays a click, so a double-click moves nothing.
    const startDrag = (event: React.MouseEvent) => {
        if (event.button !== 0 || !panel.current) return;
        const box = panel.current.getBoundingClientRect();
        const fromX = event.clientX, fromY = event.clientY;
        let dropped: PanelPlace | null = null;
        const move = (moved: MouseEvent) => {
            const x = moved.clientX - fromX, y = moved.clientY - fromY;
            if (!dropped && Math.abs(x) + Math.abs(y) < 3) return;
            dropped = placeFromDrag(box.left + x, box.top + y, box.width, box.height, window.innerWidth, window.innerHeight);
            setPlace(dropped);
        };
        const stop = () => {
            document.removeEventListener("mousemove", move);
            document.removeEventListener("mouseup", release);
            stopDragging.current = null;
        };
        const release = () => {
            stop();
            if (dropped) act("setPanelPlace", dropped.x, dropped.y);
        };
        stopDragging.current?.();
        stopDragging.current = stop;
        document.addEventListener("mousemove", move);
        document.addEventListener("mouseup", release);
    };
    const putBack = () => { setPlace(null); act("setPanelPlace", -1, -1); };
    return { dock, panel, startDrag, putBack };
}

function InterchangePanel() {
    const state = useToolState();
    const place = usePanelPlace(panelPlace(state.settings), state.stage === "Closed");
    if (state.stage === "Closed") return null;
    const collapsed = state.settings.panelCollapsed;
    const links = LINKS.filter(link => link.key !== "discord" || state.discord);
    // The tool lists its summary among the messages too; showing it twice reads as noise.
    const messages = state.messages.filter(message => message !== state.summary && message !== statusLine(state));

    return <div className={styles.dock}>
        <div className={styles.wrap} ref={place.dock}>
            <div className={styles.panel} ref={place.panel} onMouseDown={stopEvent}>
                <div className={styles.header} onMouseDown={place.startDrag} onDoubleClick={place.putBack}>
                    <div className={styles.accentBar} />
                    <img className={styles.headerIcon} src={icon} />
                    <div className={styles.title}>Interchange Architect</div>
                    <div className={styles.headerButtons} onMouseDown={stopEvent} onDoubleClick={stopEvent}>
                        <Button className={styles.close} label={collapsed ? "Expand" : "Collapse"} onSelect={() => act("setPanelCollapsed", !collapsed)}>
                            <img className={classes(styles.closeIcon, !collapsed && styles.chevronOpen)} src={chevronIcon} />
                        </Button>
                        {links.map(link => <Tip key={link.key} label={link.label}><div>
                            <Button className={styles.close} label={link.label} onSelect={() => act("openLink", link.key)}>
                                <img className={styles.closeIcon} src={link.icon} />
                            </Button>
                        </div></Tip>)}
                        <Button className={styles.close} label="Close" onSelect={() => act("close")}>
                            <img className={styles.closeIcon} src={closeIcon} />
                        </Button>
                    </div>
                </div>

                {collapsed ? null : <>
                    <div className={styles.content}>
                        <div className={classes(styles.status, statusTone(state))} aria-live="polite">
                            <div className={styles.statusText}>{statusLine(state)}</div>
                            <div className={styles.hints}>{hintLine(state)}</div>
                        </div>
                        {messages.map((message, index) => <div key={index} className={styles.message}>
                            <div className={styles.messageDot} />
                            <div className={styles.messageText}>{message}</div>
                        </div>)}

                        {state.areaClosed ? <div className={styles.card}>
                            <Stat label="Open road ends" value={state.stage === "Planning" ? "Reading..." : `${state.openEnds}`} />
                            <Stat label="Area" value={hectares(state.areaSquareMetres)} />
                        </div> : null}

                        {state.corners > 0 ? <Tip label="Clear area"><div className={styles.actions}>
                            <Button className={styles.pill} onSelect={() => act("clearArea")}>Clear area</Button>
                        </div></Tip> : null}
                    </div>

                    <div className={styles.footer}>
                        <div className={styles.links}>
                            {links.map((link, index) => <Tip key={link.key} label={link.label}>
                                <div className={classes(styles.linkCell, index + 1 < links.length && styles.linkGap)}>
                                    <Button className={styles.link} onSelect={() => act("openLink", link.key)}>
                                        <img className={styles.linkIcon} src={link.icon} />
                                        <div>{link.label}</div>
                                    </Button>
                                </div>
                            </Tip>)}
                        </div>
                    </div>
                </>}
            </div>
        </div>
    </div>;
}

export function PanelRoot() {
    return <ErrorBoundary name="panel"><InterchangePanel /></ErrorBoundary>;
}
