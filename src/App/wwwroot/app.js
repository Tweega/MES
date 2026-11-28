// Live telemetry widgets: poll the simulated device, show the reading, let the
// operator capture it, or fall back to manual entry when telemetry is unavailable.
(function () {
  "use strict";

  const POLL_MS = 500;

  function initWidget(el) {
    const channel = el.dataset.channel;
    const scenario = el.dataset.scenario;
    const unit = el.dataset.unit;
    const min = el.dataset.min === "" ? null : parseFloat(el.dataset.min);
    const max = el.dataset.max === "" ? null : parseFloat(el.dataset.max);

    const valueEl = el.querySelector(".rd-value");
    const stateEl = el.querySelector(".rd-state");
    const captureBtn = el.querySelector(".capture");
    const resetBtn = el.querySelector(".reset");
    const manualBtn = el.querySelector(".manual-toggle");
    const manualBox = el.querySelector(".rd-manual");
    const manualInput = el.querySelector(".manual-value");
    const hiddenValue = el.querySelector(".rd-hidden-value");
    const hiddenSrc = el.querySelector(".rd-hidden-src");
    const recorded = el.querySelector(".rd-recorded");
    const srcLabel = el.querySelector(".rd-src");
    const devPanel = el.querySelector(".rd-deviation");
    const devCheck = devPanel && devPanel.querySelector('input[type="checkbox"]');

    let last = null;
    let resetPending = false;

    function inSpec(v) {
      return (min === null || v >= min) && (max === null || v <= max);
    }

    function setRecorded(text, src) {
      hiddenValue.value = text;
      hiddenSrc.value = src;
      recorded.textContent = text === "" ? "nothing yet" : text + " " + unit;
      srcLabel.textContent = src ? " (" + src + ")" : "";
      el.classList.toggle("captured", text !== "");
      const v = parseFloat(text);
      const oos = text !== "" && !isNaN(v) && !inSpec(v);
      el.classList.toggle("oos", oos);
      // offer the deviation route only while the recorded value is out of specification
      if (devPanel) {
        devPanel.hidden = !oos;
        if (!oos && devCheck) devCheck.checked = false;
      }
    }

    async function poll() {
      try {
        const url = "/api/telemetry/" + encodeURIComponent(channel) +
          "?s=" + encodeURIComponent(scenario) + (resetPending ? "&reset=1" : "");
        resetPending = false;
        const res = await fetch(url, { cache: "no-store" });
        last = await res.json();
      } catch (e) {
        last = { status: "offline" };
      }
      render();
    }

    function render() {
      el.classList.remove("live-ok", "live-bad", "offline", "settling");
      if (!last || last.status !== "ok") {
        valueEl.textContent = "—";
        stateEl.textContent = "NO SIGNAL — use manual entry";
        el.classList.add("offline");
        captureBtn.disabled = true;
        return;
      }
      valueEl.textContent = last.display;
      if (!last.stable) {
        stateEl.textContent = "settling…";
        el.classList.add("settling");
        captureBtn.disabled = true;
      } else {
        const ok = inSpec(last.value);
        stateEl.textContent = ok ? "stable · in spec" : "stable · OUT OF SPEC";
        el.classList.add(ok ? "live-ok" : "live-bad");
        captureBtn.disabled = false;
      }
    }

    captureBtn.addEventListener("click", function () {
      if (last && last.status === "ok" && last.stable) {
        manualBox.hidden = true;
        setRecorded(last.display, "auto");
      }
    });

    resetBtn.addEventListener("click", function () {
      resetPending = true;
      setRecorded("", "");
    });

    manualBtn.addEventListener("click", function () {
      manualBox.hidden = !manualBox.hidden;
      if (!manualBox.hidden) {
        manualInput.focus();
        if (manualInput.value) setRecorded(manualInput.value.trim(), "manual");
      }
    });

    manualInput.addEventListener("input", function () {
      setRecorded(manualInput.value.trim(), "manual");
    });

    if (hiddenValue.value) setRecorded(hiddenValue.value, hiddenSrc.value);
    poll();
    setInterval(poll, POLL_MS);
  }

  document.querySelectorAll(".reading").forEach(initWidget);
})();

// Booking planner: re-check availability whenever a planning input changes.
(function () {
  "use strict";
  document.querySelectorAll("[data-autosubmit]").forEach(function (el) {
    el.addEventListener("change", function () {
      const form = el.form;
      const check = form && form.querySelector('button[value="check"]');
      if (form && check) form.requestSubmit(check);
    });
  });
})();

// Forms that need an explicit "are you sure?" before submitting.
(function () {
  "use strict";
  document.querySelectorAll("form[data-confirm]").forEach(function (form) {
    form.addEventListener("submit", function (e) {
      if (!window.confirm(form.dataset.confirm)) e.preventDefault();
    });
  });
})();
