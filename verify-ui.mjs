import assert from "node:assert/strict";
import { readFileSync } from "node:fs";

const data = {}, events = [], listeners = new Map();
let panel, confirming = false, cleanup;
globalThis.window = {
    React: {
        createElement: (type, props, ...children) => ({ type, props, children }),
        useState: () => [confirming, update => { confirming = update; }],
        useEffect: callback => { if (!cleanup) cleanup = callback(); }
    },
    "cs2/api": {
        bindValue: (group, key, fallback) => ({ name: group + "." + key, fallback }),
        useValue: binding => data[binding.name] ?? binding.fallback,
        trigger: (...args) => events.push(args)
    },
    "cs2/ui": { Tooltip: "tooltip", FloatingButton: "floating" },
    addEventListener: (name, listener) => listeners.set(name, listener),
    removeEventListener: (name, listener) => {
        assert.equal(listeners.get(name), listener);
        listeners.delete(name);
    }
};
const { default: register, hasCSS } = await import("./JunctionFlow.mjs");
register({ append: (slot, component) => { assert.equal(slot, "GameTopLeft"); panel = component; } });
assert.ok(hasCSS);
function flatten(value) {
    if (Array.isArray(value)) return value.flatMap(flatten);
    if (!value || typeof value !== "object") return [value];
    if (typeof value.type === "function") return flatten(value.type(value.props));
    return [value, ...flatten(value.children)];
}
const ui = () => flatten(panel());
const find = type => ui().find(node => node?.type === type);
const text = () => ui().filter(v => typeof v === "string").join(" ");
const press = label => {
    const button = ui().find(v => v?.type === "button" && v.children[0] === label);
    assert.ok(button, "Missing button " + label);
    button.props.onClick();
};
const expected = (...args) => assert.deepEqual(events.shift(), ["JunctionFlow", ...args]);
assert.equal(find("section"), undefined);
assert.equal(find("floating").props.src, "coui://ui-mods/JunctionFlowTrafficLights.svg");
assert.match((await import("node:fs")).readFileSync(new URL("./JunctionFlowTrafficLights.svg", import.meta.url), "utf8"), /viewBox="0 0 32 32"/);
find("floating").props.onSelect();
expected("open", true);
let closed = false;
window.__cs2TransitAndProductionToolbarV1 = () => { closed = true; };
const state = data["JunctionFlow.selection"] =
    { open: true, id: -1, version: 0, count: 0, enabled: true, applied: false, missed: false };
data["app.activeLocale"] = "ko-KR";
assert.match(text(), /신호 교차로의 중심/);
assert.ok(closed);
assert.match(text(), /꼬리물기/);
assert.doesNotMatch(text(), /수동 해제 시/);
state.missed = true;
assert.match(text(), /선택할 수 없는/);
assert.doesNotMatch(text(), /이 교차로에서 검사 해제/);
Object.assign(state, { id: 243, version: 12, missed: false });
assert.match(text(), /자동 보정/);
assert.match(text(), /해당 방향에만 게임 기본 검사를 적용하고, 공간이 생기면 다시 건너뜁니다/);
press("이 교차로에서 검사 해제");
expected("set", 243, 12, true);
Object.assign(state, { count: 3, applied: true });
assert.match(text(), /수동 해제 설정/);
assert.doesNotMatch(text(), /출구 검사 해제 중/);
assert.match(text(), /꼬리물기로 다른 방향의 통행이 막힐 수 있습니다/);
press("이 교차로 원상복귀");
expected("set", 243, 12, false);
state.enabled = false;
assert.match(text(), /꺼져 있습니다/);
assert.match(text(), /해제 설정 저장됨/);
assert.doesNotMatch(text(), /수동 해제 시/);
press("이 교차로 원상복귀");
expected("set", 243, 12, false);
state.applied = false;
assert.doesNotMatch(text(), /이 교차로에서 검사 해제/);
Object.assign(state, { enabled: true, failed: true });
assert.match(text(), /처리를 중단/);
assert.doesNotMatch(text(), /이 교차로에서 검사 해제/);
state.failed = false;
press("전체 원상복귀");
assert.equal(events.length, 0);
press("취소");
assert.equal(events.length, 0);
press("전체 원상복귀");
press("3곳 모두 복귀");
expected("clear", 3);
for (const locale of ["en-US", "fr-FR", undefined]) {
    data["app.activeLocale"] = locale;
    assert.match(text(), /obstruct cross traffic/);
    assert.match(text(), /checks that direction again\. Skipping resumes when space opens up/);
    press("Skip exit check here");
    expected("set", 243, 12, true);
    state.applied = true;
    assert.match(text(), /Manual override/);
    assert.doesNotMatch(text(), /Exit check off/);
    press("Restore automatic checks");
    expected("set", 243, 12, false);
    state.applied = false;
}
data["selectedInfo.selectedEntity"] = { index: 37 };
assert.match(find("section").props.className, /jf-info/);
data["selectedInfo.lineVisualizerSection"] = {};
assert.match(find("section").props.className, /jf-route/);
data["selectedInfo.householdSidebarSection"] = {};
assert.match(find("section").props.className, /jf-home/);
listeners.get("keydown")({ key: "Escape", preventDefault() {}, stopPropagation() {} });
expected("open", false);
find("floating").props.onSelect();
expected("open", false);
const other = () => {};
window.__cs2TransitAndProductionToolbarV1 = other;
cleanup();
assert.equal(window.__cs2TransitAndProductionToolbarV1, other);
assert.equal(listeners.size, 0);
assert.equal(events.length, 0);
const css = readFileSync(new URL("./JunctionFlow.css", import.meta.url), "utf8");
assert.match(css, /max-width:\s*92vw/);
assert.match(css, /overflow-y:\s*auto/);
console.log("Junction Flow UI passed locale, selection, guard, reset, toolbar and cancellation tests.");
