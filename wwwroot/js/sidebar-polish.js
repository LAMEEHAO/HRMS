(() => {
 'use strict';
 const tr=(k,...a)=>typeof window.t==='function'?window.t(k,...a):k.replace(/\{(\d+)\}/g,(m,i)=>a[i]??m);
 const sidebar=document.querySelector('.dashboard-sidebar'),menu=sidebar?.querySelector('.sidebar-profile-menu');
 if(!menu||menu.dataset.polishReady)return;menu.dataset.polishReady='true';
 const trigger=menu.querySelector('summary'),panel=menu.querySelector('.profile-dropdown'),dialog=document.querySelector('#sb-signout');
 const nav=sidebar.querySelector('.sidebar-navigation');
 panel.classList.add('sb-account-popover');
 panel.setAttribute('popover','manual');
 panel.setAttribute('role','menu');
 panel.setAttribute('aria-label',trigger.getAttribute('aria-label'));
 const items=[...panel.querySelectorAll('a[href],button:not([disabled])')];
 items.forEach(item=>{
  const language=item.closest('[data-language-switcher]');
  item.setAttribute('role',language?'menuitemradio':'menuitem');
  if(language){
   item.setAttribute('aria-checked',item.getAttribute('aria-pressed')||'false');
   item.removeAttribute('aria-pressed');
  }
 });

 let closingTimer;
 const close=(focus=true)=>{
  if(closingTimer)return;
  const visible=panel.matches(':popover-open');
  const wasOpen=menu.open||visible;
  if(visible)panel.hidePopover();
  trigger.setAttribute('aria-expanded','false');
  if(visible&&menu.open&&!matchMedia('(prefers-reduced-motion: reduce)').matches){
   closingTimer=setTimeout(()=>{closingTimer=0;menu.open=false;},120);
  }else menu.open=false;
  if(focus&&wasOpen)trigger.focus({preventScroll:true});
 };
 trigger.addEventListener('click',event=>{
  event.preventDefault();
  if(closingTimer)return;
  if(menu.open)close();
  else menu.open=true;
 });
 const place=()=>{
  if(!panel.matches(':popover-open'))return;
  const mobile=innerWidth<=920;
  panel.dataset.presentation=mobile?'sheet':'popover';
  const viewport=window.visualViewport;
  const leftEdge=viewport?.offsetLeft??0,topEdge=viewport?.offsetTop??0;
  const rightEdge=leftEdge+(viewport?.width??innerWidth),bottomEdge=topEdge+(viewport?.height??innerHeight);
  if(mobile){
   panel.style.width=(rightEdge-leftEdge)+'px';
   panel.style.left=leftEdge+'px';
   panel.style.top='auto';
   panel.style.bottom=(innerHeight-bottomEdge)+'px';
   panel.style.maxHeight=Math.max(0,bottomEdge-topEdge-12)+'px';
   return;
  }

  const anchor=trigger.getBoundingClientRect();
  const collapse=sidebar.querySelector('[data-sidebar-collapse]')?.getBoundingClientRect();
  const rail=sidebar.closest('.dashboard-shell').classList.contains('sidebar-collapsed');
  const width=Math.min(rail?260:Math.max(240,(collapse?.right||anchor.right)-anchor.left),280,rightEdge-leftEdge-16);
  const left=rail?anchor.right+6:anchor.left;
  panel.style.width=width+'px';
  panel.style.left=Math.max(leftEdge+8,Math.min(left,rightEdge-width-8))+'px';
  panel.style.bottom='auto';
  panel.style.maxHeight=Math.max(0,bottomEdge-topEdge-16)+'px';
  const height=panel.getBoundingClientRect().height;
  const below=bottomEdge-anchor.bottom-14,above=anchor.top-topEdge-14;
  const flip=!rail&&height>below&&above>below;
  if(!rail)panel.style.maxHeight=Math.max(0,flip?above:below)+'px';
  const top=rail?anchor.top:flip?anchor.top-panel.getBoundingClientRect().height-6:anchor.bottom+6;
  panel.style.top=Math.max(topEdge+8,Math.min(top,bottomEdge-panel.getBoundingClientRect().height-8))+'px';
 };
 let placementFrame;
 const schedulePlacement=()=>{
  if(!panel.matches(':popover-open')||placementFrame)return;
  placementFrame=requestAnimationFrame(()=>{placementFrame=0;place();});
 };
 window.addEventListener('resize',schedulePlacement);
 window.addEventListener('scroll',schedulePlacement,{capture:true,passive:true});
 window.visualViewport?.addEventListener('resize',schedulePlacement);
 window.visualViewport?.addEventListener('scroll',schedulePlacement);

 menu.addEventListener('toggle',()=>{
  if(!menu.open){close(false);return;}
  document.querySelectorAll('details.profile-menu[open]').forEach(other=>{if(other!==menu)other.open=false;});
  document.querySelectorAll('[popover]:popover-open').forEach(other=>{if(other!==panel)other.hidePopover();});
  document.querySelectorAll('[data-header-panel]:not([hidden])').forEach(other=>document.querySelector(`[aria-controls="${other.id}"][data-header-panel-toggle]`)?.click());
  if(!panel.matches(':popover-open'))panel.showPopover();
  place();
  trigger.setAttribute('aria-expanded','true');
  (focusLast?items.at(-1):items[0])?.focus({preventScroll:true});
  focusLast=false;
 });
 let focusLast=false;
 panel.addEventListener('toggle',event=>{
  if(event.newState==='closed'&&!closingTimer&&!panel.matches(':popover-open')&&menu.open)close();
 });
 menu.addEventListener('keydown',event=>{
  if(event.key==='Escape'&&menu.open){event.preventDefault();close();return;}
  if(event.target===trigger&&['ArrowDown','ArrowUp'].includes(event.key)){
   event.preventDefault();
   focusLast=event.key==='ArrowUp';
   if(menu.open)(focusLast?items.at(-1):items[0])?.focus({preventScroll:true});
   else menu.open=true;
   return;
  }
  if(!panel.contains(event.target)||!['ArrowDown','ArrowUp','Home','End','Tab'].includes(event.key)||!items.length)return;
  event.preventDefault();
  const current=items.indexOf(document.activeElement);
  const backwards=event.key==='ArrowUp'||(event.key==='Tab'&&event.shiftKey);
  const index=event.key==='Home'?0:event.key==='End'?items.length-1:
   (current+(backwards?-1:1)+items.length)%items.length;
  items[index].focus({preventScroll:true});
 });
 document.addEventListener('click',event=>{
  if(!menu.open||trigger.contains(event.target))return;
  const rect=panel.getBoundingClientRect();
  const backdrop=event.target===panel&&(event.clientX<rect.left||event.clientX>rect.right||event.clientY<rect.top||event.clientY>rect.bottom);
  if(!panel.contains(event.target)||backdrop)close();
 },true);
 panel.addEventListener('click',event=>{if(event.target.closest('a[href]'))close();});
 panel.querySelector('[data-language-switcher]')?.addEventListener('submit',()=>close());
 document.addEventListener('hrms:before-navigate',()=>{if(menu.open)close();});
 window.addEventListener('popstate',()=>{if(menu.open)close();});
 const sync=()=>{nav.querySelectorAll('a').forEach(a=>{if(a.classList.contains('active'))a.setAttribute('aria-current','page');else a.removeAttribute('aria-current');});};
 sync();new MutationObserver(sync).observe(nav,{subtree:true,attributes:true,attributeFilter:['class']});
 const form=panel.querySelector('form[data-signout-form]');
 if(!dialog||!form)return;
 const cancel=dialog.querySelector('[data-signout-cancel]'),confirm=dialog.querySelector('[data-signout-confirm]'),label=dialog.querySelector('[data-signout-label]'),spinner=dialog.querySelector('.sb-spinner'),error=dialog.querySelector('[data-signout-error]');
 let busy=false,oldOverflow;
 const dismiss=()=>{if(!busy)dialog.close();};
 form.addEventListener('submit',e=>{e.preventDefault();e.stopPropagation();close(false);error.hidden=true;dialog.showModal();oldOverflow=document.body.style.overflow;document.body.style.overflow='hidden';cancel.focus();},true);
 cancel.addEventListener('click',dismiss);
 dialog.addEventListener('cancel',e=>{if(busy)e.preventDefault();});
 dialog.addEventListener('click',e=>{const r=dialog.getBoundingClientRect();if(e.target===dialog&&(e.clientX<r.left||e.clientX>r.right||e.clientY<r.top||e.clientY>r.bottom))dismiss();});
 dialog.addEventListener('close',()=>{document.body.style.overflow=oldOverflow||'';trigger.focus();});
 confirm.addEventListener('click',async()=>{if(busy)return;busy=true;cancel.disabled=confirm.disabled=true;spinner.hidden=false;error.hidden=true;
 try{label.textContent=tr('Signing out...');const response=await fetch(form.action,{method:'POST',body:new FormData(form),credentials:'same-origin'});if(!response.ok||!response.redirected)throw Error('Sign out failed');location.assign(response.url);}
 catch{busy=false;cancel.disabled=confirm.disabled=false;spinner.hidden=true;label.textContent=tr('Sign out');error.textContent=tr('Unable to sign out. Please try again.');error.hidden=false;cancel.focus();}
 });
 // Enhance existing authorised links; no cloned routes or extra menu entries.
 const shell=sidebar.closest('.dashboard-shell'),groups=[...sidebar.querySelectorAll('.nav-group')];
 let flyout=null,flyoutTrigger=null;
 const isRail=()=>shell.classList.contains('sidebar-collapsed')&&innerWidth>920;
 const closeFlyout=(restore=false)=>{if(!flyout)return;flyout.hidePopover();flyout.removeAttribute('popover');flyout.classList.remove('sb-flyout');flyout=null;flyoutTrigger?.setAttribute('aria-expanded','false');if(restore)flyoutTrigger?.focus();};
 const groupStorageKey='hrms-sidebar-groups-v2:'+(shell.dataset.navigationUser||'anonymous');
 const savedGroups=()=>{try{return JSON.parse(localStorage.getItem(groupStorageKey)||'{}');}catch{return {};}};
 const groupKey=g=>g.dataset.navGroupCode||g.querySelector('a[href]')?.getAttribute('href')||g.querySelector('.nav-label').textContent;
 const setGroup=(g,open,persist=true)=>{g.classList.toggle('sb-expanded',open);g.querySelector('summary').setAttribute('aria-expanded',String(open));g.querySelector('.nav-submenu').inert=!open&&!isRail();if(persist){const state=savedGroups();state[groupKey(g)]=open;try{localStorage.setItem(groupStorageKey,JSON.stringify(state));}catch{}}};
 groups.forEach((g,index)=>{
  const summary=g.querySelector(':scope > summary'),sub=g.querySelector('.nav-submenu');
  const initial=!!sub.querySelector('a.active')||(savedGroups()[groupKey(g)]??g.open);
  summary.setAttribute('aria-label',summary.querySelector('.nav-label').textContent.trim());sub.id=`sb-submenu-${index}`;summary.setAttribute('aria-controls',sub.id);summary.setAttribute('role','button');
  const wrap=document.createElement('div');wrap.className='sb-submenu-motion';sub.before(wrap);wrap.append(sub);g.open=true;setGroup(g,initial,false);
  summary.addEventListener('click',event=>{event.preventDefault();
   if(isRail()){
    const same=flyout===sub;closeFlyout();close();if(same)return;
    sub.classList.add('sb-flyout');sub.setAttribute('popover','manual');sub.inert=false;
    const r=summary.getBoundingClientRect();sub.style.left=(sidebar.getBoundingClientRect().right+8)+'px';const top=Math.max(12,Math.min(r.top,innerHeight-320));sub.style.top=top+'px';sub.style.maxHeight=(innerHeight-top-12)+'px';
    flyout=sub;flyoutTrigger=summary;sub.showPopover();summary.setAttribute('aria-expanded','true');
   }else{const open=!g.classList.contains('sb-expanded');if(open&&sidebar.dataset.accordion==='true')groups.forEach(other=>{if(other!==g)setGroup(other,false);});setGroup(g,open);}
  });
 });
 sidebar.querySelectorAll('.nav-subheading:not(.nav-settings-toggle)').forEach(heading=>{const text=document.createElement('span');text.className='sb-heading-text';text.textContent=heading.textContent;heading.title=text.textContent;heading.replaceChildren(text);});
 const tooltip=document.createElement('div');tooltip.className='sb-nav-tooltip';tooltip.setAttribute('popover','manual');sidebar.append(tooltip);let tipTimer;
 const hideTip=()=>{clearTimeout(tipTimer);if(tooltip.matches(':popover-open'))tooltip.hidePopover();};
 sidebar.querySelectorAll('.nav-group-summary,.sidebar-dashboard-link').forEach(item=>{
  item.setAttribute('aria-label',item.querySelector('.nav-label')?.textContent.trim()||tr('Dashboard'));
  const show=()=>{hideTip();if(!isRail()||flyout)return;tipTimer=setTimeout(()=>{tooltip.textContent=item.querySelector('.nav-label')?.textContent.trim()||tr('Dashboard');const r=item.getBoundingClientRect();tooltip.style.left=(sidebar.getBoundingClientRect().right+8)+'px';tooltip.style.top=r.top+'px';tooltip.showPopover();},150);};
  item.addEventListener('pointerenter',show);item.addEventListener('focus',show);item.addEventListener('pointerleave',hideTip);item.addEventListener('blur',hideTip);item.addEventListener('click',hideTip);
 });
 document.addEventListener('click',e=>{if(flyout&&!flyout.contains(e.target)&&!flyoutTrigger?.contains(e.target))closeFlyout();},true);
 sidebar.addEventListener('keydown',e=>{
  if(e.key==='Escape'){hideTip();if(flyout){e.preventDefault();closeFlyout(true);}return;}
  if(!e.target.closest('.sidebar-navigation'))return;
  const group=e.target.closest('.nav-group');
  if(e.key==='ArrowRight'&&group){e.preventDefault();if(isRail())group.querySelector('summary').click();else{setGroup(group,true);group.querySelector('.nav-submenu a')?.focus();}return;}
  if(e.key==='ArrowLeft'&&group){e.preventDefault();if(flyout)closeFlyout(true);else{setGroup(group,false);group.querySelector('summary').focus();}return;}
  if(!['ArrowDown','ArrowUp','Home','End'].includes(e.key))return;e.preventDefault();
  const scope=flyout||nav,items=[...scope.querySelectorAll('a[href],summary,button')].filter(x=>!x.closest('[inert]')&&x.getClientRects().length&&getComputedStyle(x).visibility!=='hidden');
  let i=items.indexOf(document.activeElement);i=e.key==='Home'?0:e.key==='End'?items.length-1:(i+(e.key==='ArrowDown'?1:-1)+items.length)%items.length;items[i]?.focus();
 });
 document.addEventListener('keydown',e=>{if((e.metaKey||e.ctrlKey)&&e.key.toLowerCase()==='b'&&!e.altKey&&!/INPUT|TEXTAREA|SELECT/.test(e.target.tagName)&&!e.target.isContentEditable){e.preventDefault();sidebar.querySelector('[data-sidebar-collapse]')?.click();}});
 const railChange=()=>{closeFlyout();hideTip();groups.forEach(g=>g.querySelector('.nav-submenu').inert=isRail()||!g.classList.contains('sb-expanded'));};
 new MutationObserver(railChange).observe(shell,{attributes:true,attributeFilter:['class']});
 document.addEventListener('hrms:page-ready',()=>{closeFlyout();groups.forEach(g=>{if(g.querySelector('a.active'))setGroup(g,true);});});
 window.addEventListener('resize',railChange);
 menu.addEventListener('toggle',()=>{if(menu.open){closeFlyout();hideTip();}});
 const scrollState=()=>{nav.classList.toggle('sb-overflow-top',nav.scrollTop>2);nav.classList.toggle('sb-overflow-bottom',nav.scrollHeight-nav.clientHeight-nav.scrollTop>2);};
 nav.addEventListener('scroll',scrollState,{passive:true});new ResizeObserver(scrollState).observe(nav);scrollState();railChange();
 // Track edits only for the warning; existing page validation and save handlers stay intact.
 let dirtyForms=new WeakSet();document.addEventListener('input',e=>{if(e.target.closest('main form')&&!e.target.closest('form[method="get"],form[data-auto-filter]'))dirtyForms.add(e.target.closest('form'));});
 document.addEventListener('submit',e=>dirtyForms.delete(e.target));document.addEventListener('hrms:page-ready',()=>{dirtyForms=new WeakSet();});
 dialog?.addEventListener('toggle',()=>{if(dialog.open){const warning=dialog.querySelector('[data-signout-unsaved]');warning.hidden=![...document.querySelectorAll('main form')].some(f=>dirtyForms.has(f))&&document.querySelector('[data-feedback-dirty]')?.dataset.feedbackDirtyState!=='unsaved';}});

})();
