/**
 * Kanji Learning & Writing Module - ES Module Interop
 * Provides high-DPI Pointer Events handwriting canvas, KanjiVG stroke animation,
 * Japanese TTS (ja-JP), subtle Web Audio feedback, JSON download, and settings persistence.
 */

const padInstances = new WeakMap();
const guidedInstances = new WeakMap();
const animTimers = new WeakMap();
const swipeInstances = new WeakMap();
const SETTINGS_KEY = 'learnnn_kanji_settings_v1';

/**
 * Initializes an interactive high-DPI handwriting canvas with normalized stroke storage and Undo support.
 * @param {HTMLCanvasElement} canvas
 * @param {{ color?: string, lineWidth?: number, dotNetRef?: any }} options
 */
export function initPad(canvas, options = {}) {
    if (!canvas) return;
    destroyPad(canvas);

    const ctx = canvas.getContext('2d');
    if (!ctx) return;

    const state = {
        canvas,
        ctx,
        strokes: [], // Array of { color, widthRatio, points: [{x, y}] } in normalized [0..1] space
        activeStroke: null,
        drawing: false,
        color: options.color || '#F8FAFC',
        lineWidth: options.lineWidth || 9,
        dotNetRef: options.dotNetRef || null,
        resizeObserver: null
    };

    const getNormalizedPoint = (evt) => {
        const rect = canvas.getBoundingClientRect();
        const w = rect.width || 1;
        const h = rect.height || 1;
        return {
            x: (evt.clientX - rect.left) / w,
            y: (evt.clientY - rect.top) / h
        };
    };

    const resizeCanvas = () => {
        const rect = canvas.getBoundingClientRect();
        if (rect.width <= 0 || rect.height <= 0) return;

        const dpr = Math.min(window.devicePixelRatio || 1, 3);
        const targetW = Math.round(rect.width * dpr);
        const targetH = Math.round(rect.height * dpr);

        if (canvas.width !== targetW || canvas.height !== targetH) {
            canvas.width = targetW;
            canvas.height = targetH;
        }

        ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
        redrawAll(state);
    };

    const onPointerDown = (evt) => {
        if (evt.button !== undefined && evt.button !== 0 && evt.pointerType === 'mouse') return;
        evt.preventDefault();

        if (canvas.setPointerCapture) {
            try { canvas.setPointerCapture(evt.pointerId); } catch { /* ignore */ }
        }

        const rect = canvas.getBoundingClientRect();
        const baseDim = Math.max(rect.width, 1);
        const pt = getNormalizedPoint(evt);

        state.drawing = true;
        state.activeStroke = {
            color: state.color,
            widthRatio: state.lineWidth / baseDim,
            points: [pt]
        };
        state.strokes.push(state.activeStroke);
        redrawAll(state);
    };

    const onPointerMove = (evt) => {
        if (!state.drawing || !state.activeStroke) return;
        evt.preventDefault();

        const pt = getNormalizedPoint(evt);
        const pts = state.activeStroke.points;
        const last = pts[pts.length - 1];
        const dx = pt.x - last.x;
        const dy = pt.y - last.y;

        // Ignore micro-jitter points to keep curves smooth
        if (dx * dx + dy * dy < 0.000004) return;

        pts.push(pt);
        redrawAll(state);
    };

    const finishStroke = (evt) => {
        if (!state.drawing) return;
        if (evt && canvas.releasePointerCapture) {
            try { canvas.releasePointerCapture(evt.pointerId); } catch { /* ignore */ }
        }
        state.drawing = false;
        state.activeStroke = null;
        notifyStrokeCount(state);
    };

    canvas.addEventListener('pointerdown', onPointerDown, { passive: false });
    canvas.addEventListener('pointermove', onPointerMove, { passive: false });
    canvas.addEventListener('pointerup', finishStroke);
    canvas.addEventListener('pointercancel', finishStroke);

    if (typeof ResizeObserver !== 'undefined') {
        state.resizeObserver = new ResizeObserver(() => resizeCanvas());
        state.resizeObserver.observe(canvas);
    }

    state.handlers = { onPointerDown, onPointerMove, finishStroke };
    padInstances.set(canvas, state);
    resizeCanvas();
}

function redrawAll(state) {
    const { canvas, ctx, strokes } = state;
    const rect = canvas.getBoundingClientRect();
    const w = rect.width;
    const h = rect.height;
    if (w <= 0 || h <= 0) return;

    ctx.clearRect(0, 0, w, h);
    ctx.lineCap = 'round';
    ctx.lineJoin = 'round';

    for (const stroke of strokes) {
        const pts = stroke.points;
        if (!pts || pts.length === 0) continue;

        const strokePx = Math.max(2, stroke.widthRatio * w);
        ctx.strokeStyle = stroke.color;
        ctx.fillStyle = stroke.color;
        ctx.lineWidth = strokePx;

        if (pts.length === 1) {
            ctx.beginPath();
            ctx.arc(pts[0].x * w, pts[0].y * h, strokePx * 0.5, 0, Math.PI * 2);
            ctx.fill();
            continue;
        }

        ctx.beginPath();
        ctx.moveTo(pts[0].x * w, pts[0].y * h);

        for (let i = 1; i < pts.length - 1; i++) {
            const curX = pts[i].x * w;
            const curY = pts[i].y * h;
            const nextX = pts[i + 1].x * w;
            const nextY = pts[i + 1].y * h;
            const midX = (curX + nextX) / 2;
            const midY = (curY + nextY) / 2;
            ctx.quadraticCurveTo(curX, curY, midX, midY);
        }

        const last = pts[pts.length - 1];
        ctx.lineTo(last.x * w, last.y * h);
        ctx.stroke();
    }
}

function notifyStrokeCount(state) {
    if (state.dotNetRef) {
        state.dotNetRef.invokeMethodAsync('OnStrokeCountChanged', state.strokes.length).catch(() => {});
    }
}

/**
 * Updates ink color and stroke thickness for subsequent strokes.
 */
export function setPadStyle(canvas, color, lineWidth) {
    const state = padInstances.get(canvas);
    if (!state) return;
    if (color) state.color = color;
    if (typeof lineWidth === 'number' && lineWidth > 0) state.lineWidth = lineWidth;
}

/**
 * Removes the most recent stroke from the canvas.
 */
export function undoPad(canvas) {
    const state = padInstances.get(canvas);
    if (!state) return 0;
    state.strokes.pop();
    redrawAll(state);
    notifyStrokeCount(state);
    return state.strokes.length;
}

/**
 * Clears all drawn strokes from the canvas.
 */
export function clearPad(canvas) {
    const state = padInstances.get(canvas);
    if (!state) return 0;
    state.strokes = [];
    state.activeStroke = null;
    state.drawing = false;
    redrawAll(state);
    notifyStrokeCount(state);
    return 0;
}

/**
 * Detaches all listeners and observers from the canvas instance.
 */
export function destroyPad(canvas) {
    const state = padInstances.get(canvas);
    if (!state) return;

    const { onPointerDown, onPointerMove, finishStroke } = state.handlers || {};
    if (onPointerDown) canvas.removeEventListener('pointerdown', onPointerDown);
    if (onPointerMove) canvas.removeEventListener('pointermove', onPointerMove);
    if (finishStroke) {
        canvas.removeEventListener('pointerup', finishStroke);
        canvas.removeEventListener('pointercancel', finishStroke);
    }

    if (state.resizeObserver) {
        state.resizeObserver.disconnect();
    }
    padInstances.delete(canvas);
}

/**
 * Plays a sequential stroke-order animation across KanjiVG SVG path elements.
 * @param {SVGElement} svgEl
 * @param {number} stepMs
 * @param {any} dotNetRef
 */
export function playStrokeAnimation(svgEl, stepMs = 520, dotNetRef = null) {
    if (!svgEl) return;
    stopStrokeAnimation(svgEl);

    const paths = Array.from(svgEl.querySelectorAll('path.kvg-anim-path'));
    if (paths.length === 0) return;

    // Reset all animated paths to hidden
    paths.forEach((p) => {
        const len = p.getTotalLength ? p.getTotalLength() : 200;
        p.style.transition = 'none';
        p.style.strokeDasharray = `${len}`;
        p.style.strokeDashoffset = `${len}`;
        p.style.opacity = '0';
    });

    const timers = [];
    let current = 0;

    const drawNext = () => {
        if (current >= paths.length) {
            const endTimer = setTimeout(() => {
                if (dotNetRef) {
                    dotNetRef.invokeMethodAsync('OnStrokeAnimationEnded').catch(() => {});
                }
            }, 450);
            timers.push(endTimer);
            return;
        }

        const path = paths[current];
        const len = path.getTotalLength ? path.getTotalLength() : 200;
        const duration = Math.max(240, Math.min(stepMs, 750));

        // Force reflow before starting dashoffset transition
        path.getBoundingClientRect();
        path.style.opacity = '1';
        path.style.transition = `stroke-dashoffset ${duration}ms cubic-bezier(0.4, 0, 0.2, 1)`;
        path.style.strokeDashoffset = '0';

        const strokeNumber = current + 1;
        if (dotNetRef) {
            dotNetRef.invokeMethodAsync('OnStrokeAnimationStep', strokeNumber).catch(() => {});
        }

        current++;
        const nextTimer = setTimeout(drawNext, duration + 130);
        timers.push(nextTimer);
    };

    animTimers.set(svgEl, timers);
    const startTimer = setTimeout(drawNext, 40);
    timers.push(startTimer);
}

/**
 * Stops any ongoing stroke-order animation and clears animated overlay paths.
 */
export function stopStrokeAnimation(svgEl) {
    if (!svgEl) return;
    const timers = animTimers.get(svgEl);
    if (timers) {
        timers.forEach((t) => clearTimeout(t));
        animTimers.delete(svgEl);
    }
    const paths = svgEl.querySelectorAll('path.kvg-anim-path');
    paths.forEach((p) => {
        const len = p.getTotalLength ? p.getTotalLength() : 200;
        p.style.transition = 'none';
        p.style.strokeDasharray = `${len}`;
        p.style.strokeDashoffset = `${len}`;
        p.style.opacity = '0';
    });
}

/**
 * Pronounces Japanese Kanji or vocabulary using Web Speech API (ja-JP).
 */
export function speakJapanese(text, rate = 0.88) {
    if (!text || typeof window === 'undefined' || !('speechSynthesis' in window)) return;
    try {
        window.speechSynthesis.cancel();
        // Clean slash-separated alternatives by reading the first natural reading
        const cleanText = String(text).split('/')[0].trim();
        const utterance = new SpeechSynthesisUtterance(cleanText);
        utterance.lang = 'ja-JP';
        utterance.rate = rate;
        utterance.pitch = 1.0;

        const voices = window.speechSynthesis.getVoices ? window.speechSynthesis.getVoices() : [];
        const jaVoice = voices.find((v) => v.lang && v.lang.toLowerCase().startsWith('ja'));
        if (jaVoice) {
            utterance.voice = jaVoice;
        }
        window.speechSynthesis.speak(utterance);
    } catch {
        // Ignore TTS failures in headless or locked browsers
    }
}

/**
 * Plays a gentle synthesized tone for tactile UI feedback.
 * @param {'tap'|'success'|'error'|'complete'|'write'} type
 */
export function playFeedbackTone(type) {
    try {
        const AudioCtx = window.AudioContext || window.webkitAudioContext;
        if (!AudioCtx) return;

        const ctx = new AudioCtx();
        const osc = ctx.createOscillator();
        const gain = ctx.createGain();
        osc.connect(gain);
        gain.connect(ctx.destination);

        const now = ctx.currentTime;
        if (type === 'success') {
            osc.type = 'sine';
            osc.frequency.setValueAtTime(587.33, now); // D5
            osc.frequency.setValueAtTime(880.0, now + 0.08); // A5
            gain.gain.setValueAtTime(0.11, now);
            gain.gain.exponentialRampToValueAtTime(0.001, now + 0.25);
            osc.start(now);
            osc.stop(now + 0.25);
        } else if (type === 'error') {
            osc.type = 'triangle';
            osc.frequency.setValueAtTime(240, now);
            osc.frequency.setValueAtTime(185, now + 0.09);
            gain.gain.setValueAtTime(0.12, now);
            gain.gain.exponentialRampToValueAtTime(0.001, now + 0.24);
            osc.start(now);
            osc.stop(now + 0.24);
        } else if (type === 'write') {
            osc.type = 'sine';
            osc.frequency.setValueAtTime(523.25, now);
            osc.frequency.setValueAtTime(659.25, now + 0.07);
            osc.frequency.setValueAtTime(783.99, now + 0.14);
            gain.gain.setValueAtTime(0.1, now);
            gain.gain.exponentialRampToValueAtTime(0.001, now + 0.34);
            osc.start(now);
            osc.stop(now + 0.34);
        } else if (type === 'complete') {
            osc.type = 'sine';
            osc.frequency.setValueAtTime(523.25, now);
            osc.frequency.setValueAtTime(659.25, now + 0.1);
            osc.frequency.setValueAtTime(783.99, now + 0.2);
            osc.frequency.setValueAtTime(1046.5, now + 0.32);
            gain.gain.setValueAtTime(0.12, now);
            gain.gain.exponentialRampToValueAtTime(0.001, now + 0.55);
            osc.start(now);
            osc.stop(now + 0.55);
        } else {
            osc.type = 'sine';
            osc.frequency.setValueAtTime(480, now);
            gain.gain.setValueAtTime(0.06, now);
            gain.gain.exponentialRampToValueAtTime(0.001, now + 0.08);
            osc.start(now);
            osc.stop(now + 0.08);
        }

        setTimeout(() => {
            try { ctx.close(); } catch { /* ignore */ }
        }, 700);
    } catch {
        // Ignore locked AudioContext errors
    }
}

/**
 * Loads serialized Kanji settings JSON from localStorage.
 */
export function loadSettings() {
    try {
        return localStorage.getItem(SETTINGS_KEY) || '';
    } catch {
        return '';
    }
}

/**
 * Persists serialized Kanji settings JSON to localStorage.
 */
export function saveSettings(json) {
    try {
        localStorage.setItem(SETTINGS_KEY, json);
    } catch {
        // Ignore quota / privacy mode errors
    }
}

/**
 * Applies the selected light or dark theme attribute to the document root for Kanji pages.
 */
export function applyTheme(isLight) {
    try {
        document.documentElement.setAttribute('data-kanji-theme', isLight ? 'light' : 'dark');
    } catch {
        // Ignore DOM errors
    }
}

/**
 * Triggers a client-side file download for UTF-8 JSON export content.
 */
export function downloadTextFile(fileName, content, mimeType = 'application/json;charset=utf-8') {
    const blob = new Blob([content], { type: mimeType });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = fileName;
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    setTimeout(() => URL.revokeObjectURL(url), 1000);
}

/**
 * Updates the ?tab= query parameter in-place without triggering navigation so refresh/history stays in sync.
 * @param {'write'|'vocab'} tab
 */
export function syncPracticeTabInUrl(tab) {
    try {
        const url = new URL(window.location.href);
        url.searchParams.set('tab', tab);
        window.history.replaceState(window.history.state, '', url.toString());
    } catch {
        // Ignore history API restrictions
    }
}

/**
 * Attaches horizontal touch swipe navigation (left = next Kanji, right = previous Kanji)
 * while ignoring touches originating inside the handwriting canvas, modals, or form inputs.
 * @param {HTMLElement} rootEl
 * @param {any} dotNetRef
 */
export function initSwipeNavigation(rootEl, dotNetRef) {
    if (!rootEl || !dotNetRef) return;
    destroySwipeNavigation(rootEl);

    const IGNORE_SELECTOR = '.kj-canvas-stage, canvas, .kj-modal-backdrop, input, textarea, select';

    let startX = 0;
    let startY = 0;
    let startTime = 0;
    let lastTriggerAt = 0;
    let tracking = false;

    const onTouchStart = (evt) => {
        if (!evt.touches || evt.touches.length !== 1) {
            tracking = false;
            return;
        }
        const target = evt.target;
        if (target && typeof target.closest === 'function' && target.closest(IGNORE_SELECTOR)) {
            tracking = false;
            return;
        }

        const touch = evt.touches[0];
        startX = touch.clientX;
        startY = touch.clientY;
        startTime = Date.now();
        tracking = true;
    };

    const onTouchCancel = () => {
        tracking = false;
    };

    const onTouchEnd = (evt) => {
        if (!tracking || !evt.changedTouches || evt.changedTouches.length === 0) return;
        tracking = false;

        const touch = evt.changedTouches[0];
        const dx = touch.clientX - startX;
        const dy = touch.clientY - startY;
        const elapsed = Date.now() - startTime;

        // Require clear horizontal swipe intent so normal vertical scrolling never triggers navigation
        const now = Date.now();
        if (Math.abs(dx) >= 55 && Math.abs(dx) > Math.abs(dy) * 1.35 && elapsed <= 750 && (now - lastTriggerAt) > 350) {
            lastTriggerAt = now;
            if (dx < 0) {
                dotNetRef.invokeMethodAsync('OnSwipeNext').catch(() => {});
            } else {
                dotNetRef.invokeMethodAsync('OnSwipePrev').catch(() => {});
            }
        }
    };

    rootEl.addEventListener('touchstart', onTouchStart, { passive: true });
    rootEl.addEventListener('touchcancel', onTouchCancel, { passive: true });
    rootEl.addEventListener('touchend', onTouchEnd, { passive: true });

    swipeInstances.set(rootEl, { onTouchStart, onTouchCancel, onTouchEnd });
}

/**
 * Detaches swipe navigation listeners from the target container.
 * @param {HTMLElement} rootEl
 */
export function destroySwipeNavigation(rootEl) {
    if (!rootEl) return;
    const handlers = swipeInstances.get(rootEl);
    if (!handlers) return;

    rootEl.removeEventListener('touchstart', handlers.onTouchStart);
    rootEl.removeEventListener('touchcancel', handlers.onTouchCancel);
    rootEl.removeEventListener('touchend', handlers.onTouchEnd);
    swipeInstances.delete(rootEl);
}

/* ==========================================================================
   Guided Stroke-by-Stroke Tracing Engine (Green Start Dot -> Red End Dot)
   ========================================================================== */

const SVG_NS = 'http://www.w3.org/2000/svg';

/**
 * Samples N evenly spaced points along an SVG path normalized into [0..1] viewBox space.
 */
function sampleSvgPath(pathData, viewBoxSize = 109, samples = 24) {
    const tempSvg = document.createElementNS(SVG_NS, 'svg');
    tempSvg.setAttribute('viewBox', `0 0 ${viewBoxSize} ${viewBoxSize}`);
    tempSvg.style.position = 'absolute';
    tempSvg.style.width = '0';
    tempSvg.style.height = '0';
    tempSvg.style.visibility = 'hidden';

    const pathEl = document.createElementNS(SVG_NS, 'path');
    pathEl.setAttribute('d', pathData);
    tempSvg.appendChild(pathEl);
    document.body.appendChild(tempSvg);

    const totalLen = pathEl.getTotalLength();
    const pts = [];
    for (let i = 0; i < samples; i++) {
        const dist = samples > 1 ? (totalLen * i) / (samples - 1) : 0;
        const p = pathEl.getPointAtLength(dist);
        pts.push({ x: p.x / viewBoxSize, y: p.y / viewBoxSize });
    }

    document.body.removeChild(tempSvg);
    return {
        pathData,
        lengthNorm: totalLen / viewBoxSize,
        pts,
        start: pts[0],
        end: pts[pts.length - 1]
    };
}

function ptDist(a, b) {
    const dx = a.x - b.x;
    const dy = a.y - b.y;
    return Math.hypot(dx, dy);
}

function polylineLength(pts) {
    let total = 0;
    for (let i = 1; i < pts.length; i++) {
        total += ptDist(pts[i - 1], pts[i]);
    }
    return total;
}

function resamplePolyline(pts, count = 16) {
    if (!pts || pts.length === 0) return [];
    if (pts.length === 1) return Array.from({ length: count }, () => pts[0]);

    const total = polylineLength(pts);
    if (total < 1e-6) return Array.from({ length: count }, () => pts[0]);

    const step = total / (count - 1);
    const out = [pts[0]];
    let accum = 0;
    let prev = pts[0];

    for (let i = 1; i < pts.length && out.length < count; i++) {
        let cur = pts[i];
        let segLen = ptDist(prev, cur);
        while (accum + segLen >= step && out.length < count) {
            const ratio = (step - accum) / Math.max(segLen, 1e-6);
            const nx = prev.x + ratio * (cur.x - prev.x);
            const ny = prev.y + ratio * (cur.y - prev.y);
            const np = { x: nx, y: ny };
            out.push(np);
            prev = np;
            segLen = ptDist(prev, cur);
            accum = 0;
        }
        accum += segLen;
        prev = cur;
    }

    while (out.length < count) {
        out.push(pts[pts.length - 1]);
    }
    return out;
}

/**
 * Evaluates whether a drawn stroke reasonably matches the target KanjiVG stroke in position, direction, and shape.
 */
function evaluateStrokeMatch(userPts, refStroke) {
    if (!userPts || userPts.length < 2 || !refStroke) return false;

    const uStart = userPts[0];
    const uEnd = userPts[userPts.length - 1];
    const rStart = refStroke.start;
    const rEnd = refStroke.end;

    const dStart = ptDist(uStart, rStart);
    const dEnd = ptDist(uEnd, rEnd);
    const revStart = ptDist(uStart, rEnd);
    const revEnd = ptDist(uEnd, rStart);

    const userLen = polylineLength(userPts);
    const refLen = refStroke.lengthNorm;

    // Resample user stroke and measure average closest distance to reference stroke points
    const sampledUser = resamplePolyline(userPts, 16);
    let sumDev = 0;
    for (const up of sampledUser) {
        let minD = Infinity;
        for (const rp of refStroke.pts) {
            const d = ptDist(up, rp);
            if (d < minD) minD = d;
        }
        sumDev += minD;
    }
    const meanDev = sumDev / sampledUser.length;

    // Short strokes (dots / short ticks) allow looser endpoint tolerance
    if (refLen < 0.14) {
        return dStart <= 0.25 && dEnd <= 0.27 && meanDev <= 0.18 && userLen >= 0.015;
    }

    // Check forward direction against reversed drawing
    const forwardErr = dStart + dEnd;
    const reverseErr = revStart + revEnd;
    if (forwardErr > reverseErr + 0.03) {
        return false;
    }

    // Ensure user did not draw a tiny dot for a long stroke or wildly overshoot
    if (userLen < refLen * 0.40 || userLen > refLen * 2.25) {
        return false;
    }

    return dStart <= 0.23 && dEnd <= 0.25 && meanDev <= 0.155;
}

/**
 * Initializes the guided stroke-by-stroke tracing canvas with green start dot, red end dot, and validation.
 * @param {HTMLCanvasElement} canvas
 * @param {string[]} pathDataList - KanjiVG SVG path d strings in stroke order.
 * @param {{ hideGuide?: boolean, soundEnabled?: boolean, freeMode?: boolean, lightTheme?: boolean }} options
 * @param {any} dotNetRef
 */
export function initGuidedPad(canvas, pathDataList, options = {}, dotNetRef = null) {
    if (!canvas) return;
    destroyGuidedPad(canvas);

    const ctx = canvas.getContext('2d');
    if (!ctx) return;

    const viewBoxSize = 109;
    const padInset = 0.075; // Breathing margin around 109x109 KanjiVG box
    const strokes = (pathDataList || []).map((d) => sampleSvgPath(d, viewBoxSize, 24));

    const state = {
        canvas,
        ctx,
        strokes,
        viewBoxSize,
        padInset,
        currentIndex: 0,
        missCountOnCurrent: 0,
        revealHintOnCurrent: false,
        hideGuide: !!options.hideGuide,
        soundEnabled: options.soundEnabled !== false,
        freeMode: !!options.freeMode || strokes.length === 0,
        lightTheme: !!options.lightTheme,
        dotNetRef,
        drawing: false,
        activePts: [],
        freeStrokes: [],
        flashWrongPts: null,
        flashTimer: null,
        animRaf: null,
        animProgress: -1,
        completed: false,
        resizeObserver: null
    };

    const toStrokeSpace = (evt) => {
        const rect = canvas.getBoundingClientRect();
        const w = Math.max(rect.width, 1);
        const h = Math.max(rect.height, 1);
        const scale = 1 - 2 * state.padInset;
        return {
            x: ((evt.clientX - rect.left) / w - state.padInset) / scale,
            y: ((evt.clientY - rect.top) / h - state.padInset) / scale
        };
    };

    const strokeToCanvas = (pt, w, h) => {
        const scale = 1 - 2 * state.padInset;
        return {
            x: (state.padInset + pt.x * scale) * w,
            y: (state.padInset + pt.y * scale) * h
        };
    };

    const drawSvgPathOnCtx = (pathData, strokeStyle, lineWidthRatio, w, h, clipFraction = 1) => {
        const scale = (1 - 2 * state.padInset) * (w / state.viewBoxSize);
        const offsetX = state.padInset * w;
        const offsetY = state.padInset * h;

        ctx.save();
        ctx.translate(offsetX, offsetY);
        ctx.scale(scale, scale);
        ctx.lineCap = 'round';
        ctx.lineJoin = 'round';
        ctx.strokeStyle = strokeStyle;
        ctx.lineWidth = lineWidthRatio;

        if (clipFraction >= 0.999) {
            const p2d = new Path2D(pathData);
            ctx.stroke(p2d);
        } else {
            // Animate partial stroke using pre-sampled points for buttery 60fps progress
            const strokeObj = state.strokes[state.currentIndex];
            if (strokeObj && strokeObj.pts.length > 1) {
                const maxIdx = Math.max(1, Math.floor(clipFraction * (strokeObj.pts.length - 1)));
                ctx.beginPath();
                ctx.moveTo(strokeObj.pts[0].x * state.viewBoxSize, strokeObj.pts[0].y * state.viewBoxSize);
                for (let i = 1; i <= maxIdx; i++) {
                    ctx.lineTo(strokeObj.pts[i].x * state.viewBoxSize, strokeObj.pts[i].y * state.viewBoxSize);
                }
                ctx.stroke();
            }
        }
        ctx.restore();
    };

    const drawPolyline = (pts, strokeStyle, pxWidth, w, h) => {
        if (!pts || pts.length === 0) return;
        ctx.save();
        ctx.lineCap = 'round';
        ctx.lineJoin = 'round';
        ctx.strokeStyle = strokeStyle;
        ctx.fillStyle = strokeStyle;
        ctx.lineWidth = pxWidth;

        const first = strokeToCanvas(pts[0], w, h);
        if (pts.length === 1) {
            ctx.beginPath();
            ctx.arc(first.x, first.y, pxWidth * 0.5, 0, Math.PI * 2);
            ctx.fill();
            ctx.restore();
            return;
        }

        ctx.beginPath();
        ctx.moveTo(first.x, first.y);
        for (let i = 1; i < pts.length - 1; i++) {
            const cur = strokeToCanvas(pts[i], w, h);
            const nxt = strokeToCanvas(pts[i + 1], w, h);
            ctx.quadraticCurveTo(cur.x, cur.y, (cur.x + nxt.x) / 2, (cur.y + nxt.y) / 2);
        }
        const last = strokeToCanvas(pts[pts.length - 1], w, h);
        ctx.lineTo(last.x, last.y);
        ctx.stroke();
        ctx.restore();
    };

    const render = () => {
        const rect = canvas.getBoundingClientRect();
        const w = rect.width;
        const h = rect.height;
        if (w <= 0 || h <= 0) return;

        ctx.clearRect(0, 0, w, h);

        const guideColor = state.lightTheme ? 'rgba(100, 116, 139, 0.36)' : '#6E7789';
        const doneColor = state.lightTheme ? '#1E2430' : '#F1F5F9';
        const activeInkColor = state.lightTheme ? '#D95338' : '#FFFFFF';
        const animColor = '#5AA3E0';

        // 1. Draw guide strokes (visible in guided mode, or for hinted current stroke in recall mode)
        if (!state.freeMode) {
            for (let i = state.currentIndex; i < state.strokes.length; i++) {
                const shouldShow = !state.hideGuide || (i === state.currentIndex && state.revealHintOnCurrent);
                if (shouldShow) {
                    drawSvgPathOnCtx(state.strokes[i].pathData, guideColor, 7.6, w, h);
                }
            }

            // 2. Draw completed strokes in crisp bright ink
            for (let i = 0; i < state.currentIndex && i < state.strokes.length; i++) {
                drawSvgPathOnCtx(state.strokes[i].pathData, doneColor, 7.8, w, h);
            }

            // 3. Draw animated blue play hint when triggered by blue Play button
            if (state.animProgress >= 0 && state.currentIndex < state.strokes.length) {
                drawSvgPathOnCtx(state.strokes[state.currentIndex].pathData, animColor, 8.2, w, h, state.animProgress);
            }

            // 4. Draw GREEN start dot and RED end dot on the current stroke (matching user's example images!)
            if (!state.completed && state.currentIndex < state.strokes.length) {
                const showDots = !state.hideGuide || state.revealHintOnCurrent;
                if (showDots) {
                    const cur = state.strokes[state.currentIndex];
                    const sPt = strokeToCanvas(cur.start, w, h);
                    const ePt = strokeToCanvas(cur.end, w, h);
                    const dotR = Math.max(5.5, w * 0.022);

                    // Red end dot first so if very short stroke, green start dot stays visible on top
                    ctx.beginPath();
                    ctx.arc(ePt.x, ePt.y, dotR, 0, Math.PI * 2);
                    ctx.fillStyle = '#F02D3A';
                    ctx.fill();

                    ctx.beginPath();
                    ctx.arc(sPt.x, sPt.y, dotR, 0, Math.PI * 2);
                    ctx.fillStyle = '#1CE04D';
                    ctx.fill();
                }
            }
        } else {
            // Free mode (offline fallback): render user's freehand strokes
            for (const fs of state.freeStrokes) {
                drawPolyline(fs, doneColor, Math.max(8, w * 0.045), w, h);
            }
        }

        // 5. Render brief wrong-stroke red flash if any
        if (state.flashWrongPts) {
            drawPolyline(state.flashWrongPts, 'rgba(244, 63, 94, 0.85)', Math.max(8, w * 0.048), w, h);
        }

        // 6. Render currently active pointer stroke
        if (state.activePts.length > 0) {
            drawPolyline(state.activePts, activeInkColor, Math.max(9, w * 0.052), w, h);
        }
    };

    const resizeCanvas = () => {
        const rect = canvas.getBoundingClientRect();
        if (rect.width <= 0 || rect.height <= 0) return;

        const dpr = Math.min(window.devicePixelRatio || 1, 3);
        const tw = Math.round(rect.width * dpr);
        const th = Math.round(rect.height * dpr);
        if (canvas.width !== tw || canvas.height !== th) {
            canvas.width = tw;
            canvas.height = th;
        }
        ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
        render();
    };

    const onPointerDown = (evt) => {
        if (state.completed) return;
        if (evt.button !== undefined && evt.button !== 0 && evt.pointerType === 'mouse') return;
        evt.preventDefault();

        if (canvas.setPointerCapture) {
            try { canvas.setPointerCapture(evt.pointerId); } catch { }
        }

        // Cancel running stroke demo animation as soon as user starts drawing
        if (state.animRaf) {
            cancelAnimationFrame(state.animRaf);
            state.animRaf = null;
            state.animProgress = -1;
        }

        state.drawing = true;
        state.activePts = [toStrokeSpace(evt)];
        render();
    };

    const onPointerMove = (evt) => {
        if (!state.drawing) return;
        evt.preventDefault();

        const pt = toStrokeSpace(evt);
        const last = state.activePts[state.activePts.length - 1];
        if (ptDist(pt, last) < 0.004) return;
        state.activePts.push(pt);
        render();
    };

    const onPointerUp = (evt) => {
        if (!state.drawing) return;
        if (evt && canvas.releasePointerCapture) {
            try { canvas.releasePointerCapture(evt.pointerId); } catch { }
        }

        state.drawing = false;
        const drawn = state.activePts;
        state.activePts = [];

        if (state.freeMode) {
            if (drawn.length > 0) {
                state.freeStrokes.push(drawn);
                if (state.dotNetRef) {
                    state.dotNetRef.invokeMethodAsync('OnFreeStrokeCountChanged', state.freeStrokes.length).catch(() => {});
                }
            }
            render();
            return;
        }

        if (state.currentIndex >= state.strokes.length) {
            render();
            return;
        }

        const targetStroke = state.strokes[state.currentIndex];
        const matched = evaluateStrokeMatch(drawn, targetStroke);

        if (matched) {
            state.currentIndex++;
            state.missCountOnCurrent = 0;
            state.revealHintOnCurrent = false;
            render();

            if (state.currentIndex >= state.strokes.length) {
                state.completed = true;
                if (state.soundEnabled) playFeedbackTone('write');
                if (state.dotNetRef) {
                    state.dotNetRef.invokeMethodAsync('OnGuidedKanjiCompleted').catch(() => {});
                }
            } else {
                if (state.soundEnabled) playFeedbackTone('tap');
                if (state.dotNetRef) {
                    state.dotNetRef.invokeMethodAsync('OnGuidedStrokeAccepted', state.currentIndex, state.strokes.length).catch(() => {});
                }
            }
        } else {
            state.missCountOnCurrent++;
            if (state.hideGuide && state.missCountOnCurrent >= 2) {
                state.revealHintOnCurrent = true;
            }
            if (state.soundEnabled) playFeedbackTone('error');

            state.flashWrongPts = drawn;
            render();

            if (state.flashTimer) clearTimeout(state.flashTimer);
            state.flashTimer = setTimeout(() => {
                state.flashWrongPts = null;
                render();
            }, 260);

            if (state.dotNetRef) {
                state.dotNetRef.invokeMethodAsync('OnGuidedStrokeMissed', state.missCountOnCurrent, state.revealHintOnCurrent).catch(() => {});
            }
        }
    };

    canvas.addEventListener('pointerdown', onPointerDown, { passive: false });
    canvas.addEventListener('pointermove', onPointerMove, { passive: false });
    canvas.addEventListener('pointerup', onPointerUp);
    canvas.addEventListener('pointercancel', onPointerUp);

    if (typeof ResizeObserver !== 'undefined') {
        state.resizeObserver = new ResizeObserver(() => resizeCanvas());
        state.resizeObserver.observe(canvas);
    }

    state.render = render;
    state.handlers = { onPointerDown, onPointerMove, onPointerUp };
    guidedInstances.set(canvas, state);
    resizeCanvas();
}

/**
 * Animates the current active stroke from green start dot to red end dot in sky-blue.
 */
export function playGuidedCurrentStroke(canvas) {
    const state = guidedInstances.get(canvas);
    if (!state || state.freeMode || state.completed || state.currentIndex >= state.strokes.length) return;

    // Reveal the hint dots when user taps the Play help button in recall mode
    state.revealHintOnCurrent = true;

    if (state.animRaf) cancelAnimationFrame(state.animRaf);

    const startTime = performance.now();
    const duration = 560;

    const tick = (now) => {
        const t = Math.min(1, (now - startTime) / duration);
        state.animProgress = t;
        state.render();

        if (t < 1) {
            state.animRaf = requestAnimationFrame(tick);
        } else {
            setTimeout(() => {
                state.animProgress = -1;
                state.animRaf = null;
                state.render();
            }, 260);
        }
    };

    state.animRaf = requestAnimationFrame(tick);
}

/**
 * Clears freehand strokes or restarts guided tracing from stroke 1.
 */
export function resetGuidedPad(canvas) {
    const state = guidedInstances.get(canvas);
    if (!state) return;

    state.currentIndex = 0;
    state.missCountOnCurrent = 0;
    state.revealHintOnCurrent = false;
    state.completed = false;
    state.activePts = [];
    state.freeStrokes = [];
    state.flashWrongPts = null;
    state.animProgress = -1;
    state.render();
}

/**
 * Detaches all guided pad listeners, animation frames, and observers cleanly.
 */
export function destroyGuidedPad(canvas) {
    const state = guidedInstances.get(canvas);
    if (!state) return;

    if (state.animRaf) cancelAnimationFrame(state.animRaf);
    if (state.flashTimer) clearTimeout(state.flashTimer);

    const { onPointerDown, onPointerMove, onPointerUp } = state.handlers || {};
    if (onPointerDown) canvas.removeEventListener('pointerdown', onPointerDown);
    if (onPointerMove) canvas.removeEventListener('pointermove', onPointerMove);
    if (onPointerUp) {
        canvas.removeEventListener('pointerup', onPointerUp);
        canvas.removeEventListener('pointercancel', onPointerUp);
    }

    if (state.resizeObserver) state.resizeObserver.disconnect();
    guidedInstances.delete(canvas);
}
