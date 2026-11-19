const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('./helpers/localized-vm.cjs');
const context = { window:{}, TextEncoder, Blob, Math, String };
vm.createContext(context);
vm.runInContext(fs.readFileSync('wwwroot/js/reporting-pdf.js','utf8'),context);
for (const [width,height] of [[900,600],[3000,1200],[1200,4500]]) {
    test(`PDF has valid binary offsets and one correctly sized page (${width}x${height})`, async () => {
        const jpeg = {bytes:Uint8Array.from([255,216,0,128,255,217]),width:width*2,height:height*2};
        const blob = context.window.ReportingPdf.build(jpeg,width,height);
        assert.equal(blob.type,'application/pdf');
        const buffer=Buffer.from(await blob.arrayBuffer());const text=buffer.toString('latin1');
        assert.match(text,/\/Count 1/);
        const xref=Number(text.match(/startxref\n(\d+)/)[1]);
        assert.equal(text.slice(xref,xref+4),'xref');
        const offsets=[...text.slice(xref).matchAll(/(\d{10}) 00000 n/g)];
        assert.equal(offsets.length,5);
        offsets.forEach((match,index)=>assert.ok(text.slice(Number(match[1])).startsWith(`${index+1} 0 obj`)));
        assert.ok(buffer.includes(Buffer.from(jpeg.bytes)));
        const [,w,h]=text.match(/MediaBox \[0 0 ([\d.]+) ([\d.]+)/);
        assert.ok(Number(w)>=width*.75+48);assert.ok(Number(h)>=height*.75+48);
    });
}
