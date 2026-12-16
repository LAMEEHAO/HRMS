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
            const leftCutoff = Math.ceil(canvas.width * 0.52);
            let leftLumSum = 0, leftCount = 0;

            for (let y = 0; y < canvas.height; y++) {
                for (let x = 0; x < leftCutoff; x++) {
                    const i = (y * canvas.width + x) * 4;
                    const alpha = pixels[i + 3] / 255;
                    const r = pixels[i] * alpha + 255 * (1 - alpha);
                    const g = pixels[i + 1] * alpha + 255 * (1 - alpha);
                    const b = pixels[i + 2] * alpha + 255 * (1 - alpha);
                    leftLumSum += 0.299 * r + 0.587 * g + 0.114 * b;
                    leftCount++;
                }
            }

            const leftAvgLum = leftCount > 0 ? leftLumSum / leftCount : 0;
            card.classList.remove("has-light-graphic");
            card.classList.toggle("has-light-scrim", leftAvgLum >= 155);
        } catch {
            card.classList.remove("has-light-graphic", "has-light-scrim");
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
