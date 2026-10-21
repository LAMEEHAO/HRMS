const { test } = require('node:test');
const assert = require('node:assert/strict');

// Career portal client-side helper logic
function toSlug(text) {
    if (!text || typeof text !== 'string') return '';
    return text
        .trim()
        .toLowerCase()
        .replace(/[^a-z0-9]+/g, '-')
        .replace(/^-+|-+$/g, '');
}

function generateJobSlug(title, vacancyCode) {
    const titleSlug = toSlug(title);
    const codeSlug = toSlug(vacancyCode);
    if (!titleSlug) return codeSlug || 'job';
    if (!codeSlug) return titleSlug;
    return `${titleSlug}-${codeSlug}`;
}

function isValidSlug(slug) {
    if (!slug || typeof slug !== 'string' || slug.length > 150) return false;
    return /^[a-z0-9]+(?:-[a-z0-9]+)*$/.test(slug);
}

function isValidHexColour(hex) {
    if (!hex || typeof hex !== 'string') return false;
    return /^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6})$/.test(hex.trim());
}

function buildCareersFilterUrl(basePath, currentQuery, newParamKey, newParamValue) {
    const params = new URLSearchParams(currentQuery);
    if (newParamValue === null || newParamValue === undefined || newParamValue === '') {
        params.delete(newParamKey);
    } else {
        params.set(newParamKey, newParamValue);
    }
    const qs = params.toString();
    return qs ? `${basePath}?${qs}` : basePath;
}

test('toSlug generates lowercase hyphenated clean ASCII slugs', () => {
    assert.equal(toSlug('Senior Software Engineer'), 'senior-software-engineer');
    assert.equal(toSlug('Product Manager (Fintech)'), 'product-manager-fintech');
    assert.equal(toSlug('HR & Admin / Operations Lead'), 'hr-admin-operations-lead');
    assert.equal(toSlug('   Multiple    Spaces   '), 'multiple-spaces');
    assert.equal(toSlug('---Leading-Trailing---'), 'leading-trailing');
    assert.equal(toSlug(null), '');
    assert.equal(toSlug(''), '');
});

test('generateJobSlug combines title and vacancy code properly', () => {
    assert.equal(generateJobSlug('Software Engineer', 'VAC-2026-001'), 'software-engineer-vac-2026-001');
    assert.equal(generateJobSlug('Lead Designer', 'VAC-09'), 'lead-designer-vac-09');
    assert.equal(generateJobSlug('', 'VAC-001'), 'vac-001');
    assert.equal(generateJobSlug('Only Title', ''), 'only-title');
    assert.equal(generateJobSlug('', ''), 'job');
});

test('isValidSlug accepts valid slugs and rejects invalid formats', () => {
    assert.equal(isValidSlug('software-engineer'), true);
    assert.equal(isValidSlug('job-123'), true);
    assert.equal(isValidSlug('simple'), true);

    assert.equal(isValidSlug('UPPERCASE'), false);
    assert.equal(isValidSlug('double--hyphens'), false);
    assert.equal(isValidSlug('-leading'), false);
    assert.equal(isValidSlug('trailing-'), false);
    assert.equal(isValidSlug('with spaces'), false);
    assert.equal(isValidSlug('special@chars'), false);
    assert.equal(isValidSlug(''), false);
    assert.equal(isValidSlug(null), false);
});

test('isValidHexColour validates hex colour formats', () => {
    assert.equal(isValidHexColour('#0f766e'), true);
    assert.equal(isValidHexColour('#fff'), true);
    assert.equal(isValidHexColour('#FFF'), true);
    assert.equal(isValidHexColour('#123456'), true);

    assert.equal(isValidHexColour('0f766e'), false);
    assert.equal(isValidHexColour('#1234'), false);
    assert.equal(isValidHexColour('#12345'), false);
    assert.equal(isValidHexColour('#gggggg'), false);
    assert.equal(isValidHexColour('teal'), false);
    assert.equal(isValidHexColour(''), false);
    assert.equal(isValidHexColour(null), false);
});

test('buildCareersFilterUrl maintains URL params while toggling filters', () => {
    const base = '/careers';
    let url = buildCareersFilterUrl(base, '', 'department', 'Engineering');
    assert.equal(url, '/careers?department=Engineering');

    url = buildCareersFilterUrl(base, 'department=Engineering', 'location', 'HQ');
    assert.equal(url, '/careers?department=Engineering&location=HQ');

    url = buildCareersFilterUrl(base, 'department=Engineering&location=HQ', 'department', '');
    assert.equal(url, '/careers?location=HQ');
});
