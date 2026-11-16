// Single-page image PDF: keeps the browser-rendered hierarchy and Unicode text
// intact without installing a server browser or sending HR data to a PDF service.
window.ReportingPdf = {
    build(jpeg, width, height) {
        const encoder = new TextEncoder();
        const chunks = [], offsets = [0]; let length = 0;
        const add = value => { const bytes = typeof value === 'string' ? encoder.encode(value) : value; chunks.push(bytes); length += bytes.length; };
        const pageWidth = Math.max(1190.55, width * .75 + 48), pageHeight = Math.max(841.89, height * .75 + 48);
        const scale = Math.min(1, (pageWidth - 48) / (width * .75), (pageHeight - 48) / (height * .75));
        const w = width * .75 * scale, h = height * .75 * scale;
        const content = `q\n${w.toFixed(3)} 0 0 ${h.toFixed(3)} ${((pageWidth-w)/2).toFixed(3)} ${(pageHeight-24-h).toFixed(3)} cm\n/Chart Do\nQ`;
        add('%PDF-1.4\n');
        const object = (id, body) => { offsets[id] = length; add(`${id} 0 obj\n${body}\nendobj\n`); };
        object(1, '<< /Type /Catalog /Pages 2 0 R >>');
        object(2, '<< /Type /Pages /Kids [3 0 R] /Count 1 >>');
        object(3, `<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ${pageWidth.toFixed(3)} ${pageHeight.toFixed(3)}] /Resources << /XObject << /Chart 4 0 R >> >> /Contents 5 0 R >>`);
        offsets[4] = length;
        add(`4 0 obj\n<< /Type /XObject /Subtype /Image /Width ${jpeg.width} /Height ${jpeg.height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length ${jpeg.bytes.length} >>\nstream\n`);
        add(jpeg.bytes); add('\nendstream\nendobj\n');
        object(5, `<< /Length ${encoder.encode(content).length} >>\nstream\n${content}\nendstream`);
        const xref = length;
        add('xref\n0 6\n0000000000 65535 f \n');
        for (let i = 1; i <= 5; i++) add(`${String(offsets[i]).padStart(10,'0')} 00000 n \n`);
        add(`trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF`);
        return new Blob(chunks, { type: 'application/pdf' });
    }
};
