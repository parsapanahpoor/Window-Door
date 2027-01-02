(() => {
    'use strict';
    function normalizeDigits(value) { return value.replace(/[۰-۹]/g, c=>String(c.charCodeAt(0)-0x06f0)).replace(/[٠-٩]/g,c=>String(c.charCodeAt(0)-0x0660)).replace(/٫/g,'.'); }
    function normalizeSearch(value) { return normalizeDigits(value).replace(/[يى]/g,'ی').replace(/ك/g,'ک').trim().toLocaleLowerCase('fa'); }
    function format(value) { return new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 0 }).format(value); }
    // Integer basis points keep the preview identical to server positive-decimal/whole-rial rounding.
    function preview(baseText, percentText) {
        if (!/^[0-9]+$/.test(baseText || '') || !/^[0-9]+(?:\.[0-9]{1,2})?$/.test(percentText || '')) return null;
        const [whole, fraction=''] = percentText.split('.');
        const basis = Number(whole) * 100 + Number((fraction+'00').slice(0,2));
        if (basis > 100000 || Number(baseText) < 1 || Number(baseText) > 2147483647) return null;
        const value = Math.floor((Number(baseText) * (10000+basis) + 5000) / 10000);
        return value <= 2147483647 ? value : null;
    }
    function init() {
        document.querySelectorAll('[data-pct-number]').forEach(input=>{
            if(input.dataset.pctNumericReady)return;input.dataset.pctNumericReady='true';
            const validate=()=>{
                const old=input.value, value=normalizeDigits(old);
                if(value!==old){const position=input.selectionStart;input.value=value;if(position!==null)input.setSelectionRange(position,position);}
                const valid=input.value===''|| (input.dataset.pctNumber==='percent'
                    ? /^[0-9]+(?:\.[0-9]{1,2})?$/.test(input.value)&&Number(input.value)<=1000
                    : /^[0-9]+$/.test(input.value)&&Number(input.value)>=1&&Number(input.value)<=2147483647);
                input.setCustomValidity(valid?'':'عدد معتبر وارد کنید.');
            };
            input.addEventListener('input',validate);validate();
        });
        document.querySelectorAll('[data-pct-mode-form]').forEach(form => {
            if (form.dataset.pctReady) return;
            form.dataset.pctReady='true';
            const select=form.querySelector('select[name=mode]'), wrap=form.querySelector('[data-pct-percent-field]'), input=form.querySelector('input[name=percentage]'), out=form.querySelector('[data-pct-example]');
            const choiceField=form.querySelector('[data-pct-choice-field]');
            if(choiceField && form.querySelector('[data-pct-choice]')) choiceField.hidden=true;
            const submit=form.querySelector('button[type=submit]');
            const refresh=()=>{
                const automatic=select.value==='Percentage';
                if(submit) submit.disabled=!select.value;
                wrap.hidden=!automatic;
                input.disabled=!automatic;
                input.required=automatic;
                form.querySelectorAll('[data-pct-choice]').forEach(tile=>{const selected=String(tile.dataset.pctChoice===select.value);tile.dataset.selected=selected;tile.setAttribute('aria-pressed',selected);});
                const value=preview('100000',input.value);
                if(out) out.textContent=value===null?'درصد معتبر وارد کنید.': 'نمونه: قطعه ۱۰۰٬۰۰۰ ریالی ← '+format(value)+' ریال';
            };
            select.addEventListener('change',refresh); input.addEventListener('input',refresh);
            form.querySelectorAll('[data-pct-choice]').forEach(tile=>tile.addEventListener('click',()=>{select.value=tile.dataset.pctChoice;refresh();}));
            refresh();
        });
        document.querySelectorAll('[data-pct-rate-filter]').forEach(list=>{
            if(list.dataset.pctReady)return; list.dataset.pctReady='true';
            const root=list.closest('.pct-ui'), search=root.querySelector('[data-pct-search]'), buttons=root.querySelectorAll('[data-pct-filter]');
            const rows=list.querySelectorAll('[data-pct-rate]'); let filter='all';
            const empty=root.querySelector('[data-pct-empty]');
            const refresh=()=>{ let count=0; const q=normalizeSearch(search?.value||'');
                rows.forEach(row=>{ const match=(!q||normalizeSearch(row.dataset.pctName).includes(q))&&
                    (filter==='all'||filter==='missing'&&row.dataset.missing==='true'||filter==='override'&&row.dataset.override==='true');
                    row.hidden=!match;if(match)count++;});
                if(empty)empty.hidden=count!==0;
                buttons.forEach(b=>b.setAttribute('aria-pressed',String(b.dataset.pctFilter===filter)));
            };
            search?.addEventListener('input',refresh);buttons.forEach(b=>b.addEventListener('click',()=>{filter=b.dataset.pctFilter;refresh();}));refresh();
        });
        document.querySelectorAll('[data-pct-special-form]').forEach(form=>{
            const input=form.querySelector('input[name=special]'), out=form.querySelector('[data-pct-special-preview]');
            if(!input||!out||form.dataset.pctReady)return;form.dataset.pctReady='true';
            input.addEventListener('input',()=>{
                const value=preview(form.dataset.reference,input.value);
                out.textContent=value===null?'در صورت ثبت نرخ مرجع و درصد معتبر، قیمت محاسبه می‌شود.':
                    (form.dataset.manual==='true'?'بعد از بازگشت به محاسبه درصدی: ':'پیش‌نمایش قیمت: ')+format(value)+' ریال';
            });
        });
        document.querySelectorAll('dialog[data-pct-first]').forEach(dialog=>{
            if(dialog.dataset.pctReady)return;dialog.dataset.pctReady='true';
            if(typeof dialog.showModal==='function')dialog.showModal();else dialog.setAttribute('open','');
            dialog.querySelector('[data-pct-close]')?.addEventListener('click',()=>{if(typeof dialog.close==='function')dialog.close();else dialog.removeAttribute('open');});
        });
        document.querySelectorAll('[data-pct-admin-search]').forEach(input=>{
            if(input.dataset.pctReady)return;input.dataset.pctReady='true';
            const root=input.closest('.pct-ui'),rows=root.querySelectorAll('[data-pct-reference-row]');
            const incomplete=root.querySelector('[data-pct-only-missing]');
            const refresh=()=>{const q=normalizeSearch(input.value);
                rows.forEach(row=>{row.hidden=!(normalizeSearch(row.dataset.pctName).includes(q)&&(!incomplete.checked||row.dataset.missing==='true'));});
            };input.addEventListener('input',refresh);incomplete.addEventListener('change',refresh);
        });
    }
    if(document.readyState==='loading')document.addEventListener('DOMContentLoaded',init,{once:true});else init();
})();
