(function () {
  const shell = document.getElementById("app-shell");
  const closeBtn = document.getElementById("sb-close");
  const toggle = document.getElementById("sidebar-toggle");
  const backdrop = document.getElementById("sidebar-backdrop");

  function isMobile() {
    return window.matchMedia("(max-width: 767px)").matches;
  }

  function setOpen(open) {
    if (!shell) return;
    shell.classList.toggle("sidebar-hidden", !open);
    if (toggle) {
      toggle.setAttribute("aria-label", open ? "Collapse sidebar" : "Expand sidebar");
      toggle.setAttribute("title", open ? "Collapse sidebar" : "Expand sidebar");
    }
    if (closeBtn) {
      closeBtn.setAttribute("aria-label", open ? "Collapse sidebar" : "Expand sidebar");
      closeBtn.setAttribute("title", open ? "Collapse sidebar" : "Expand sidebar");
    }
    if (backdrop) backdrop.hidden = !open || !isMobile();
    try { localStorage.setItem("hqhrms-sidebar", open ? "1" : "0"); } catch {}
  }

  if (shell) {
    const saved = localStorage.getItem("hqhrms-sidebar");
    setOpen(isMobile() ? false : saved !== "0");
  }
  closeBtn && closeBtn.addEventListener("click", () => setOpen(shell && shell.classList.contains("sidebar-hidden")));
  backdrop && backdrop.addEventListener("click", () => setOpen(false));
  toggle && toggle.addEventListener("click", () => {
    setOpen(!shell || shell.classList.contains("sidebar-hidden"));
  });
  window.addEventListener("resize", () => {
    if (!shell) return;
    if (isMobile()) setOpen(false);
    else {
      const saved = localStorage.getItem("hqhrms-sidebar");
      setOpen(saved !== "0");
    }
  });

  const toast = document.getElementById("toast");
  if (toast) {
    setTimeout(() => toast.classList.add("show"), 20);
    setTimeout(() => toast.classList.remove("show"), 2800);
  }

  function bindPasswordToggle(btn) {
    const wrap = btn.closest(".password-wrapper");
    const input = (wrap && wrap.querySelector("input[type='password'], input[type='text']")) || document.getElementById("Password");
    if (!input) return;

    const eyeOpen = btn.querySelector(".eye-open");
    const eyeSlash = btn.querySelector(".eye-slash");

    function sync() {
      const visible = input.type === "text";
      btn.classList.toggle("is-visible", visible);
      btn.setAttribute("aria-label", visible ? "Hide password" : "Show password");
      btn.setAttribute("aria-pressed", String(visible));

      if (eyeOpen) {
        if (visible) eyeOpen.removeAttribute("hidden");
        else eyeOpen.setAttribute("hidden", "hidden");
      }

      if (eyeSlash) {
        if (visible) eyeSlash.setAttribute("hidden", "hidden");
        else eyeSlash.removeAttribute("hidden");
      }
    }

    btn.addEventListener("click", () => {
      input.type = input.type === "password" ? "text" : "password";
      sync();
    });

    sync();
  }

  document.querySelectorAll("[data-toggle-password]").forEach(bindPasswordToggle);
})();
