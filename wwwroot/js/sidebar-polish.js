(() => {
 'use strict';
 const tr=(k,...a)=>typeof window.t==='function'?window.t(k,...a):k.replace(/\{(\d+)\}/g,(m,i)=>a[i]??m);
 const sidebar=document.querySelector('.dashboard-sidebar'),menu=sidebar?.querySelector('.sidebar-profile-menu');
 if(!menu||menu.dataset.polishReady)return;menu.dataset.polishReady='true';
 const trigger=menu.querySelector('summary'),panel=menu.querySelector('.profile-dropdown'),dialog=document.querySelector('#sb-signout');
 const accountRow=panel.querySelector('.sb-current-user'),accountTip=document.createElement('div');
 accountTip.className='sb-account-text-tip';accountTip.id='sb-account-text-tip';accountTip.setAttribute('popover','manual');accountTip.setAttribute('role','tooltip');sidebar.append(accountTip);
 let accountTipTimer;
 const hideAccountTip=()=>{clearTimeout(accountTipTimer);if(accountTip.matches(':popover-open'))accountTip.hidePopover();accountRow?.removeAttribute('aria-describedby');};
 const showAccountTip=(target)=>{hideAccountTip();accountTipTimer=setTimeout(()=>{
  if(!menu.open)return;accountTip.textContent=target===accountRow?accountRow.getAttribute('aria-label'):target.title;
  const r=accountRow.getBoundingClientRect(),width=Math.min(320,innerWidth-24);accountTip.style.width=width+'px';accountTip.style.left=Math.max(12,Math.min(r.left,innerWidth-width-12))+'px';accountTip.style.top=Math.min(r.bottom+8,innerHeight-100)+'px';accountTip.showPopover();accountRow.setAttribute('aria-describedby',accountTip.id);
 },300);};
 accountRow?.addEventListener('pointerenter',()=>showAccountTip(accountRow));accountRow?.addEventListener('pointerleave',hideAccountTip);
 accountRow?.addEventListener('focus',()=>showAccountTip(accountRow));accountRow?.addEventListener('blur',hideAccountTip);
 accountRow?.querySelectorAll('[title]').forEach(field=>field.addEventListener('pointerenter',()=>showAccountTip(field)));
 panel.addEventListener('scroll',hideAccountTip,{passive:true});

 panel.classList.add('sb-account-popover');panel.setAttribute('popover','manual');panel.setAttribute('role','menu');
 panel.querySelectorAll('a,button').forEach(e=>{const lang=e.closest('[data-language-switcher]');e.setAttribute('role',lang?'menuitemradio':'menuitem');if(lang){e.setAttribute('aria-checked',e.getAttribute('aria-pressed')||'false');e.removeAttribute('aria-pressed');}});
 const close=(focus=false)=>{hideAccountTip();if(panel.matches(':popover-open'))panel.hidePopover();menu.open=false;trigger.setAttribute('aria-expanded','false');if(focus)trigger.focus();};
 const place=()=>{
  const r=menu.closest('.sidebar-profile').getBoundingClientRect(),collapsed=document.querySelector('.dashboard-shell').classList.contains('sidebar-collapsed')&&innerWidth>920;
  const width=Math.min(Math.max(280,r.width),innerWidth-24);
  const left=collapsed?sidebar.getBoundingClientRect().right+8:r.left;
  panel.style.width=width+'px';panel.style.left=Math.max(12,Math.min(left,innerWidth-width-12))+'px';
  panel.style.top=(collapsed?r.top:r.bottom+6)+'px';panel.style.bottom='auto';panel.style.right='auto';
 };
 menu.addEventListener('toggle',()=>{trigger.setAttribute('aria-expanded',String(menu.open));if(!menu.open){hideAccountTip();if(panel.matches(':popover-open'))panel.hidePopover();return;}
 document.querySelectorAll('details.profile-menu[open],details.theme-menu[open]').forEach(e=>{if(e!==menu)e.open=false;});
 document.querySelectorAll('[popover]:popover-open').forEach(e=>{if(e!==panel)e.hidePopover();});
 document.querySelectorAll('[data-header-panel]:not([hidden])').forEach(e=>document.querySelector(`[aria-controls="${e.id}"][data-header-panel-toggle]`)?.click());
 place();if(!panel.matches(':popover-open'))panel.showPopover();});
 menu.addEventListener('keydown',e=>{if(e.key==='Escape'){e.preventDefault();close(true);return;}if(!['ArrowDown','ArrowUp','Home','End'].includes(e.key))return;e.preventDefault();menu.open=true;const items=[...panel.querySelectorAll('[role=menuitem],[role=menuitemradio]')].filter(e=>e.getClientRects().length);let i=items.indexOf(document.activeElement);i=e.key==='Home'?0:e.key==='End'?items.length-1:(i+(e.key==='ArrowDown'?1:-1)+items.length)%items.length;items[i]?.focus();});
 document.addEventListener('click',e=>{if(menu.open&&!menu.contains(e.target))close(true);},true);
 panel.querySelectorAll('a').forEach(a=>a.addEventListener('click',()=>close()));
 window.addEventListener('popstate',()=>close());window.addEventListener('resize',()=>close());
 const nav=sidebar.querySelector('.sidebar-navigation');
 const sync=()=>{close();nav.querySelectorAll('a').forEach(a=>{if(a.classList.contains('active'))a.setAttribute('aria-current','page');else a.removeAttribute('aria-current');});};
 sync();new MutationObserver(sync).observe(nav,{subtree:true,attributes:true,attributeFilter:['class']});
 const form=panel.querySelector('form[data-signout-form]');
 if(!dialog||!form)return;
 const cancel=dialog.querySelector('[data-signout-cancel]'),confirm=dialog.querySelector('[data-signout-confirm]'),label=dialog.querySelector('[data-signout-label]'),spinner=dialog.querySelector('.sb-spinner'),error=dialog.querySelector('[data-signout-error]');
 let busy=false,oldOverflow;
 const dismiss=()=>{if(!busy)dialog.close();};
 form.addEventListener('submit',e=>{e.preventDefault();e.stopPropagation();close();error.hidden=true;dialog.showModal();oldOverflow=document.body.style.overflow;document.body.style.overflow='hidden';cancel.focus();},true);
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
 sidebar.querySelectorAll('.nav-subheading').forEach(heading=>{const text=document.createElement('span');text.className='sb-heading-text';text.textContent=heading.textContent;heading.title=text.textContent;heading.replaceChildren(text);});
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
