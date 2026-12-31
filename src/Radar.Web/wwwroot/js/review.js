const main = document.querySelector("#main");

function updateTime() {
    const time = main.querySelector("[data-updated]");
    if (!time) return;
    const minutes = Math.max(0, Math.floor((Date.now() - Date.parse(time.dateTime)) / 60000));
    time.textContent = minutes < 1 ? "just now" : minutes < 60 ? minutes + " min ago" :
        minutes < 1440 ? Math.floor(minutes / 60) + " hr ago" : time.dataset.updated;
}

updateTime();
if (main.querySelector("[data-updated]")) setInterval(updateTime, 60000);

function closeMenus(event) {
    for (const menu of main.querySelectorAll(".dropdown[open]")) {
        if (!menu.contains(event.target)) menu.open = false;
    }
}

document.addEventListener("click", closeMenus);
document.addEventListener("focusin", closeMenus);
document.addEventListener("keydown", event => {
    if (event.key !== "Escape") return;
    const menu = main.querySelector(".dropdown[open]");
    if (menu) {
        menu.open = false;
        menu.querySelector("summary").focus();
    }
});

function showNotice(notice, nearBottom) {
    notice.classList.add("toast");
    notice.classList.toggle("above", nearBottom && window.innerHeight > 420);
    let timer;
    const dismiss = () => {
        if (!notice.matches(":hover, :focus-within")) notice.remove();
    };
    const schedule = () => {
        clearTimeout(timer);
        timer = setTimeout(dismiss, 8000);
    };
    notice.addEventListener("mouseleave", schedule);
    notice.addEventListener("focusout", schedule);
    schedule();
}

// Reuse the normal POST and its redirect so ranking, filters and Undo stay server-owned.
main.addEventListener("submit", async event => {
    const form = event.target;
    if (!form.matches("[data-review]")) return;
    event.preventDefault();
    if (main.hasAttribute("aria-busy")) return;

    const button = event.submitter;
    const body = new FormData(form, button);
    const action = button?.hasAttribute("formaction") ? button.formAction : form.action;
    const keyboard = button?.matches(":focus-visible");
    const nearBottom = form.getBoundingClientRect().bottom > window.innerHeight - 110;
    const selector = body.has("profileUrl") ? "[data-profile]" : "[data-post]";
    const item = body.get("profileUrl") ?? body.get("postId");
    const index = [...main.querySelectorAll(selector)].indexOf(form.closest(selector));
    main.setAttribute("aria-busy", "true");
    try {
        const response = await fetch(action, { method: "POST", body });
        const url = new URL(response.url);
        if (url.pathname === "/login") {
            location.reload();
            return;
        }
        if (!response.ok || url.pathname !== location.pathname) throw new Error("Unexpected review response");

        const next = new DOMParser().parseFromString(await response.text(), "text/html").querySelector("#main");
        if (!next) throw new Error("Missing review content");

        for (const open of main.querySelectorAll("[data-post] details[open]")) {
            const id = CSS.escape(open.closest("[data-post]").dataset.post);
            const question = next.querySelector(`[data-post="${id}"] details`);
            if (question) question.open = true;
        }

        const scroll = window.scrollY;
        const notice = next.querySelector("[data-feedback]");
        if (notice) showNotice(notice, nearBottom);
        main.replaceChildren(...next.childNodes);
        history.replaceState(history.state, "", url.pathname + url.search);
        updateTime();
        window.scrollTo(0, scroll);
        if (keyboard) {
            const cards = [...main.querySelectorAll(selector)];
            const card = cards.find(el => (el.dataset.profile ?? el.dataset.post) === item) ??
                cards[Math.min(index, cards.length - 1)];
            const target = notice?.querySelector("button") ?? card?.querySelector("button") ?? main.querySelector("h1");
            if (target.matches("h1")) target.tabIndex = -1;
            target.focus({ preventScroll: true });
        }
    } catch {
        main.querySelector(".toast")?.remove();
        const error = document.createElement("p");
        error.className = "review-notice toast";
        error.setAttribute("role", "alert");
        error.textContent = "Couldn’t confirm this action. Refresh to check your review.";
        main.append(error);
        showNotice(error, nearBottom);
    } finally {
        main.removeAttribute("aria-busy");
    }
});
