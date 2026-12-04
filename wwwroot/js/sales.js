(() => {
    const form = document.querySelector("[data-sale-form]");
    if (!form) return;

    const linesHost = form.querySelector("[data-lines]");
    const template = document.getElementById("saleLineTemplate");
    const totalOutput = form.querySelector("[data-sale-total]");
    const currency = new Intl.NumberFormat(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });

    const updateBatchOptions = row => {
        const productId = row.querySelector("[data-product]").value;
        const batchSelect = row.querySelector("[data-batch]");
        const currentBatch = batchSelect.value;
        Array.from(batchSelect.options).forEach(option => {
            if (!option.value) return;
            const matchesProduct = option.dataset.productId === productId;
            option.hidden = !matchesProduct;
            option.disabled = !matchesProduct;
            if (!matchesProduct && option.value === currentBatch) batchSelect.value = "";
        });
        updateAvailable(row);
    };

    const updateAvailable = row => {
        const batchSelect = row.querySelector("[data-batch]");
        const option = batchSelect.selectedOptions[0];
        const available = option?.dataset.available;
        row.querySelector("[data-available-label]").textContent = available
            ? `Available: ${available}`
            : "Available: —";
    };

    const recalculate = () => {
        let total = 0;
        linesHost.querySelectorAll("[data-sale-line]").forEach(row => {
            const quantity = Number(row.querySelector("[data-quantity]").value) || 0;
            const price = Number(row.querySelector("[data-unit-price]").value) || 0;
            const lineTotal = quantity * price;
            row.querySelector("[data-line-total]").textContent = currency.format(lineTotal);
            total += lineTotal;
        });
        totalOutput.textContent = currency.format(total);
    };

    const reindex = () => {
        linesHost.querySelectorAll("[data-sale-line]").forEach((row, index) => {
            const fields = [
                ["[data-product]", "ProductId"],
                ["[data-batch]", "BatchId"],
                ["[data-quantity]", "Quantity"],
                ["[data-unit-price]", "UnitSalePrice"]
            ];
            fields.forEach(([selector, field]) => {
                const input = row.querySelector(selector);
                if (!input) return;
                input.name = `Lines[${index}].${field}`;
                input.id = `Lines_${index}__${field}`;
            });
            updateBatchOptions(row);
        });
        recalculate();
    };

    form.addEventListener("input", event => {
        if (event.target.matches("[data-quantity], [data-unit-price]")) recalculate();
    });
    form.addEventListener("change", event => {
        const row = event.target.closest("[data-sale-line]");
        if (!row) return;
        if (event.target.matches("[data-product]")) updateBatchOptions(row);
        if (event.target.matches("[data-batch]")) updateAvailable(row);
    });
    form.addEventListener("click", event => {
        if (event.target.closest("[data-add-line]")) {
            linesHost.appendChild(template.content.cloneNode(true));
            reindex();
        }
        if (event.target.closest("[data-remove-line]")) {
            const rows = linesHost.querySelectorAll("[data-sale-line]");
            if (rows.length > 1) {
                event.target.closest("[data-sale-line]").remove();
                reindex();
            }
        }
    });

    reindex();
})();
