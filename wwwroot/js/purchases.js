(() => {
    const form = document.querySelector("[data-purchase-form]");
    if (!form) return;

    const linesHost = form.querySelector("[data-lines]");
    const template = document.getElementById("purchaseLineTemplate");
    const totalOutput = form.querySelector("[data-purchase-total]");
    const currency = new Intl.NumberFormat(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });

    const recalculate = () => {
        let total = 0;
        linesHost.querySelectorAll("[data-purchase-line]").forEach(row => {
            const quantity = Number(row.querySelector("[data-quantity]").value) || 0;
            const unitCost = Number(row.querySelector("[data-unit-cost]").value) || 0;
            const lineTotal = quantity * unitCost;
            row.querySelector("[data-line-total]").textContent = currency.format(lineTotal);
            total += lineTotal;
        });
        totalOutput.textContent = currency.format(total);
    };

    const reindex = () => {
        linesHost.querySelectorAll("[data-purchase-line]").forEach((row, index) => {
            const fields = [
                ["[data-product]", "ProductId"],
                ["[data-quantity]", "Quantity"],
                ["[data-unit-cost]", "UnitCost"],
                ["[data-batch]", "BatchNumber"],
                ["[data-expiry]", "ExpiryDate"]
            ];
            fields.forEach(([selector, field]) => {
                const input = row.querySelector(selector);
                if (!input) return;
                input.name = `Lines[${index}].${field}`;
                input.id = `Lines_${index}__${field}`;
            });
        });
        recalculate();
    };

    form.addEventListener("input", event => {
        if (event.target.matches("[data-quantity], [data-unit-cost]")) recalculate();
    });

    form.addEventListener("click", event => {
        if (event.target.closest("[data-add-line]")) {
            const fragment = template.content.cloneNode(true);
            linesHost.appendChild(fragment);
            reindex();
        }
        if (event.target.closest("[data-remove-line]")) {
            const rows = linesHost.querySelectorAll("[data-purchase-line]");
            if (rows.length > 1) {
                event.target.closest("[data-purchase-line]").remove();
                reindex();
            }
        }
    });

    reindex();
})();
