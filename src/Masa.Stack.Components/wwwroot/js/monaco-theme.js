// Resolves the skin colours that SMonacoEditor needs into hex strings.
// Monaco themes only accept literal colours, so the CSS variables written by the skin are read from the live DOM.

const nextFrame = () => new Promise(resolve => requestAnimationFrame(() => resolve()));

const hex2 = value => Math.max(0, Math.min(255, Math.round(value))).toString(16).padStart(2, '0');

function resolve(host, expression) {
    const probe = document.createElement('span');
    probe.style.cssText = 'position:absolute;visibility:hidden;pointer-events:none;color:' + expression;
    host.appendChild(probe);
    const computed = getComputedStyle(probe).color;
    probe.remove();

    const parts = (computed.match(/[\d.]+/g) || []).map(Number);
    if (parts.length < 3) return null;
    return '#' + hex2(parts[0]) + hex2(parts[1]) + hex2(parts[2]);
}

// [key, css expression with a fallback that matches the default masa-design light skin]
const palette = [
    ['surfaceSubtle', 'var(--ms-surface-subtle, #F6F8FD)'],
    ['surfaceContainer', 'rgb(var(--m-theme-surface-container, 255, 255, 255))'],
    ['surfaceContainerHigh', 'rgb(var(--m-theme-surface-container-high, 228, 232, 243))'],
    ['border', 'var(--ms-border, #E4E8F3)'],
    ['emphasis', 'var(--ms-color-emphasis, #1B2559)'],
    ['emphasis2', 'var(--ms-color-emphasis2, #323D6F)'],
    ['regular', 'var(--ms-color-regular, #485585)'],
    ['regular2', 'var(--ms-color-regular2, #7681AB)'],
    ['regular3', 'var(--ms-color-regular3, #A3AED0)'],
    ['surface', 'rgb(var(--m-theme-surface, 18, 18, 18))'],
    ['onSurface', 'rgb(var(--m-theme-on-surface, 255, 255, 255))'],
    ['primary', 'rgb(var(--m-theme-primary, 67, 24, 255))'],
    ['info', 'rgb(var(--m-theme-info, 55, 167, 255))'],
    ['success', 'rgb(var(--m-theme-success, 0, 180, 42))'],
    ['error', 'rgb(var(--m-theme-error, 186, 26, 26))'],
    ['highlight', 'rgb(var(--ms-color-highlight-rgb, 255, 125, 0))'],
];

const toRgb = hex => [1, 3, 5].map(i => Number.parseInt(hex.slice(i, i + 2), 16));
const fromRgb = rgb => '#' + rgb.map(hex2).join('');
const mix = (a, b, ratio) => { const x = toRgb(a), y = toRgb(b); return fromRgb(x.map((v, i) => v * ratio + y[i] * (1 - ratio))); };
const luminance = hex => { const [r, g, b] = toRgb(hex); return (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255; };

/**
 * @param {HTMLElement} host an element inside the application, so that every variable of the active skin is inherited
 * @param {boolean} dark whether the dark mode is on
 * @returns {Promise<Record<string, string>>}
 */
export async function readPalette(host, dark) {
    // the skin / theme switch is applied in the same frame; wait for it to paint before reading
    await nextFrame();
    await nextFrame();

    const element = host || document.body;
    const result = {};
    for (const [key, expression] of palette) {
        const value = resolve(element, expression);
        if (value) result[key] = value;
    }

    // Without a skin catalog the --ms-* tokens only have their light baseline values, even in dark mode.
    // The MASA Blazor roles (--m-theme-*) always follow the mode, so derive the neutral colours from them instead.
    if (dark && result.surfaceSubtle && result.surface && result.onSurface && luminance(result.surfaceSubtle) > 0.45) {
        const { surface, onSurface } = result;
        result.surfaceSubtle = result.surfaceContainer ?? surface;
        result.border = result.surfaceContainerHigh ?? mix(onSurface, surface, 0.16);
        result.emphasis = onSurface;
        result.emphasis2 = mix(onSurface, surface, 0.92);
        result.regular = mix(onSurface, surface, 0.75);
        result.regular2 = mix(onSurface, surface, 0.6);
        result.regular3 = mix(onSurface, surface, 0.45);
    }

    return result;
}