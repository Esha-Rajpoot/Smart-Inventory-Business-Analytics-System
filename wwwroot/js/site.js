(() => {
    const shell = document.querySelector('.app-shell');
    const toggle = document.querySelector('[data-sidebar-toggle]');

    if (!shell || !toggle) return;

    const closeSidebar = () => {
        shell.classList.remove('sidebar-open');
        toggle.setAttribute('aria-expanded', 'false');
    };

    toggle.addEventListener('click', () => {
        const isOpen = shell.classList.toggle('sidebar-open');
        toggle.setAttribute('aria-expanded', String(isOpen));
    });

    document.querySelectorAll('[data-sidebar-close], .side-link').forEach((element) => {
        element.addEventListener('click', closeSidebar);
    });

    document.addEventListener('keydown', (event) => {
        if (event.key === 'Escape') closeSidebar();
    });
})();
