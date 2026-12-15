/*
 * Free gift pickers — one for each promotion, under its free gift items after the last product that counts
 * toward the promotion, opened and closed by the button above it. A picker is open by default and stays closed once the customer closes it. Removing a
 * gift from the cart opens the picker of its promotion, so the customer sees the gift they can
 * choose again. A picker where adding a gift failed always opens (data-gift-offer-open).
 *
 * The closed pickers are remembered by promotion in session storage: a background cart update
 * replaces the markup, so the script binds again on the cart:updated event qtyStepper.js
 * dispatches, and a reload keeps them closed too.
 *
 * Changing the variant of a gift in the cart submits its form through the form's own submit button,
 * so qtyStepper.js sends it as a background update and puts focus back on the select. The line is
 * keyed by its variant, so the focus key switches to the picked variant first. Without JavaScript
 * that button stays visible and submits the form normally.
 */
(function () {
    "use strict";

    const COLLAPSED_CLASS = "cart-gift-offer--collapsed";
    const STORAGE_KEY = "DancingGoat_CollapsedGiftOffers";

    function readCollapsedOffers() {
        try {
            return new Set(JSON.parse(window.sessionStorage.getItem(STORAGE_KEY) || "[]"));
        } catch {
            return new Set();
        }
    }

    const collapsedOffers = readCollapsedOffers();

    function setCollapsed(key, collapsed) {
        if (collapsed) {
            collapsedOffers.add(key);
        } else {
            collapsedOffers.delete(key);
        }

        try {
            window.sessionStorage.setItem(STORAGE_KEY, JSON.stringify([...collapsedOffers]));
        } catch {
            // Without session storage the pickers are remembered until the next page load only.
        }
    }

    function initGiftOffers() {
        document.querySelectorAll("[data-gift-variant-submit]").forEach((submitter) => {
            submitter.hidden = true;
        });

        document.querySelectorAll("[data-gift-offer]").forEach((offer) => {
            const toggle = offer.querySelector("[data-gift-toggle]");
            if (!toggle || toggle.dataset.giftToggleInitialized) {
                return;
            }
            toggle.dataset.giftToggleInitialized = "true";

            const key = offer.dataset.giftOffer;

            const setExpanded = (expanded) => {
                offer.classList.toggle(COLLAPSED_CLASS, !expanded);
                toggle.setAttribute("aria-expanded", String(expanded));
                setCollapsed(key, !expanded);
            };

            setExpanded(offer.dataset.giftOfferOpen === "true" || !collapsedOffers.has(key));

            toggle.addEventListener("click", () => {
                setExpanded(offer.classList.contains(COLLAPSED_CLASS));
            });
        });
    }

    document.addEventListener("click", (event) => {
        const removeButton = event.target instanceof Element ? event.target.closest("[data-gift-remove]") : null;
        if (removeButton) {
            setCollapsed(removeButton.dataset.giftRemove, false);
        }
    });

    document.addEventListener("change", (event) => {
        const select = event.target;
        if (!(select instanceof HTMLSelectElement) || !select.matches("[data-gift-variant-select]")) {
            return;
        }

        const submitter = select.form?.querySelector("[data-gift-variant-submit]");
        if (submitter) {
            // The variant is part of the line's key, so focus goes to the select of the line with the picked variant.
            submitter.dataset.cartFocus = `${select.dataset.giftVariantSelect}-${select.value}`;
            select.form.requestSubmit(submitter);
        }
    });

    document.addEventListener("cart:updated", initGiftOffers);

    initGiftOffers();
})();
