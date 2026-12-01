(() => {
    const page = document.querySelector('.reporting-page');
    const button = page?.querySelector('[data-reporting-print]');
    if (!button || button.dataset.ready) return;
    button.dataset.ready = 'true';
    const status = page.querySelector('[data-reporting-print-status]');
    button.addEventListener('click', async () => {
        button.disabled = true;
        status.textContent = t('Preparing report…');
        let frame;
        try {
            await document.fonts.ready;
            const source = page.querySelector('.reporting-tree, .reporting-position-chart') || page.querySelector('.company-table');
            if (!source) throw new Error('No reporting data to print.');
            const chart = source.cloneNode(true);
            // Freeze the current expansion/filter state; never rebuild from all employees.
            chart.querySelectorAll('[hidden]').forEach(node => node.remove());
            chart.querySelectorAll('.reporting-toggle').forEach(toggle => {
                const label = document.createElement('span');
                label.className = 'reporting-print-branch-label';
                label.textContent = toggle.getAttribute('aria-expanded') === 'false' ? t('Reports collapsed') : t('Reports expanded');
                toggle.replaceWith(label);
            });
            chart.querySelectorAll('button').forEach(node => {
                node.disabled = true;
                node.removeAttribute('aria-haspopup');
            });
            document.querySelector('[data-reporting-print-frame]')?.remove();
            frame = document.createElement('iframe');
            frame.dataset.reportingPrintFrame = '';
            frame.title = t('Reporting Structure print preview');
            // Keep rendered geometry available for measurement without changing the live chart.
            Object.assign(frame.style, { position: 'fixed', left: '-20000px', top: '0', width: '1200px', height: '900px', border: '0' });
            document.body.append(frame);
            const doc = frame.contentDocument;
            doc.open();
            doc.write('<!doctype html><html><head><title>Reporting Structure</title></head><body></body></html>');
            doc.close();
            const theme = getComputedStyle(page);
            for (let i = 0; i < theme.length; i++) {
                const name = theme[i];
                if (name.startsWith('--')) doc.documentElement.style.setProperty(name, theme.getPropertyValue(name));
            }
            // Same local style sheets, fonts, cards, pictures and connectors as the screen.
            document.querySelectorAll('link[rel="stylesheet"], style').forEach(node => doc.head.append(node.cloneNode(true)));
            const css = doc.createElement('style');
            css.textContent = `
                @page { size: A3 landscape; margin: 12mm; }
                html,body { margin:0!important; padding:0!important; background:white!important; }
                body { font-family:${theme.fontFamily}; color:${theme.color}; }
                .reporting-print-brand { display:flex; align-items:center; gap:20px; padding-bottom:18px; border-bottom:1px solid #dfe3eb; margin-bottom:20px; }
                .reporting-print-brand img { width:90px; height:72px; object-fit:contain; }
                .reporting-print-brand strong { font-size:20px; } .reporting-print-brand h1 { font-size:24px; margin:5px 0; }
                .reporting-print-brand p { font-size:12px; color:#6b7280; margin:5px 0; }
                .reporting-print-canvas { width:max-content; min-width:100%; }
                .reporting-tree, .reporting-position-chart { zoom:1!important; } .reporting-person { box-shadow:none!important; break-inside:avoid; }
                .reporting-print-branch-label { font-size:10px; color:#6b7280; }
                .reporting-print-footer { font-size:11px; color:#6b7280; border-top:1px solid #dfe3eb; margin-top:20px; padding-top:10px; }
                * { -webkit-print-color-adjust:exact!important; print-color-adjust:exact!important; animation:none!important; transition:none!important; }
                @media print { .reporting-print-sheet { zoom:var(--report-print-scale,1); } .reporting-print-sheet, .reporting-print-sheet * { visibility:visible!important; } }
            `;
            doc.head.append(css);
            const sheet = doc.createElement('main');
            sheet.className = 'reporting-page reporting-print-sheet';
            sheet.style.display = 'block';
            const brand = page.querySelector('[data-reporting-print-brand]').content.cloneNode(true);
            const count = chart.matches('.reporting-tree, .reporting-position-chart') ? chart.querySelectorAll('.reporting-person').length : chart.querySelectorAll('tbody tr').length;
            brand.querySelector('[data-reporting-print-count]').textContent = String(count);
            sheet.append(brand);
            const canvas = doc.createElement('section'); canvas.className = 'reporting-print-canvas';
            canvas.append(chart); sheet.append(canvas);
            const footer = doc.createElement('footer'); footer.className = 'reporting-print-footer';
            footer.textContent = chart.matches('.reporting-position-chart')
                ? t('Generated {0} · Current filtered position hierarchy', new Date().toLocaleString())
                : t('Generated {0} · Current visible branches only · Read-only reporting structure', new Date().toLocaleString());
            sheet.append(footer); doc.body.append(sheet);
            await Promise.all([...doc.querySelectorAll('link[rel="stylesheet"]')].map(link => link.sheet ? Promise.resolve() : new Promise(resolve => { link.onload = resolve; link.onerror = resolve; setTimeout(resolve, 5000); })));
            await doc.fonts.ready;
            await Promise.all([...doc.images].map(img => Promise.race([img.decode().catch(() => { img.hidden = true; }), new Promise(resolve => setTimeout(() => { if (!img.complete) img.hidden = true; resolve(); }, 5000))])));
            const companyLogo = sheet.querySelector('.reporting-print-brand img');
            if (companyLogo && (!companyLogo.naturalWidth || companyLogo.hidden)) throw new Error('The company logo could not be loaded. Check its image in Company setup and try again.');
            const width = Math.ceil(sheet.scrollWidth), height = Math.ceil(sheet.scrollHeight);
            if (width > 15000 || height > 15000 || width * height > 24000000)
                throw new Error('This chart is too large. Collapse some branches and download again.');
            sheet.style.width = `${width}px`;
            const renderScale = Math.min(2, 15000 / Math.max(width,height), Math.sqrt(24000000 / (width*height)));
            status.textContent = t('Creating PDF…');
            // Resolve modern theme color functions to rgb() for the bundled renderer.
            const probe = doc.createElement('canvas'); probe.width = probe.height = 1;
            const context = probe.getContext('2d', { willReadFrequently: true });
            for (const element of [sheet, ...sheet.querySelectorAll('*')]) {
                const style = frame.contentWindow.getComputedStyle(element);
                for (const property of ['color','background-color','border-top-color','border-right-color','border-bottom-color','border-left-color']) {
                    const value = style.getPropertyValue(property);
                    context.clearRect(0,0,1,1); context.fillStyle=value; context.fillRect(0,0,1,1);
                    const [r,g,b,a] = context.getImageData(0,0,1,1).data;
                    element.style.setProperty(property,`rgba(${r},${g},${b},${a/255})`,'important');
                }
                element.style.boxShadow = 'none';
            }
            const bitmap = await window.html2canvas(sheet, { width,height,scale:renderScale,backgroundColor:'#ffffff',useCORS:true,logging:false,windowWidth:width,windowHeight:height,scrollX:0,scrollY:0 });
            const data = atob(bitmap.toDataURL('image/jpeg', .96).split(',')[1]);
            const bytes = Uint8Array.from(data, character => character.charCodeAt(0));
            const pdf = window.ReportingPdf.build({bytes,width:bitmap.width,height:bitmap.height},width,height);
            const url = URL.createObjectURL(pdf);
            const link = document.createElement('a');
            const company = sheet.querySelector('.reporting-print-brand strong').textContent.trim().replace(/[^a-z0-9-]+/gi,'-');
            link.href = url; link.download = `Reporting-Structure-${company}-${new Date().toISOString().slice(0,10)}.pdf`;
            document.body.append(link); link.click(); link.remove();
            setTimeout(() => URL.revokeObjectURL(url), 60000);
            frame.remove();
            status.textContent = t('PDF downloaded · {0} employees.', count);
        } catch (error) {
            frame?.remove();
            status.textContent = error.message?.startsWith('This chart is too large') ? t('This chart is too large. Collapse some branches and download again.') : error.message?.startsWith('The company logo') ? t('The company logo could not be loaded. Check its image in Company setup and try again.') : error.message === 'No reporting data to print.' ? t('No reporting data to print.') : t('The PDF could not be created. Please try again.');
        } finally {
            button.disabled = false;
        }
    });
})();
