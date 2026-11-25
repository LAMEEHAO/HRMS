(() => {
    const fragment = location.hash.slice(1);
    if (!fragment || fragment.length > 22000 || !/^[A-Za-z0-9_-]+$/.test(fragment)) return;

    let payload;
    try {
        const bytes = Uint8Array.from(atob(fragment.replace(/-/g, '+').replace(/_/g, '/')), char => char.charCodeAt(0));
        const text = new TextDecoder('utf-8', { fatal: true }).decode(bytes);
        payload = text.startsWith('{') ? JSON.parse(text) : { card: text };
    } catch {
        return;
    }
    if (typeof payload?.card !== 'string') return;
    const vcard = payload.card;
    const lines = vcard.trimEnd().split(/\r?\n/);
    if (lines[0] !== 'BEGIN:VCARD' || lines[1] !== 'VERSION:3.0' || lines.at(-1) !== 'END:VCARD') return;

    const fields = new Map();
    const labels = { TEL: 'Phone', EMAIL: 'Work email', ADR: 'Office address', URL: 'Website' };
    for (const line of lines.slice(2, -1)) {
        const separator = line.indexOf(':');
        if (separator < 1) continue;
        const name = line.slice(0, separator).split(';', 1)[0];
        if (!fields.has(name)) fields.set(name, line.slice(separator + 1));
    }
    const name = fields.get('FN');
    if (!name) return;

    document.getElementById('contact-name').textContent = name;
    const organization = fields.get('ORG')?.split(';').filter(Boolean).join(' · ');
    document.getElementById('contact-role').textContent = [fields.get('TITLE'), organization].filter(Boolean).join(' · ');
    const details = document.getElementById('contact-details');
    for (const [key, label] of Object.entries(labels)) {
        const value = fields.get(key);
        if (!value) continue;
        const row = document.createElement('div');
        const term = document.createElement('dt');
        const description = document.createElement('dd');
        term.textContent = label;
        description.textContent = key === 'ADR' ? value.split(';').filter(Boolean).join(', ') : value;
        row.append(term, description);
        details.append(row);
    }
    const download = document.getElementById('contact-download');
    const url = URL.createObjectURL(new Blob([vcard], { type: 'text/vcard;charset=utf-8' }));
    download.href = url;
    window.addEventListener('pagehide', event => { if (!event.persisted) URL.revokeObjectURL(url); });
    document.getElementById('card-unavailable').hidden = true;
    const shared = document.getElementById('shared-card');
    enamePalette.apply(shared, enamePalette.derive(payload.colour, payload.brand, payload.accent));
    shared.hidden = false;
})();
