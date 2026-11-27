// Bootstrap's local bundle handles the responsive navigation.
// Add application JavaScript here only when a later feature needs it.

document.querySelectorAll("[data-print]").forEach((button) => {
    button.addEventListener("click", () => window.print());
});

const copyRecovery = document.querySelector("[data-copy-recovery]");
if (copyRecovery && navigator.clipboard?.writeText) {
    copyRecovery.hidden = false;
    copyRecovery.addEventListener("click", async () => {
        const status = document.getElementById("copy-recovery-status");
        try {
            await navigator.clipboard.writeText(document.getElementById("recovery-code").textContent.trim());
            status.textContent = "Recovery code copied.";
        } catch {
            status.textContent = "Select the recovery code above and copy it manually.";
        }
    });
}
