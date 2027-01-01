// Pan, zoom and drag for the chain diagram. All of this happens in the
// browser: the server is notified only once a node has been moved.

const MIN_SCALE = 0.05;
const MAX_SCALE = 5;
const DRAG_THRESHOLD = 4;
const MARGIN = 16;

const clamp = (n, min, max) => Math.min(max, Math.max(min, n));

export function create(svg, label, owner) {
    const viewport = svg.querySelector(".viewport");
    const abort = new AbortController();
    const pointers = new Map();
    let x = 0, y = 0, scale = 1;
    let drag = null;
    let pinch = null;
    let suppressClick = false;

    function apply() {
        viewport.setAttribute("transform",
            `translate(${x} ${y}) scale(${scale})`);
        label.textContent = `${Math.round(scale * 100)}%`;
    }

    function zoomAt(factor, px, py) {
        const next = clamp(scale * factor, MIN_SCALE, MAX_SCALE);
        x = px - (px - x) * next / scale;
        y = py - (py - y) * next / scale;
        scale = next;
        apply();
    }

    const zoom = factor =>
        zoomAt(factor, svg.clientWidth / 2, svg.clientHeight / 2);

    function toLocal(e) {
        const r = svg.getBoundingClientRect();
        return { x: e.clientX - r.left, y: e.clientY - r.top };
    }

    // get the bounds of elements in diagram coordinates
    function getBounds(elements) {
        const m = viewport.getScreenCTM()?.inverse();
        let b = null;
        for (const el of m ? elements : []) {
            const r = el.getBoundingClientRect();
            if (!r.width && !r.height) continue;
            const p = new DOMPoint(r.left, r.top).matrixTransform(m);
            const q = new DOMPoint(r.right, r.bottom).matrixTransform(m);
            b = b ? {
                l: Math.min(b.l, p.x), t: Math.min(b.t, p.y),
                r: Math.max(b.r, q.x), b: Math.max(b.b, q.y)
            } : { l: p.x, t: p.y, r: q.x, b: q.y };
        }
        return b;
    }

    function fitBounds(b, maxScale) {
        const w = svg.clientWidth, h = svg.clientHeight;
        if (!b || !w || !h) return;
        scale = clamp(Math.min((w - MARGIN * 2) / (b.r - b.l || 1),
            (h - MARGIN * 2) / (b.b - b.t || 1)), MIN_SCALE, maxScale);
        x = w / 2 - (b.l + b.r) / 2 * scale;
        y = h / 2 - (b.t + b.b) / 2 * scale;
        apply();
    }

    const fit = () => fitBounds(
        getBounds(viewport.querySelectorAll(".unit, .line")), 2);

    // fit when this is readable, else start from the top left corner
    function home() {
        fit();
        if (scale >= 0.7) return;
        const b = getBounds(viewport.querySelectorAll(".unit, .line"));
        if (!b) return;
        scale = clamp((svg.clientWidth - MARGIN * 2) / (b.r - b.l), 0.7, 1);
        x = MARGIN - b.l * scale;
        y = MARGIN - b.t * scale;
        apply();
    }

    function focusChanges() {
        const items = [...viewport.querySelectorAll(
            ".unit.is-new, .unit.gone, .edge.is-new .line")];
        const b = getBounds(items);
        if (b) fitBounds({
            l: b.l - 60, t: b.t - 60, r: b.r + 60, b: b.b + 60
        }, 1.5);
    }

    function reveal(key) {
        const unit = viewport.querySelector(
            `.unit[data-key="${CSS.escape(key)}"]`);
        const b = unit && getBounds([unit]);
        if (!b) return;
        const l = b.l * scale + x, r = b.r * scale + x;
        const t = b.t * scale + y, d = b.b * scale + y;
        if (l < 0 || t < 0 || r > svg.clientWidth || d > svg.clientHeight) {
            x += svg.clientWidth / 2 - (l + r) / 2;
            y += svg.clientHeight / 2 - (t + d) / 2;
            apply();
        }
    }

    function getPinch() {
        const [a, b] = [...pointers.values()];
        return {
            d: Math.hypot(a.x - b.x, a.y - b.y) || 1,
            x: (a.x + b.x) / 2, y: (a.y + b.y) / 2
        };
    }

    function resetDraggedUnit() {
        if (drag?.unit && drag.active)
            drag.unit.setAttribute("transform", drag.transform);
    }

    const on = (type, handler, options = {}) => svg.addEventListener(
        type, handler, { ...options, signal: abort.signal });

    on("wheel", e => {
        e.preventDefault();
        const p = toLocal(e);
        // wheel deltas can be in pixels, lines or pages
        const unit = e.deltaMode === 1 ? 33 : e.deltaMode === 2 ? 400 : 1;
        zoomAt(Math.exp(-clamp(e.deltaY * unit, -200, 200) * 0.0018),
            p.x, p.y);
    }, { passive: false });

    on("pointerdown", e => {
        if (e.button !== 0) return;
        suppressClick = false;
        const p = toLocal(e);
        pointers.set(e.pointerId, p);
        if (pointers.size === 2) {
            resetDraggedUnit();
            drag = null;
            suppressClick = true;
            pinch = getPinch();
        } else if (pointers.size === 1) {
            const unit = e.target.closest(".unit");
            drag = {
                start: p, x, y, unit, active: false,
                transform: unit?.getAttribute("transform")
            };
        }
    });

    on("pointermove", e => {
        if (!pointers.has(e.pointerId)) return;
        const p = toLocal(e);
        pointers.set(e.pointerId, p);

        if (pinch && pointers.size === 2) {
            const next = getPinch();
            x += next.x - pinch.x;
            y += next.y - pinch.y;
            zoomAt(next.d / pinch.d, next.x, next.y);
            pinch = next;
            return;
        }
        if (!drag) return;

        const dx = p.x - drag.start.x, dy = p.y - drag.start.y;
        if (!drag.active) {
            if (Math.hypot(dx, dy) < DRAG_THRESHOLD) return;
            // capturing before would redirect clicks to the svg element
            drag.active = true;
            suppressClick = true;
            svg.setPointerCapture(e.pointerId);
            svg.classList.add("dragging");
        }
        if (drag.unit) {
            drag.unit.setAttribute("transform", `translate(${dx / scale} ` +
                `${dy / scale}) ${drag.transform}`);
        } else {
            x = drag.x + dx;
            y = drag.y + dy;
            apply();
        }
    });

    async function end(e) {
        if (!pointers.delete(e.pointerId)) return;
        svg.classList.remove("dragging");
        pinch = null;
        const d = drag;
        drag = null;
        if (!d?.active || !d.unit) return;
        if (e.type === "pointercancel") {
            d.unit.setAttribute("transform", d.transform);
            return;
        }
        const p = toLocal(e);
        await owner.invokeMethodAsync("OnUnitMoved", d.unit.dataset.key,
            (p.x - d.start.x) / scale, (p.y - d.start.y) / scale);
    }
    on("pointerup", end);
    on("pointercancel", end);
    // a pointer not captured yet might be released elsewhere
    on("pointerleave", e => {
        if (!svg.hasPointerCapture(e.pointerId)) {
            pointers.delete(e.pointerId);
            drag = pinch = null;
        }
    });

    on("click", e => {
        if (suppressClick) {
            e.stopPropagation();
            suppressClick = false;
        }
    }, { capture: true });

    // highlight the connections of the hovered unit
    function hover(unit) {
        for (const el of viewport.querySelectorAll("[data-hover]"))
            el.removeAttribute("data-hover");
        if (!unit) return;
        const key = CSS.escape(unit.dataset.key);
        for (const el of viewport.querySelectorAll(
            `.edge[data-s="${key}"], .edge[data-t="${key}"]`)) {
            el.setAttribute("data-hover", "");
        }
    }
    on("pointerover", e => {
        if (!drag?.active) hover(e.target.closest(".unit"));
    });
    on("pointerout", e => {
        if (!svg.contains(e.relatedTarget)) hover(null);
    });

    on("keydown", e => {
        if (e.ctrlKey || e.metaKey || e.altKey) return;
        const step = 60;
        switch (e.key) {
            case "+": case "=": zoom(1.25); break;
            case "-": zoom(0.8); break;
            case "0": fit(); break;
            case "c": focusChanges(); break;
            case "ArrowLeft": x += step; apply(); break;
            case "ArrowRight": x -= step; apply(); break;
            case "ArrowUp": y += step; apply(); break;
            case "ArrowDown": y -= step; apply(); break;
            default: return;
        }
        e.preventDefault();
    });

    apply();
    return {
        zoom, fit, home, focusChanges, reveal,
        dispose: () => abort.abort()
    };
}
