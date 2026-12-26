(() => {
    const root = document.querySelector('.seller-profile-wizard');
    if (!root) return;

    const order = ['info', 'links', 'samples'];
    const sections = () => Array.from(root.querySelectorAll('[data-wizard-step]'));
    const stepButtons = Array.from(root.querySelectorAll('[data-wizard-target]'));
    const previous = root.querySelector('[data-wizard-prev]');
    const next = root.querySelector('[data-wizard-next]');
    const save = root.querySelector('[data-wizard-save]');
    const openSubmit = root.querySelector('[data-wizard-submit]');
    const form = document.getElementById('seller-profile-form');
    const submitFlag = document.getElementById('SubmitForReview');
    const confirm = document.getElementById('sellerSubmitReviewConfirm');
    const modal = window.jQuery ? window.jQuery('#sellerSubmitReviewModal') : null;
    let current = root.dataset.initialStep;

    if (!order.includes(current)) current = 'info';

    function setStep(step, moveFocus = true) {
        if (!order.includes(step)) step = 'info';
        current = step;
        root.dataset.wizardReady = 'true';

        sections().forEach(section => {
            section.hidden = section.dataset.wizardStep !== step;
        });

        stepButtons.forEach(button => {
            if (button.dataset.wizardTarget === step)
                button.setAttribute('aria-current', 'step');
            else
                button.removeAttribute('aria-current');
        });

        previous.hidden = step === 'info';
        next.hidden = step === 'samples';

        const heading = sections().find(section => section.dataset.wizardStep === step)?.querySelector('h2');
        if (heading && moveFocus) {
            heading.tabIndex = -1;
            heading.focus({ preventScroll: true });
            root.scrollIntoView({ block: 'start' });
        }
    }

    stepButtons.forEach(button => {
        button.addEventListener('click', () => setStep(button.dataset.wizardTarget));
    });

    previous?.addEventListener('click', () => setStep(order[order.indexOf(current) - 1]));
    next?.addEventListener('click', () => setStep(order[order.indexOf(current) + 1]));

    function submitReview() {
        modal?.modal('hide');
        void window.sellerProfileSubmit?.submit(true);
    }

    openSubmit?.addEventListener('click', () => {
        if (!form || !submitFlag) return;
        submitFlag.value = 'false';
        if (modal) modal.modal('show');
        else if (window.confirm('آیا می‌خواهی پرونده را برای بررسی پشتیبانی ارسال کنی؟')) submitReview();
    });

    confirm?.addEventListener('click', () => {
        if (!form || !submitFlag || confirm.disabled) return;
        submitReview();
    });

    if (save && form && submitFlag) {
        const saveModal = window.jQuery?.('#sellerSaveChangesModal');
        const confirmSave = document.getElementById('sellerSaveChangesConfirm');

        function submitSave() {
            saveModal?.modal('hide');
            void window.sellerProfileSubmit?.submit(false);
        }

        save.addEventListener('click', () => {
            if (saveModal && typeof saveModal.modal === 'function')
                saveModal.modal('show');
            else if (window.confirm('آیا می‌خواهی تغییرات اطلاعات و مدارک فروشگاه را ذخیره کنی؟'))
                submitSave();
        });
        confirmSave?.addEventListener('click', submitSave);
    }

    setStep(current, false);
    form?.querySelector('.input-validation-error')?.focus();

    window.sellerWizard = {
        setStep,
        get currentStep() { return current; }
    };
})();
