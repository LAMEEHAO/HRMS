(() => {
    const navy = '#0f172a';
    const white = '#ffffff';
    const black = '#000000';

    function normalize(value) {
        const hex = typeof value === 'string' ? value.trim().toLowerCase() : '';
        return /^#?[0-9a-f]{6}$/.test(hex) ? '#' + hex.replace(/^#/, '') : null;
    }

    function channels(hex) {
        return [1, 3, 5].map(index => parseInt(hex.slice(index, index + 2), 16));
    }

    function mix(from, into, fraction) {
        const target = channels(into);
        return '#' + channels(from).map((value, index) =>
            Math.round(value + (target[index] - value) * fraction).toString(16).padStart(2, '0')).join('');
    }

    function luminance(hex) {
        const [red, green, blue] = channels(hex).map(channel => {
            const value = channel / 255;
            return value <= .04045 ? value / 12.92 : ((value + .055) / 1.055) ** 2.4;
        });
        return .2126 * red + .7152 * green + .0722 * blue;
    }

    function contrast(first, second) {
        const a = luminance(first), b = luminance(second);
        return (Math.max(a, b) + .05) / (Math.min(a, b) + .05);
    }

    function readable(shade, ink, background) {
        if (contrast(shade, ink) >= 4.55) return shade;
        for (let step = 1; step <= 20; step++) {
            const candidate = mix(shade, background, step / 20);
            if (contrast(candidate, ink) >= 4.55) return candidate;
        }
        return background;
    }

    function derive(preference, brand = navy, brandAccent = '#ea580c') {
        const requested = normalize(preference);
        const defaultColour = normalize(brand) ?? navy;
        let base = requested ?? defaultColour;
        const [red, green, blue] = channels(base);
        const isGreen = green >= red && green >= blue && (green > red || green > blue);
        const glare = !!requested && luminance(base) > .73;
        if (glare) base = mix(base, navy, .18);
        // Keep green cards consistent with the white-on-colour artwork.
        const ink = isGreen || contrast(base, white) >= 4.55 ? white : contrast(base, navy) >= 4.55 ? navy : black;
        const anchor = ink === white ? black : white;
        base = readable(base, ink, anchor);
        const lighter = mix(base, white, .18);
        const darker = mix(base, navy, .24);
        const light = readable(lighter, ink, anchor);
        const dark = readable(darker, ink, anchor);
        const surfaceLevels = [base, light, dark];
        const accent = isGreen ? white : requested ? mix(base, ink, .78) : normalize(brandAccent) ?? '#ea580c';
        const accentInk = surfaceLevels.every(level => contrast(accent, level) >= 4.55) ? accent : ink;
        const pill = contrast(accent, navy) >= 4.55 ? navy : contrast(accent, white) >= 4.55 ? white : black;
        return {
            warning: glare || !!requested && (requested !== base || light !== lighter || dark !== darker),
            values: {
                '--ename-main': base, '--ename-light': light, '--ename-shade': dark,
                '--ename-ink': ink, '--ename-accent': accent, '--ename-accent-ink': accentInk,
                '--ename-brand-line': isGreen ? base : accent,
                '--ename-pill-ink': pill
            }
        };
    }

    function apply(element, palette) {
        for (const [property, value] of Object.entries(palette.values)) element.style.setProperty(property, value);
    }

    globalThis.enamePalette = { normalize, derive, apply, contrast };
})();
