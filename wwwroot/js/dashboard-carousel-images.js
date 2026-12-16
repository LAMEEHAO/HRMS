(() => {
    const selector = ".hero-carousel-slide .hero-carousel-img";
    const inspected = new WeakMap();

    function inspect(image) {
        const card = image.closest(".hero-carousel-slide");
        const source = image.currentSrc || image.src;
        if (!card || !image.complete || !image.naturalWidth || inspected.get(image) === source) return;
        inspected.set(image, source);

        const canvas = document.createElement("canvas");
        canvas.width = 48;
        canvas.height = 32;
        const context = canvas.getContext("2d");
        if (!context) return;
        try {
            context.drawImage(image, 0, 0, canvas.width, canvas.height);
            const pixels = context.getImageData(0, 0, canvas.width, canvas.height).data;
            let light = 0, lightEdges = 0, edges = 0;
            for (let y = 0; y < canvas.height; y++) {
                for (let x = 0; x < canvas.width; x++) {
                    const i = (y * canvas.width + x) * 4;
                    const low = Math.min(pixels[i], pixels[i + 1], pixels[i + 2]);
                    const high = Math.max(pixels[i], pixels[i + 1], pixels[i + 2]);
                    const isLightBackground = pixels[i + 3] <= 24 || (low >= 230 && high - low <= 20);
                    if (isLightBackground) light++;
                    if (x === 0 || y === 0 || x === canvas.width - 1 || y === canvas.height - 1) {
                        edges++;
                        if (isLightBackground) lightEdges++;
                    }
                }
            }
            card.classList.toggle("has-light-graphic", light >= canvas.width * canvas.height * 0.65 && lightEdges >= edges * 0.85);
        } catch {
            card.classList.remove("has-light-graphic");
        }
    }

    function scan() {
        document.querySelectorAll(selector).forEach(inspect);
    }

    document.addEventListener("load", event => {
        if (event.target instanceof HTMLImageElement && event.target.matches(selector)) inspect(event.target);
    }, true);
    document.addEventListener("hrms:page-ready", scan);
    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", scan);
    else scan();
})();
