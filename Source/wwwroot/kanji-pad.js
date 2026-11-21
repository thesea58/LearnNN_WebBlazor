/**
 * Kanji Learning & Writing Module - ES Module Interop
 * Provides high-DPI Pointer Events handwriting canvas, KanjiVG stroke animation,
 * Japanese TTS (ja-JP), subtle Web Audio feedback, JSON download, and settings persistence.
 */

const padInstances = new WeakMap();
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
