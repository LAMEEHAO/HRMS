(() => {
    const setupCarousel = () => {
        const carousel = document.querySelector("[data-brand-carousel]");
        if (!carousel) return;

        const slides = [...carousel.querySelectorAll("[data-carousel-slide]")];
        const dots = [...carousel.querySelectorAll("[data-carousel-dot]")];
        const status = carousel.querySelector("[data-carousel-status]");
        const reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
        let currentIndex = 0;
        let timerId;

        const showSlide = (index) => {
            currentIndex = (index + slides.length) % slides.length;
            slides.forEach((slide, slideIndex) => {
                const isCurrent = slideIndex === currentIndex;
                slide.classList.toggle("is-current", isCurrent);
                slide.setAttribute("aria-hidden", (!isCurrent).toString());
            });
            dots.forEach((dot, dotIndex) => {
                const isCurrent = dotIndex === currentIndex;
                dot.classList.toggle("current", isCurrent);
                dot.setAttribute("aria-selected", isCurrent.toString());
            });
            if (status) status.textContent = t('Slide {0} of {1}', currentIndex + 1, slides.length);
        };

        const scheduleNext = () => {
            window.clearTimeout(timerId);
            if (reduceMotion || document.hidden) return;
            timerId = window.setTimeout(() => {
                showSlide(currentIndex + 1);
                scheduleNext();
            }, 5000);
        };

        dots.forEach((dot, index) => {
            dot.addEventListener("click", () => {
                showSlide(index);
                scheduleNext();
            });
        });

        document.addEventListener("visibilitychange", scheduleNext);
        showSlide(0);
        scheduleNext();
    };

    const setupPasswordToggles = () => {
        document.querySelectorAll("[data-password-toggle]").forEach((button) => {
            button.addEventListener("click", () => {
                const field = button.closest(".password-field");
                const input = field?.querySelector("input");
                if (!input) return;

                const show = input.type === "password";
                input.type = show ? "text" : "password";
                button.setAttribute("aria-pressed", show.toString());
                button.setAttribute("aria-label", show ? t('Hide password') : t('Show password'));
                button.querySelector(".icon-eye")?.toggleAttribute("hidden", !show);
                button.querySelector(".icon-eye-off")?.toggleAttribute("hidden", show);
            });
        });
    };

    const setupProgress = () => {
        const progress = document.querySelector("[data-login-progress]");
        const email = document.querySelector("[data-email-input]");
        const password = document.querySelector("[data-password-input]");
        if (!progress || !email || !password) return;

        const form = document.querySelector("[data-login-form]");
        const submitButton = document.querySelector("[data-sign-in-button]");
        const successState = document.querySelector("[data-login-success]");
        const node1 = progress.querySelector('[data-progress-node="1"]');
        const node2 = progress.querySelector('[data-progress-node="2"]');
        const line2 = progress.querySelector('[data-progress-line="2"]');
        const line3 = progress.querySelector('[data-progress-line="3"]');

        const showMessage = (message) => {
            let alert = form?.querySelector("[data-login-alert]");
            if (!message) {
                alert?.remove();
                return;
            }

            if (!alert) {
                alert = document.createElement("div");
                alert.className = "alert alert-error";
                alert.dataset.loginAlert = "";
                alert.setAttribute("role", "alert");
                form?.prepend(alert);
            }
            alert.textContent = message;
        };

        const showStep = (step, isGoal = false) => {
            progress.dataset.step = step.toString();
            node1?.classList.toggle("is-complete", step > 1);
            node2?.classList.toggle("is-complete", step > 2);
            line2?.classList.toggle("is-complete", step >= 2);
            line3?.classList.toggle("is-complete", step >= 3);
            progress.classList.toggle("is-goal", isGoal);
            progress.setAttribute("aria-label", t('Login completion: step {0} of {1}', step, 3));
        };

        const update = () => {
            const emailReady = email.value.trim().length > 0 && email.validity.valid;
            const credentialsReady = emailReady && password.value.length > 0;

            // Step 2 represents completed credentials. Step 3 is reserved for a
            // successful server-side authentication response.
            showStep(credentialsReady ? 2 : 1);
        };

        if (successState) {
            showStep(3, true);
            email.disabled = true;
            password.disabled = true;

            if (submitButton) {
                submitButton.textContent = t('Signed In') + " \u2713";
                submitButton.classList.add("is-success");
                submitButton.disabled = true;
            }

            const redirectUrl = successState.dataset.redirectUrl;
            if (redirectUrl) {
                const destination = new URL(redirectUrl, window.location.origin);
                if (destination.origin === window.location.origin) {
                    const delay = window.matchMedia("(prefers-reduced-motion: reduce)").matches ? 250 : 1050;
                    window.setTimeout(() => window.location.assign(destination.href), delay);
                }
            }
            return;
        }

        email.addEventListener("input", update);
        password.addEventListener("input", update);
        form?.addEventListener("submit", async (event) => {
            if (!window.fetch || !form.checkValidity()) return;

            event.preventDefault();
            showMessage("");
            if (submitButton) {
                submitButton.textContent = t('Signing In…');
                submitButton.disabled = true;
            }

            try {
                const response = await window.fetch(form.action || window.location.href, {
                    method: "POST",
                    body: new FormData(form),
                    credentials: "same-origin",
                    headers: {
                        Accept: "application/json",
                        "X-Requested-With": "XMLHttpRequest"
                    }
                });
                const payload = await response.json();

                if (!response.ok || !payload.succeeded) {
                    showMessage(payload.message || t('Invalid email address or password.'));
                    update();
                    return;
                }

                showStep(3, true);
                email.disabled = true;
                password.disabled = true;
                if (submitButton) {
                    submitButton.textContent = t('Signed In') + " \u2713";
                    submitButton.classList.add("is-success");
                }

                const destination = new URL(payload.redirectUrl || "/Dashboard", window.location.origin);
                if (destination.origin === window.location.origin) {
                    const delay = window.matchMedia("(prefers-reduced-motion: reduce)").matches ? 250 : 1050;
                    window.setTimeout(() => window.location.assign(destination.href), delay);
                }
            } catch {
                showMessage(t('Sign in could not be completed. Please try again.'));
                update();
            } finally {
                if (submitButton && !submitButton.classList.contains("is-success")) {
                    submitButton.textContent = t('Sign In');
                    submitButton.disabled = false;
                }
            }
        });
        update();
    };

    setupCarousel();
    setupPasswordToggles();
    setupProgress();
})();
