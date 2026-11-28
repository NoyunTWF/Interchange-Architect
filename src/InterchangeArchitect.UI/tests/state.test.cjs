// Interchange Architect. Original work by TevBenji, 2026-11 (from Footbridge Builder). GPL-3.0.
const assert = require("node:assert/strict");
const { test } = require("node:test");
const fs = require("node:fs");
const path = require("node:path");

async function stateModule() {
    const source = fs.readFileSync(path.join(__dirname, "../src/lib/state.ts"), "utf8");
    const { transpileModule, ModuleKind } = require("typescript");
    const { outputText } = transpileModule(source, { compilerOptions: { module: ModuleKind.ESNext } });
    return import(`data:text/javascript;base64,${Buffer.from(outputText).toString("base64")}`);
}

const CLOSED = {
    stage: "Closed", corners: 0, areaClosed: false, areaSquareMetres: 0, openEnds: 0, summary: "", messages: [], discord: false,
    settings: { panelX: -1, panelY: -1, panelCollapsed: false },
};

test("missing, broken or non-object state reads as a closed tool with the defaults", async () => {
    const { readState } = await stateModule();
    for (const value of [null, undefined, "", "{", "null", "[]", 12, true]) assert.deepEqual(readState(value), CLOSED);
});

test("an unknown stage reads as closed, and a known one from a JSON string is kept", async () => {
    const { readState } = await stateModule();
    assert.equal(readState({ stage: "Hovering" }).stage, "Closed");
    assert.equal(readState({ stage: 3 }).stage, "Closed");
    assert.equal(readState('{"stage":"Planning"}').stage, "Planning");
});

test("fields of the wrong type fall back, and numbers are clamped and whole where they count", async () => {
    const { readState } = await stateModule();
    const state = readState({
        stage: "Drawing", corners: 3.6, areaClosed: "yes", areaSquareMetres: -5, openEnds: 1e9, summary: 5,
        messages: ["a", 1, null, "b"], discord: 1, settings: { panelX: 4, panelY: -9, panelCollapsed: "no" },
    });
    assert.equal(state.corners, 4);
    assert.equal(state.areaClosed, false);
    assert.equal(state.areaSquareMetres, 0);
    assert.equal(state.openEnds, 10000);
    assert.equal(state.summary, "");
    assert.deepEqual(state.messages, ["a", "b"]);
    assert.equal(state.discord, false);
    assert.deepEqual(state.settings, { panelX: 1, panelY: -1, panelCollapsed: false });
});

test("the status line follows the drawing, then the tool's own summary", async () => {
    const { readState, statusLine } = await stateModule();
    assert.equal(statusLine(readState({ stage: "Drawing" })), "Draw the area");
    assert.equal(statusLine(readState({ stage: "Drawing", corners: 2 })), "Click the first corner to close the area");
    assert.equal(statusLine(readState({ stage: "Drawing", corners: 4, areaClosed: true, summary: "4 open road ends, 5 ways through." })),
        "4 open road ends, 5 ways through.");
    assert.equal(statusLine(readState({ stage: "Planning", corners: 4, areaClosed: true })), "Reading the area...");
    assert.equal(statusLine(readState({ stage: "Closed" })), "");
});

test("a moved panel stays fully on screen, and a saved place survives a new resolution", async () => {
    const { placeFromDrag, placeOnScreen, panelPlace } = await stateModule();
    assert.equal(panelPlace({ panelX: -1, panelY: 0.5, panelCollapsed: false }), null);
    assert.deepEqual(placeFromDrag(-50, 900, 360, 400, 1920, 1080), { x: 0, y: 680 / 1080 });
    assert.deepEqual(placeOnScreen({ x: 0.9, y: 0.1 }, 360, 400, 1280, 720), { left: 920, top: 72 });
});
