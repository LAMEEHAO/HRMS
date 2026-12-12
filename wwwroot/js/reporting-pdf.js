// Each rendered sheet already includes the margins, header and footer.
window.ReportingPdf = {
    pixels: { width: 297 * 96 / 25.4, height: 210 * 96 / 25.4, margin: 12 * 96 / 25.4 },

    build(images) {
        if (!images.length) throw new Error('No PDF pages.');
        const pageWidth = (297 * 72 / 25.4).toFixed(3);
        const pageHeight = (210 * 72 / 25.4).toFixed(3);
        const encoder = new TextEncoder();
        const chunks = [];
        const offsets = [0];
        let length = 0;
        function add(value) {
            const bytes = typeof value === 'string' ? encoder.encode(value) : value;
            chunks.push(bytes);
            length += bytes.length;
        }
        function object(id, body) {
            offsets[id] = length;
            add(`${id} 0 obj\n${body}\nendobj\n`);
        }

        add('%PDF-1.4\n');
        object(1, '<< /Type /Catalog /Pages 2 0 R >>');
        const kids = images.map((_, index) => `${3 + index * 3} 0 R`).join(' ');
        object(2, `<< /Type /Pages /Kids [${kids}] /Count ${images.length} >>`);
        images.forEach((image, index) => {
            const page = 3 + index * 3;
            const chart = page + 1;
            const contents = page + 2;
            object(page, `<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ${pageWidth} ${pageHeight}] /Resources << /XObject << /Sheet ${chart} 0 R >> >> /Contents ${contents} 0 R >>`);
            offsets[chart] = length;
            add(`${chart} 0 obj\n<< /Type /XObject /Subtype /Image /Width ${image.width} /Height ${image.height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length ${image.bytes.length} >>\nstream\n`);
            add(image.bytes);
            add('\nendstream\nendobj\n');
            const stream = `q\n${pageWidth} 0 0 ${pageHeight} 0 0 cm\n/Sheet Do\nQ`;
            object(contents, `<< /Length ${encoder.encode(stream).length} >>\nstream\n${stream}\nendstream`);
        });
        const xref = length;
        add(`xref\n0 ${offsets.length}\n0000000000 65535 f \n`);
        for (let id = 1; id < offsets.length; id++) add(`${String(offsets[id]).padStart(10, '0')} 00000 n \n`);
        add(`trailer\n<< /Size ${offsets.length} /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF`);
        return new Blob(chunks, { type: 'application/pdf' });
    }
};
