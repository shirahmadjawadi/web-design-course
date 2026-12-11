(() => {
    // Delegation also covers static account forms replaced by enhanced navigation.
    document.addEventListener("click", event => {
        const button = event.target.closest("button[data-password-visibility]");
        if (!button) return;
        const input = document.getElementById(button.getAttribute("aria-controls"));
        if (!(input instanceof HTMLInputElement) || input.form !== button.form ||
            (input.type !== "password" && input.type !== "text")) return;

        const visible = input.type === "password";
        input.type = visible ? "text" : "password";
        const label = visible ? button.dataset.hideLabel : button.dataset.showLabel;
        button.setAttribute("aria-pressed", String(visible));
        button.setAttribute("aria-label", label);
        button.textContent = label;
    });
})();
