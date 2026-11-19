(() => {
    if(window.hrmsRecruitmentArchiveBound)return;window.hrmsRecruitmentArchiveBound=true;
    document.addEventListener('submit',event=>{
        const form=event.target;if(!form.matches('[data-archive-confirm]'))return;
        const restoring=form.querySelector('[name=restore]')?.value==='true';
        if(!window.confirm(restoring?t('Restore only the selected records? Documents, history and linked employees will be retained.'):t('Archive only the selected records? Documents, history and linked employees will be retained.')))event.preventDefault();
    });
    document.addEventListener('change',event=>{
        if(event.target.matches('input[form="recruitment-bulk-archive"]') && event.target.checked
            && document.querySelectorAll('input[form="recruitment-bulk-archive"]:checked').length>50){
            event.target.checked=false;
            const message=t('Select up to 50 records per archive or restore request.');
            if(window.hrmsToast)window.hrmsToast.show({type:'warning',message});else window.alert(message);
            return;
        }
        if(!event.target.matches('[data-archive-select-all]'))return;
        document.querySelectorAll('input[form="recruitment-bulk-archive"]:not(:disabled)').forEach((input,index)=>{input.checked=event.target.checked&&index<50;});
    });
})();
