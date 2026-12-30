/*!
 * Cities: Skylines II UI Module
 *
 * Id: JunctionFlow
 * Author: JunctionFlow
 * Version: 1.2.1
 * Dependencies:
 */
const { createElement: h, useState, useEffect } = window.React;
const { bindValue, trigger, useValue } = window["cs2/api"];
const { FloatingButton, Tooltip } = window["cs2/ui"];
const group = "JunctionFlow";
const icon = "coui://ui-mods/JunctionFlowTrafficLights.svg";
const selection = bindValue(group, "selection", null);
const language = bindValue("app", "activeLocale", "en-US");
const entity = bindValue("selectedInfo", "selectedEntity", null);
const route = bindValue("selectedInfo", "lineVisualizerSection", null);
const household = bindValue("selectedInfo", "householdSidebarSection", null);
const close = () => trigger(group, "open", false);

const ko = {
    title: "교차로 출구 검사", close: "닫기", pick: "지도에서 신호 교차로의 중심을 클릭하세요.",
    miss: "선택할 수 없는 곳입니다. 신호 교차로를 다시 클릭하세요.",
    node: "교차로 #", normal: "자동 보정", applied: "수동 해제 설정", saved: "해제 설정 저장됨",
    apply: "이 교차로에서 검사 해제", restore: "이 교차로 원상복귀",
    off: "Junction Flow가 꺼져 있습니다. 설정에서 켜면 저장된 선택이 적용됩니다.",
    failed: "차량 정보를 확인할 수 없어 처리를 중단했습니다.",
    rule: "수동 해제 시 녹색 신호에서 출구 검사를 건너뜁니다. 출구가 막혀 진입할 공간이 없으면 해당 방향에만 게임 기본 검사를 적용하고, 공간이 생기면 다시 건너뜁니다.",
    warning: "꼬리물기로 다른 방향의 통행이 막힐 수 있습니다.",
    count: n => "이 도시에서 선택한 곳 " + n + "개",
    clear: "전체 원상복귀", confirm: n => n + "곳 모두 복귀", cancel: "취소", done: "우클릭 또는 Esc로 닫기"
};
const en = {
    title: "Junction exit checks", close: "Close", pick: "Click the center of a signalized junction on the map.",
    miss: "No eligible junction here. Click a junction with traffic lights.",
    node: "Junction #", normal: "Automatic", applied: "Manual override", saved: "Override saved",
    apply: "Skip exit check here", restore: "Restore automatic checks",
    off: "Junction Flow is off. Turn it on in settings to use your saved selections.",
    failed: "Vehicle checks stopped because navigation data is unavailable.",
    rule: "Manual mode skips exit checks on green. If a blocked exit leaves no room, the game checks that direction again. Skipping resumes when space opens up.",
    warning: "Vehicles can still obstruct cross traffic.",
    count: n => "Selected in this city · " + n,
    clear: "Restore all", confirm: n => "Restore all " + n, cancel: "Cancel", done: "Right-click or press Esc to close"
};

function Panel({ state, t }) {
    const current = useValue(entity);
    const line = useValue(route);
    const home = useValue(household);
    const shift = !current || !current.index ? "" : home != null ? " jf-home" :
        line != null ? " jf-route" : " jf-info";
    const [confirm, setConfirm] = useState(false);
    const allowed = state.enabled && !state.failed;
    const picked = state.id >= 0;
    const message = state.failed ? t.failed : !state.enabled ? t.off : "";
    const reset = () => { setConfirm(false); trigger(group, "clear", state.count); };
    return h("section", { className: "jf-panel" + shift, "aria-label": t.title },
        h("div", { className: "jf-row jf-head" },
            h("strong", null, t.title),
            h("button", { type: "button", className: "jf-close", onClick: close, "aria-label": t.close }, "×")),
        message && h("div", { className: "jf-note" }, message),
        picked ? h("div", { className: "jf-picked" },
            h("div", { className: "jf-row" },
                h("span", null, t.node + state.id),
                h("strong", { className: state.applied && allowed ? "jf-applied" : "jf-normal" },
                    state.applied ? allowed ? t.applied : t.saved : t.normal)),
            (allowed || state.applied) && h("button", {
                type: "button", className: "jf-button jf-primary",
                onClick: () => trigger(group, "set", state.id, state.version, !state.applied)
            }, state.applied ? t.restore : t.apply))
            : h("div", { className: "jf-guide" }, state.missed ? t.miss : t.pick),
        allowed && picked && h("div", { className: "jf-guide" }, t.rule),
        allowed && h("div", { className: "jf-note" }, t.warning),
        h("div", { className: "jf-row jf-summary" },
            h("span", null, t.count(state.count)),
            state.count > 0 && !confirm && h("button", {
                type: "button", className: "jf-button", onClick: () => setConfirm(true)
            }, t.clear)),
        confirm && state.count > 0 && h("div", { className: "jf-row jf-confirm" },
            h("button", { type: "button", className: "jf-button", onClick: () => setConfirm(false) }, t.cancel),
            h("button", { type: "button", className: "jf-button jf-confirm-all", onClick: reset }, t.confirm(state.count))),
        h("div", { className: "jf-hint" }, t.done));
}

function JunctionMenu() {
    const state = useValue(selection);
    const open = !!state?.open;
    const t = /^ko(?:[-_]|$)/i.test(useValue(language)) ? ko : en;
    // Share the corner with Auto Headway, Rail Inspector and Dynamic Production.
    useEffect(() => {
        if (!open) return;
        const previous = window.__cs2TransitAndProductionToolbarV1;
        window.__cs2TransitAndProductionToolbarV1 = close;
        if (typeof previous === "function" && previous !== close) previous();
        const key = event => {
            if (event.key !== "Escape") return;
            event.preventDefault();
            event.stopPropagation();
            close();
        };
        window.addEventListener("keydown", key, true);
        return () => {
            window.removeEventListener("keydown", key, true);
            if (window.__cs2TransitAndProductionToolbarV1 === close)
                delete window.__cs2TransitAndProductionToolbarV1;
        };
    }, [open]);
    return h("div", { className: "jf-anchor" },
        h(Tooltip, { tooltip: t.title, direction: "down" },
            h(FloatingButton, { src: icon, selected: open, "aria-label": t.title, "aria-expanded": open,
                onSelect: () => trigger(group, "open", !open) })),
        open && h(Panel, { key: [state.id, state.version, state.count].join("/"), state, t }));
}

export default function register(registry) {
    registry.append("GameTopLeft", JunctionMenu);
}

export const hasCSS = true;
