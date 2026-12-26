(() => {
    const form = document.querySelector('[data-seller-profile-submit]');
    if (!form) return;
    const status = form.querySelector('[data-profile-submit-status]');
    const summary = form.querySelector('[data-valmsg-summary]');
    const fields = [...form.querySelectorAll('[data-valmsg-for]')];
    let busy = false;

    function clear() {
        for (const message of fields) {
            message.textContent = '';
            message.classList.remove('field-validation-error');
            message.classList.add('field-validation-valid');
        }
        for (const input of form.querySelectorAll('.input-validation-error')) {
            input.classList.remove('input-validation-error');
            input.removeAttribute('aria-invalid');
        }
        if (summary) {
            summary.replaceChildren();
            summary.classList.remove('validation-summary-errors');
            summary.classList.add('validation-summary-valid');
        }
        status.textContent = '';
    }

    function show(errors) {
        window.sellerWizard?.setStep('info', false);
        const list = document.createElement('ul');
        for (const [key, messages] of Object.entries(errors)) {
            const field = fields.find(x => x.dataset.valmsgFor.toLowerCase() === key.toLowerCase());
            const input = [...form.elements].find(x => x.name?.toLowerCase() === key.toLowerCase());
            if (field) {
                field.textContent = messages.join(' ');
                field.classList.add('field-validation-error');
                field.classList.remove('field-validation-valid');
            }
            if (input) {
                input.classList.add('input-validation-error');
                input.setAttribute('aria-invalid', 'true');
            }
            for (const message of messages) {
                const li = document.createElement('li');
                li.textContent = message;
                list.append(li);
            }
        }
        if (summary) {
            summary.replaceChildren(list);
            summary.classList.remove('validation-summary-valid');
            summary.classList.add('validation-summary-errors');
            summary.focus();
            summary.scrollIntoView({ block: 'center' });
        }
        status.textContent = 'اطلاعات و فایل‌های انتخاب‌شده حفظ شده‌اند. خطاها را اصلاح کنید.';
    }

    function validate() {
        if (busy) return false;
        window.sellerWizard?.setStep('info', false);
        clear();
        const errors = {};
        const code = form.elements.namedItem('NationalCode');
        if (code) {
            code.value = code.value.replace(/[۰-۹]/g, c => String(c.charCodeAt(0) - 0x06F0))
                .replace(/[٠-٩]/g, c => String(c.charCodeAt(0) - 0x0660));
            if (!/^\d{10}$/.test(code.value) || /^0{10}$/.test(code.value))
                errors.NationalCode = ['کد ملی باید دقیقاً ۱۰ رقم معتبر باشد.'];
        }
        for (const name of ['CountryId', 'StateId', 'CityId']) {
            const select = form.elements.namedItem(name);
            if (!select?.value || select.value === '0') errors[name] = ['یک گزینه معتبر انتخاب کنید.'];
        }
        for (const input of form.querySelectorAll('input[type="file"]')) {
            const file = input.files[0];
            if (!file && form.dataset.documentsRequired === 'true')
                errors[input.name] = ['انتخاب این تصویر الزامی است.'];
            else if (file && (file.size === 0 || file.size > 8 * 1024 * 1024))
                errors[input.name] = ['حجم تصویر باید بیشتر از صفر و حداکثر ۸ مگابایت باشد.'];
        }
        // Native + unobtrusive validators cover the other editable fields; server still validates every field.
        const jq = window.jQuery;
        const jqueryValid = !jq?.validator || jq(form).valid();
        if (Object.keys(errors).length) {
            show(errors);
            return false;
        }
        if (!jqueryValid || !form.checkValidity()) {
            form.reportValidity();
            status.textContent = 'خطاهای فرم را اصلاح کنید؛ فایل‌های انتخاب‌شده حفظ شده‌اند.';
            return false;
        }
        return true;
    }

    async function submit(forReview = false) {
        if (!validate()) return;
        busy = true;
        const flag = form.elements.namedItem('SubmitForReview');
        if (flag) flag.value = String(forReview);
        const data = new FormData(form);
        // Freeze edits while the submitted snapshot is in flight so the response cannot discard newer edits.
        const controls = [...form.elements, ...document.querySelectorAll('[data-wizard-submit], [data-wizard-save], #sellerSubmitReviewConfirm, #sellerSaveChangesConfirm')];
        const enabled = controls.filter(x => !x.disabled);
        enabled.forEach(x => x.disabled = true);
        status.textContent = 'در حال ارسال امن اطلاعات…';
        try {
            const response = await fetch(form.action, {
                method: 'POST', body: data, credentials: 'same-origin', cache: 'no-store', redirect: 'error',
                headers: { 'X-Seller-Profile-Request': '1', 'Accept': 'application/json' }
            });
            if (response.status === 422) {
                const result = await response.json();
                show(result.errors);
                return;
            }
            if (!response.ok) {
                show({ '': [response.status === 413 ? 'حجم فایل‌ها بیش از حد مجاز است.' :
                    'ذخیره اطلاعات تأیید نشد. اتصال و وضعیت پرونده را بررسی کنید.'] });
                return;
            }
            const result = await response.json();
            const target = new URL(result.redirectUrl, location.href);
            if (!result.redirectUrl || target.origin !== location.origin) throw new Error('Invalid response');
            location.assign(target.href);
        } catch {
            show({ '': ['نتیجه ارسال مشخص نیست. قبل از تلاش دوباره، وضعیت پرونده را بررسی کنید.'] });
        } finally {
            enabled.forEach(x => x.disabled = false);
            if (flag) flag.value = 'false';
            busy = false;
        }
    }

    window.sellerProfileSubmit = { validate, submit };
    form.addEventListener('submit', event => {
        event.preventDefault();
        event.stopImmediatePropagation();
        // Wizard's explicit confirmation is the only route to review or edit save.
        if (!form.closest('.seller-profile-wizard')) void submit(false);
    }, true);
})();
