(()=>{
    const tree=document.querySelector('.reporting-tree');if(!tree||tree.dataset.ready)return;tree.dataset.ready='true';
    const rows=Array.from(tree.children);
    // Build real parent/child branches from IDs, never from adjacent filtered rows.
    const byId=new Map(rows.map(row=>[row.dataset.personId,row]));
    rows.forEach(row=>{
        const parent=byId.get(row.dataset.superiorId);
        if(!parent||Number(parent.dataset.reportingDepth)>=Number(row.dataset.reportingDepth))return;
        let children=Array.from(parent.children).find(child=>child.classList.contains('reporting-children'));
        if(!children){children=document.createElement('ul');children.className='reporting-children';parent.append(children);}
        children.append(row);
    });
    tree.classList.add('reporting-org-chart');
    const canvas=document.querySelector('.reporting-chart-scroll');
    const zoom=document.querySelector('[data-reporting-zoom]');
    let scale=.8;
    const setZoom=(value,x,y)=>{
        const previous=scale;scale=Math.max(.25,Math.min(2,value));
        if(!Number.isFinite(scale)){scale=previous;return;}
        const anchorX=x??(canvas?.clientWidth??0)/2,anchorY=y??0;
        const left=canvas?.scrollLeft??0,top=canvas?.scrollTop??0;
        tree.style.setProperty('--chart-zoom',String(scale));
        if(canvas){canvas.scrollLeft=(left+anchorX)*scale/previous-anchorX;canvas.scrollTop=(top+anchorY)*scale/previous-anchorY;}
        if(zoom){
            const custom=zoom.querySelector('[data-custom-zoom]');
            const preset=Array.from(zoom.options).find(option=>option!==custom&&Number(option.value)===scale);
            if(custom){custom.hidden=!!preset;if(!preset){custom.value=String(scale);custom.textContent=`${Math.round(scale*100)}%`;}}
            zoom.value=preset?.value??String(scale);
        }
    };
    zoom?.addEventListener('change',()=>setZoom(Number(zoom.value)));
    canvas?.addEventListener('wheel',event=>{
        // Chromium reports trackpad pinch as a Ctrl-modified wheel event.
        // Ordinary two-finger swipes must retain native scrolling in every direction.
        if(!event.ctrlKey||event.shiftKey||!event.deltaY)return;
        event.preventDefault();
        const rect=canvas.getBoundingClientRect();
        const delta=event.deltaY*(event.deltaMode===1?16:event.deltaMode===2?canvas.clientHeight:1);
        setZoom(scale*Math.exp(-Math.max(-100,Math.min(100,delta))*.0025),event.clientX-rect.left,event.clientY-rect.top);
    },{passive:false});
    if(canvas)requestAnimationFrame(()=>{canvas.scrollLeft=Math.max(0,(canvas.scrollWidth-canvas.clientWidth)/2);});
    tree.addEventListener('click',event=>{
        const button=event.target.closest('.reporting-toggle');if(!button)return;
        const expanded=button.getAttribute('aria-expanded')==='true';button.setAttribute('aria-expanded',String(!expanded));
        button.textContent=expanded?t('Expand'):t('Collapse');button.setAttribute('aria-label',(expanded?t('Expand reports under {0}',button.closest('li').querySelector('strong').textContent):t('Collapse reports under {0}',button.closest('li').querySelector('strong').textContent)));
        const childList=Array.from(button.closest('li').children).find(child=>child.classList.contains('reporting-children'));
        if(childList)childList.hidden=expanded;
        const collapsed=[];
        rows.forEach(row=>{
            const depth=Number(row.dataset.reportingDepth);
            while(collapsed.length&&collapsed[collapsed.length-1]>=depth)collapsed.pop();
            row.hidden=collapsed.length>0;
            if(row.querySelector(':scope > article .reporting-toggle[aria-expanded="false"]'))collapsed.push(depth);
        });
    });
})();
