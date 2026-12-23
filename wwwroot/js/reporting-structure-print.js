(() => {
    const page = document.querySelector('.reporting-page');
    const button = page?.querySelector('[data-reporting-print]');
    if (!button || button.dataset.ready) return;
    button.dataset.ready = 'true';

    const stylesheetUrl = document.querySelector('[data-reporting-print-stylesheet]')?.href;
    const rendererUrl = new URL('../vendor/html2canvas/html2canvas-1.4.1.min.js', document.currentScript.src);
    const status = page.querySelector('[data-reporting-print-status]');
    const cardWidth = 240;
    const minScale = .5;
    const comfortableScale = .8;
    const rasterScale = 2;
    const svgNamespace = 'http://www.w3.org/2000/svg';

    function element(doc, tag, className) {
        const node = doc.createElement(tag);
        node.className = className;
        return node;
    }

    function fitScale(width, height, available) {
        return Math.min(1, available.width / width, available.height / height);
    }

    function groupsThatFit(tracks, capacity) {
        const pages = [];
        let group = [];
        for (const track of tracks) {
            if (group.length && track.end - group[0].start > capacity) {
                pages.push(group);
                group = [];
            }
            group.push(track);
        }
        if (group.length) pages.push(group);
        return pages;
    }

    function printCard(doc, source) {
        const card = doc.importNode(source, true);
        card.removeAttribute('data-search-match');
        const control = card.querySelector('.reporting-node');
        const face = element(doc, 'div', 'reporting-node');
        face.append(...control.childNodes);
        control.replaceWith(face);
        if (source.closest('li[data-unassigned-leaf="true"]')) card.setAttribute('data-reporting-unassigned', '');
        card.querySelectorAll('[title]').forEach(node => node.removeAttribute('title'));
        return card;
    }

    function loadRenderer() {
        if (window.html2canvas) return Promise.resolve();
        return new Promise((resolve, reject) => {
            const script = document.createElement('script');
            script.src = rendererUrl.href;
            script.onload = resolve;
            script.onerror = () => { script.remove(); reject(new Error('renderer-unavailable')); };
            document.head.append(script);
        });
    }

    async function loadImage(image, avatar = false) {
        let timer;
        try {
            image.loading = 'eager';
            await Promise.race([
                image.decode(),
                new Promise((_, reject) => { timer = setTimeout(reject, 5000); })
            ]);
            if (avatar && (image.naturalWidth < 32 || image.naturalHeight < 32 || /\.svgz?(?:[?#]|$)/i.test(image.src))) {
                image.remove();
            }
        } catch {
            if (!avatar) throw new Error('company-logo');
            image.remove();
        } finally {
            clearTimeout(timer);
        }
    }

    function makeFrame() {
        const frame = document.createElement('iframe');
        frame.dataset.reportingPrintFrame = '';
        frame.title = t('Reporting Structure print preview');
        Object.assign(frame.style, { position: 'fixed', left: '-20000px', top: '0', width: '1123px', height: '794px', border: '0' });
        document.body.append(frame);
        return frame;
    }

    async function prepareDocument(frame) {
        const doc = frame.contentDocument;
        doc.open();
        doc.write('<!doctype html><html><head><title>Reporting Structure</title></head><body></body></html>');
        doc.close();
        doc.documentElement.lang = document.documentElement.lang;
        const stylesheet = doc.createElement('link');
        stylesheet.rel = 'stylesheet';
        stylesheet.href = stylesheetUrl;
        await new Promise((resolve, reject) => {
            stylesheet.onload = resolve;
            stylesheet.onerror = reject;
            doc.head.append(stylesheet);
        });
        await doc.fonts.ready;
        return doc;
    }

    function renderBitmap(node, width, height) {
        return window.html2canvas(node, {
            width: Math.ceil(width), height: Math.ceil(height), scale: rasterScale, backgroundColor: '#fff',
            useCORS: true, logging: false, windowWidth: Math.ceil(width), windowHeight: Math.ceil(height),
            scrollX: 0, scrollY: 0
        });
    }

    async function makeSheet(doc, count, position, table) {
        const { width, height, margin } = window.ReportingPdf.pixels;
        const sheet = element(doc, 'main', 'reporting-print-sheet');
        Object.assign(sheet.style, { width: `${width}px`, height: `${height}px` });
        sheet.style.setProperty('--print-margin', `${margin}px`);
        const brand = doc.importNode(page.querySelector('[data-reporting-print-brand]').content.firstElementChild, true);
        brand.querySelector('[data-reporting-print-count]').textContent = count;
        const footer = element(doc, 'footer', 'reporting-print-footer');
        const generated = new Date().toLocaleString();
        footer.textContent = position
            ? t('Generated {0} · Current filtered position hierarchy', generated)
            : table ? t('Generated {0} · Current filtered reporting list', generated)
                : t('Generated {0} · Read-only reporting structure', generated);
        sheet.append(brand, footer);
        doc.body.append(sheet);
        const logo = brand.querySelector('img');
        if (logo) await loadImage(logo);
        const bounds = sheet.getBoundingClientRect();
        const top = brand.getBoundingClientRect().bottom - bounds.top + 12;
        const bottom = footer.getBoundingClientRect().top - bounds.top - 12;
        const chrome = await renderBitmap(sheet, width, height);
        sheet.remove();
        return { chrome, top, available: { width: width - 2 * margin - 2, height: bottom - top - 2 } };
    }

    function drawConnections(doc, nodes, bounds) {
        const svg = doc.createElementNS(svgNamespace, 'svg');
        svg.setAttribute('width', bounds.width);
        svg.setAttribute('height', bounds.height);
        svg.setAttribute('viewBox', `${bounds.x} ${bounds.y} ${bounds.width} ${bounds.height}`);
        for (const node of nodes) {
            if (!node.children.length) continue;
            const from = node.x + cardWidth / 2;
            const bottom = node.y + node.height;
            const top = node.children[0].y;
            const middle = (bottom + top) / 2;
            for (const child of node.children) {
                const to = child.x + cardWidth / 2;
                const direction = Math.sign(to - from);
                const radius = Math.min(6, Math.abs(to - from) / 2);
                const path = doc.createElementNS(svgNamespace, 'path');
                path.setAttribute('d', direction
                    ? `M ${from} ${bottom + 3} V ${middle - radius} Q ${from} ${middle} ${from + direction * radius} ${middle} H ${to - direction * radius} Q ${to} ${middle} ${to} ${middle + radius} V ${top}`
                    : `M ${from} ${bottom + 3} V ${top}`);
                path.setAttribute('stroke', '#a5b4fc');
                path.setAttribute('stroke-width', '2');
                path.setAttribute('fill', 'none');
                svg.append(path);
            }
            const dot = doc.createElementNS(svgNamespace, 'circle');
            dot.setAttribute('cx', from);
            dot.setAttribute('cy', bottom + 4);
            dot.setAttribute('r', '3');
            dot.setAttribute('fill', '#a5b4fc');
            svg.append(dot);
        }
        return svg;
    }

    function reportingPages(doc, source, cards, available) {
        const rows = [...source.querySelectorAll('li[data-person-id]')].filter(row => row.dataset.reportingContext !== 'true');
        const allNodes = rows.map((row, index) => ({ row, card: cards[index], children: [] }));
        const unassigned = allNodes.filter(node => node.row.dataset.unassignedLeaf === 'true');
        const nodes = allNodes.filter(node => !unassigned.includes(node));
        const pitch = cardWidth + 24;
        const unassignedColumns = Math.max(1, Math.min(4, unassigned.length, Math.floor((available.width / minScale + 24) / pitch)));
        const unassignedWidth = unassignedColumns * pitch - 24;
        const unassignedRows = [];
        for (let offset = 0; offset < unassigned.length; offset += unassignedColumns) {
            const row = element(doc, 'div', 'reporting-print-unassigned-row');
            row.append(...unassigned.slice(offset, offset + unassignedColumns).map(node => node.card.cloneNode(true)));
            unassignedRows.push(row);
        }

        function unassignedSection(rows) {
            const section = element(doc, 'section', 'reporting-print-unassigned');
            section.style.width = `${unassignedWidth}px`;
            const title = element(doc, 'h2', 'reporting-print-unassigned-title');
            title.textContent = `${source.dataset.unassignedLabel}\u00a0·\u00a0${unassigned.length}`;
            section.append(title, ...rows.map(row => row.cloneNode(true)));
            return section;
        }

        const section = unassignedSection(unassignedRows);
        doc.body.append(section);
        const sectionHeight = unassigned.length ? section.getBoundingClientRect().height : 0;
        const headerHeight = unassigned.length ? section.children[1].getBoundingClientRect().top - section.getBoundingClientRect().top : 0;
        const unassignedTracks = [...section.children].slice(1).map(row => {
            const bounds = row.getBoundingClientRect();
            return { start: bounds.top, end: bounds.bottom, node: row };
        });
        section.remove();

        const byId = new Map(nodes.map(node => [node.row.dataset.personId, node]));
        const roots = [];
        for (const node of nodes) {
            const manager = byId.get(node.row.dataset.superiorId);
            if (manager && Number(manager.row.dataset.reportingDepth) < Number(node.row.dataset.reportingDepth)) manager.children.push(node);
            else roots.push(node);
        }

        const tiers = [];
        let nextSlot = 0;
        function place(node, level) {
            (tiers[level] ??= []).push(node);
            if (!node.children.length) node.slot = nextSlot++;
            else {
                const firstSlot = nextSlot;
                node.children.forEach(child => place(child, level + 1));
                node.slot = (firstSlot + nextSlot - 1) / 2;
            }
        }
        roots.forEach(root => place(root, 0));
        const width = nextSlot ? (nextSlot - 1) * pitch + cardWidth : 0;
        const heights = tiers.map(tier => Math.ceil(Math.max(...tier.map(node => node.card.getBoundingClientRect().height))));
        const tierGap = 36;
        let y = 0;
        const vertical = tiers.map((tier, index) => {
            const cardHeight = heights[index];
            const height = cardHeight + (tier.some(node => node.children.length) ? 32 : 0);
            const range = { start: y, end: y + height };
            for (const node of tier) Object.assign(node, { y, cardHeight, height: cardHeight + (node.children.length ? 32 : 0) });
            y += height + tierGap;
            return range;
        });
        const height = Math.max(0, y - tierGap);
        const sectionGap = height && sectionHeight ? 28 : 0;
        const totalWidth = Math.max(width, unassigned.length ? unassignedWidth : 0);
        const totalHeight = height + sectionGap + sectionHeight;
        const fullScale = fitScale(totalWidth, totalHeight, available);
        const firstRowHeight = unassignedTracks.length ? unassignedTracks[0].end - unassignedTracks[0].start : 0;
        const scale = Math.max(minScale, unassigned.length && fullScale < comfortableScale
            ? fitScale(totalWidth, height + sectionGap + headerHeight + firstRowHeight, available)
            : fullScale);
        const splitWidth = width * scale > available.width;
        nodes.forEach(node => { node.x = (splitWidth ? Math.round(node.slot) : node.slot) * pitch; });
        const slots = [...new Set(nodes.map(node => node.x))].sort((a, b) => a - b).map(start => ({ start, end: start + cardWidth }));
        const maxWidth = available.width / scale;
        let horizontalPages = [[{ start: 0, end: width }]];
        if (splitWidth && roots.length === 1) {
            // Keep the top of a wide tree centered on the first sheet. Print its side branches on subsequent sheets.
            const radius = Math.floor((maxWidth - cardWidth) / (2 * pitch)) * pitch;
            const left = roots[0].x - radius;
            const right = roots[0].x + radius;
            horizontalPages = [
                slots.filter(slot => slot.start >= left && slot.start <= right),
                ...groupsThatFit(slots.filter(slot => slot.start < left), maxWidth),
                ...groupsThatFit(slots.filter(slot => slot.start > right), maxWidth)
            ];
        } else if (splitWidth) {
            horizontalPages = groupsThatFit(slots, maxWidth);
        }
        const maxHeight = available.height / scale;
        const continuation = height > maxHeight ? 8 : 0;
        const verticalPages = groupsThatFit(vertical, maxHeight - 2 * continuation);
        const tiles = [];
        for (const tiersOnPage of verticalPages) {
            for (const slotsOnPage of horizontalPages) {
                const top = tiersOnPage[0].start;
                const left = slotsOnPage[0].start;
                const right = slotsOnPage.at(-1).end;
                const bottom = tiersOnPage.at(-1).end;
                const included = nodes.filter(node => node.x >= left && node.x + cardWidth <= right && node.y >= top && node.y + node.height <= bottom);
                if (!included.length) continue;
                // Remove empty outer columns or rows on an individual tile, too.
                const x = Math.min(...included.map(node => node.x));
                const y = Math.max(0, Math.min(...included.map(node => node.y)) - continuation);
                const bounds = {
                    x, y,
                    width: Math.max(...included.map(node => node.x + cardWidth)) - x,
                    height: Math.min(height, Math.max(...included.map(node => node.y + node.height)) + continuation) - y
                };
                const chart = element(doc, 'div', 'reporting-print-chart');
                Object.assign(chart.style, { width: `${bounds.width}px`, height: `${bounds.height}px` });
                chart.append(drawConnections(doc, nodes, bounds));
                for (const node of included) {
                    const card = node.card.cloneNode(true);
                    Object.assign(card.style, { left: `${node.x - x}px`, top: `${node.y - y}px`, height: `${node.cardHeight}px` });
                    chart.append(card);
                    if (node.children.length) {
                        const count = node.children.length;
                        const chip = element(doc, 'span', 'reporting-print-report-count');
                        chip.textContent = count === 1 ? t('1 report') : t('{0} reports', count);
                        Object.assign(chip.style, { left: `${node.x - x + cardWidth / 2}px`, top: `${node.y - y + node.cardHeight + 6}px` });
                        chart.append(chip);
                    }
                }
                tiles.push(chart);
            }
        }

        if (unassigned.length) {
            // Keep the unassigned grid below the hierarchy when it fits, and repeat its heading on continuation pages.
            const limit = available.height / scale;
            const last = tiles.at(-1);
            const remaining = last ? limit - parseFloat(last.style.height) - sectionGap - headerHeight : 0;
            let firstGroup = [];
            if (remaining > 0) {
                firstGroup = unassignedTracks.filter(track => track.end - unassignedTracks[0].start <= remaining);
            }
            if (firstGroup.length) {
                const combined = element(doc, 'div', 'reporting-print-tree-page');
                combined.append(last, unassignedSection(firstGroup.map(track => track.node)));
                tiles[tiles.length - 1] = combined;
            }
            const remainingTracks = unassignedTracks.slice(firstGroup.length);
            for (const group of groupsThatFit(remainingTracks, limit - headerHeight)) {
                tiles.push(unassignedSection(group.map(track => track.node)));
            }
        }
        return { charts: tiles, scale };
    }

    function positionPages(doc, source, cards, available) {
        const labelWidth = 110;
        const padding = 26;
        const gap = 12;
        const bandGap = 16;
        const bands = [...source.querySelectorAll('.reporting-position-band')];
        const widest = Math.max(...bands.map(band => band.querySelectorAll('.reporting-person').length));
        const maxColumns = Math.max(1, Math.floor((available.width / minScale - labelWidth - padding + gap) / (cardWidth + gap)));
        const columns = Math.min(widest, maxColumns, 4);
        const width = labelWidth + padding + columns * cardWidth + (columns - 1) * gap;
        let firstCard = 0;
        const measure = element(doc, 'div', 'reporting-print-bands');
        measure.style.width = `${width}px`;
        doc.body.append(measure);

        function makeBand(label, rows, tinted) {
            const band = element(doc, 'section', 'reporting-print-band');
            if (tinted) band.setAttribute('data-tinted', '');
            const content = element(doc, 'div', 'reporting-print-band-cards');
            content.append(...rows.map(row => row.cloneNode(true)));
            band.append(label.cloneNode(true), content);
            return band;
        }

        const sections = bands.map((band, index) => {
            const count = band.querySelectorAll('.reporting-person').length;
            const label = doc.importNode(band.querySelector('.reporting-band-label'), true);
            label.querySelectorAll('[title]').forEach(node => node.removeAttribute('title'));
            const bandCards = cards.slice(firstCard, firstCard + count);
            firstCard += count;
            const rows = [];
            for (let start = 0; start < count; start += columns) {
                const row = element(doc, 'div', 'reporting-print-band-row');
                row.append(...bandCards.slice(start, start + columns).map(card => card.cloneNode(true)));
                rows.push(row);
            }
            const tinted = index % 2 === 0;
            const full = makeBand(label, rows, tinted);
            measure.append(full);
            return { label, full, tinted };
        });
        const fullScale = fitScale(width, measure.getBoundingClientRect().height, available);
        const scale = Math.max(minScale, fullScale < comfortableScale
            ? Math.min(1, available.width / width) : fullScale);
        const limit = available.height / scale;
        const pieces = [];
        for (const section of sections) {
            const height = section.full.getBoundingClientRect().height;
            if (height <= limit) {
                pieces.push({ node: section.full.cloneNode(true), height });
                continue;
            }
            // A band larger than a page continues on the next page with its grade label repeated.
            const content = section.full.querySelector('.reporting-print-band-cards');
            const firstTop = content.firstElementChild.getBoundingClientRect().top;
            const tracks = [...content.children].map(node => {
                const rect = node.getBoundingClientRect();
                return { start: rect.top - firstTop, end: rect.bottom - firstTop, node };
            });
            const renderedLabel = section.full.querySelector('.reporting-band-label');
            const labelHeight = 24 + [...renderedLabel.children].reduce((sum, child) =>
                sum + child.getBoundingClientRect().height, 5);
            for (const group of groupsThatFit(tracks, limit - padding)) {
                pieces.push({
                    node: makeBand(section.label, group.map(track => track.node), section.tinted),
                    height: Math.max(labelHeight, group.at(-1).end - group[0].start + padding)
                });
            }
        }
        measure.remove();

        let y = 0;
        const tracks = pieces.map(piece => {
            const track = { start: y, end: y + piece.height, node: piece.node };
            y = track.end + bandGap;
            return track;
        });
        const charts = groupsThatFit(tracks, limit).map(group => {
            const chart = element(doc, 'div', 'reporting-print-bands');
            chart.style.width = `${width}px`;
            chart.append(...group.map(track => track.node));
            return chart;
        });
        return { charts, scale };
    }

    function listPages(doc, source, available) {
        const table = element(doc, 'table', 'reporting-print-table');
        table.style.width = `${available.width}px`;
        table.append(doc.importNode(source.tHead, true), doc.importNode(source.tBodies[0], true));
        doc.body.append(table);
        const rows = [...table.tBodies[0].rows];
        const tracks = rows.map(row => {
            const rect = row.getBoundingClientRect();
            return { start: rect.top, end: rect.bottom, node: row };
        });
        const charts = groupsThatFit(tracks, available.height - table.tHead.getBoundingClientRect().height - 2).map(group => {
            const copy = table.cloneNode(false);
            copy.append(table.tHead.cloneNode(true), doc.createElement('tbody'));
            copy.tBodies[0].append(...group.map(track => track.node.cloneNode(true)));
            return copy;
        });
        table.remove();
        return { charts, scale: 1 };
    }

    async function renderPages(doc, chartPages, sheet) {
        const images = [];
        for (const chart of chartPages.charts) {
            doc.body.append(chart);
            const rect = chart.getBoundingClientRect();
            const content = await renderBitmap(chart, rect.width, rect.height);
            chart.remove();
            const image = doc.createElement('canvas');
            image.width = sheet.chrome.width;
            image.height = sheet.chrome.height;
            const context = image.getContext('2d');
            context.drawImage(sheet.chrome, 0, 0);
            const width = rect.width * rasterScale * chartPages.scale;
            const height = rect.height * rasterScale * chartPages.scale;
            context.drawImage(content, 0, 0, rect.width * rasterScale, rect.height * rasterScale,
                (image.width - width) / 2, sheet.top * rasterScale, width, height);
            const jpeg = await new Promise(resolve => image.toBlob(resolve, 'image/jpeg', .96));
            images.push({ bytes: new Uint8Array(await jpeg.arrayBuffer()), width: image.width, height: image.height });
        }
        return images;
    }

    button.addEventListener('click', async () => {
        button.disabled = true;
        status.textContent = t('Preparing report…');
        let frame;
        try {
            const source = page.querySelector('.reporting-tree, .reporting-position-chart') || page.querySelector('.company-table');
            if (!source) throw new Error('no-data');
            frame = makeFrame();
            const [doc] = await Promise.all([prepareDocument(frame), loadRenderer()]);
            const position = source.matches('.reporting-position-chart');
            const table = source.matches('table');
            // Ignore branch collapse state, while retaining the server-filtered employees only.
            const people = [...source.querySelectorAll('.reporting-person')].filter(card =>
                card.parentElement.dataset.reportingContext !== 'true');
            const measure = element(doc, 'div', 'reporting-print-measure');
            const cards = people.map(card => printCard(doc, card));
            measure.append(...cards);
            doc.body.append(measure);
            await Promise.all([...measure.querySelectorAll('img')].map(photo => loadImage(photo, true)));
            const count = table ? source.tBodies[0].rows.length : cards.length;
            const sheet = await makeSheet(doc, count, position, table);
            const chartPages = position ? positionPages(doc, source, cards, sheet.available)
                : table ? listPages(doc, source, sheet.available) : reportingPages(doc, source, cards, sheet.available);
            measure.remove();

            status.textContent = t('Creating PDF…');
            const pdf = window.ReportingPdf.build(await renderPages(doc, chartPages, sheet));
            const url = URL.createObjectURL(pdf);
            const link = document.createElement('a');
            const company = page.querySelector('[data-reporting-print-brand]').content.querySelector('strong')
                .textContent.trim().replace(/[^a-z0-9-]+/gi, '-');
            link.href = url;
            link.download = `Reporting-Structure-${company}-${new Date().toISOString().slice(0, 10)}.pdf`;
            document.body.append(link);
            link.click();
            link.remove();
            setTimeout(() => URL.revokeObjectURL(url), 60000);
            status.textContent = t('PDF downloaded · {0} employees.', count);
        } catch (error) {
            status.textContent = error.message === 'company-logo'
                ? t('The company logo could not be loaded. Check its image in Company setup and try again.')
                : error.message === 'no-data' ? t('No reporting data to print.') : t('The PDF could not be created. Please try again.');
        } finally {
            frame?.remove();
            button.disabled = false;
        }
    });
})();
