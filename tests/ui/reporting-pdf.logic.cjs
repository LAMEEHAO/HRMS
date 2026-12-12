const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('./helpers/localized-vm.cjs');

const context = { window: {}, TextEncoder, Blob };
vm.createContext(context);
vm.runInContext(fs.readFileSync('wwwroot/js/reporting-pdf.js', 'utf8'), context);

for (const count of [1, 2, 6]) {
    test(`reporting PDF has ${count} A4 landscape pages with valid binary offsets`, async () => {
        const images = Array.from({ length: count }, (_, index) => ({
            bytes: Uint8Array.from([255, 216, index, 128, 255, 217]),
            width: 2246,
            height: 1588
        }));
        const blob = context.window.ReportingPdf.build(images);
        assert.equal(blob.type, 'application/pdf');
        const buffer = Buffer.from(await blob.arrayBuffer());
        const text = buffer.toString('latin1');

        assert.match(text, new RegExp(`/Count ${count}\\b`));
        const sizes = [...text.matchAll(/MediaBox \[0 0 ([\d.]+) ([\d.]+)\]/g)];
        assert.equal(sizes.length, count);
        for (const [, width, height] of sizes) {
            assert.ok(Math.abs(Number(width) - 297 * 72 / 25.4) < .001);
            assert.ok(Math.abs(Number(height) - 210 * 72 / 25.4) < .001);
        }
        const xref = Number(text.match(/startxref\n(\d+)/)[1]);
        assert.equal(text.slice(xref, xref + 4), 'xref');
        const offsets = [...text.slice(xref).matchAll(/(\d{10}) 00000 n /g)];
        assert.equal(offsets.length, 2 + count * 3);
        offsets.forEach((match, index) => assert.ok(text.slice(Number(match[1])).startsWith(`${index + 1} 0 obj`)));
        images.forEach(image => assert.ok(buffer.includes(Buffer.from(image.bytes))));
    });
}
