// wwwroot/js/bcl-modal.js
export function initialize() {
    return {
        saveFocus: () => {
            const activeElement = document.activeElement;
            return activeElement ? activeElement.id : null;
        },
        restoreFocus: (elementId) => {
            if (elementId) {
                const element = document.getElementById(elementId);
                if (element) {
                    element.focus();
                }
            }
        }
    };
}
