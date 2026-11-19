(() => {
 'use strict';
 const page=document.querySelector('.site-kpi-page'), root=page?.querySelector('[data-site-workspace]');
 if(!root||root.dataset.ready)return;root.dataset.ready='true';
 const records=[...root.querySelectorAll('[data-site-record]')], chips=[...root.querySelectorAll('[data-site-status]')], sites=[...root.querySelectorAll('[data-site-select]')];
 records.forEach(r=>r.dataset.kpiStatus=r.dataset.status);
 const search=root.querySelector('#site-search'), cycle=root.querySelector('#site-cycle'), form=root.querySelector('[data-site-filters]');
 const reduce=matchMedia('(prefers-reduced-motion: reduce)');
 let state='all',site='',view='cards',frame=0,loadTimer;
 const matches=(r,ignoreStatus=false)=> (!site||r.dataset.siteKey===site)&&r.dataset.search.toLocaleLowerCase().includes(search.value.trim().toLocaleLowerCase())&&(ignoreStatus||state==='all'||(state==='unrecorded'?['overdue','missing'].includes(r.dataset.status):r.dataset.status===state));
 const animate=()=>{
  cancelAnimationFrame(frame);
  const arc=root.querySelector('[data-site-gauge]'), output=root.querySelector('[data-site-score-number]');
  const visible=records.filter(r=>r.tagName==='ARTICLE'&&matches(r,true));
  const perSite=new Map();visible.forEach(r=>{const val=r.querySelector('progress')?.value;if(val!=null&&r.dataset.status!=='archived'){const a=perSite.get(r.dataset.siteKey)||[];a.push(val);perSite.set(r.dataset.siteKey,a);}});
  const avgs=[...perSite.values()].map(a=>a.reduce((x,y)=>x+y,0)/a.length), score=avgs.length?avgs.reduce((x,y)=>x+y,0)/avgs.length:null;
  root.querySelector('.site-gauge').setAttribute('aria-label',score==null?t('No recorded site attainment'):t('Average site attainment {0} percent',score.toFixed(2)));
  const circumference=2*Math.PI*64;
  root.querySelector('.site-score-unit').hidden=score==null;
  arc.style.strokeDasharray=String(circumference);arc.style.stroke=score>=100?'#16a34a':'#d97706';
  const bars=[...root.querySelectorAll('[data-site-fill], .site-objective progress, .site-table progress, .site-kpi-drawer progress')];
  bars.forEach(b=>{b.classList.add('site-animate-fill');b.style.transformOrigin='left';b.style.transition='none';b.style.transform=reduce.matches?'scaleX(1)':'scaleX(0)';});
  arc.style.transition='none';arc.style.strokeDashoffset=String(reduce.matches&&score!=null?circumference*(1-Math.min(100,score)/100):circumference);
  if(reduce.matches){output.textContent=score==null?'—':score.toFixed(2);return;}
  const started=performance.now();
  frame=requestAnimationFrame(()=>{arc.style.transition='stroke-dashoffset 1000ms cubic-bezier(.22,1,.36,1)';arc.style.strokeDashoffset=String(circumference*(1-Math.min(100,score||0)/100));bars.forEach((b,i)=>{b.style.transition=`transform 800ms cubic-bezier(.22,1,.36,1) ${Math.min(i*60,400)}ms`;b.style.transform='scaleX(1)';});
   const tick=now=>{const t=Math.min(1,(now-started)/1000);output.textContent=score==null?'—':(score*(1-Math.pow(1-t,3))).toFixed(2);if(t<1)frame=requestAnimationFrame(tick);else output.textContent=score==null?'—':score.toFixed(2);};frame=requestAnimationFrame(tick);
  });
 };
 root.querySelectorAll('[data-site-fill]').forEach(b=>b.style.width=Math.min(100,Math.max(0,Number(b.dataset.siteFill)))+'%');
 const sync=()=>{
  records.forEach(r=>r.hidden=!matches(r));
  root.querySelectorAll('[data-site-group]').forEach(g=>{const n=[...g.querySelectorAll('[data-site-record]')].filter(r=>!r.hidden).length;g.hidden=!n;const count=g.querySelector('[data-site-group-count]');count.textContent=n;if(count.nextSibling?.nodeType===Node.TEXT_NODE)count.nextSibling.textContent=n===1?' objective ':' objectives ';});
  chips.forEach(c=>c.setAttribute('aria-pressed',String(c.dataset.siteStatus===state)));
  sites.forEach(s=>s.setAttribute('aria-pressed',String(s.dataset.siteSelect===site)));
  const scoped=records.filter(r=>r.tagName==='ARTICLE'&&matches(r,true));
  root.querySelectorAll('[data-site-count]').forEach(c=>{const n=scoped.filter(r=>c.dataset.siteCount==='all'||r.dataset.status===c.dataset.siteCount).length;c.textContent=n;c.closest('button').dataset.empty=String(n===0);});
  const n=records.filter(r=>r.tagName==='ARTICLE'&&!r.hidden).length;
  root.querySelector('[data-site-results]').textContent=(records.length/2===1?t('{0} of {1} objective on this page',n,records.length/2):t('{0} of {1} objectives on this page',n,records.length/2));
  root.querySelector('[data-site-empty]').hidden=n>0;
  root.querySelectorAll('[data-site-clear]').forEach(b=>b.hidden=!(site||state!=='all'||search.value));
 };
 root.addEventListener('click',e=>{
  const status=e.target.closest('[data-site-status]'),pick=e.target.closest('[data-site-select]'),toggle=e.target.closest('[data-site-view]');
  if(status){if(!reduce.matches)root.querySelector(`[data-site-list="${view}"]`).animate([{opacity:.6},{opacity:1}],{duration:150});state=state===status.dataset.siteStatus?'all':status.dataset.siteStatus;sync();}
  if(pick){site=site===pick.dataset.siteSelect?'':pick.dataset.siteSelect;sync();animate();}
  if(toggle){view=toggle.dataset.siteView;root.querySelectorAll('[data-site-view]').forEach(b=>b.setAttribute('aria-pressed',String(b===toggle)));root.querySelectorAll('[data-site-list]').forEach(el=>el.hidden=el.dataset.siteList!==view);}
  if(e.target.closest('[data-site-clear]')){site='';state='all';search.value='';sync();animate();}
  const row=e.target.closest('article.site-objective');
  if(row&&!e.target.closest('a,button,input,summary'))row.querySelector('[data-kpi-drawer]').click();
 });
 search.addEventListener('input',()=>{sync();});
 form.addEventListener('submit',e=>{e.preventDefault();sync();});
 const loadCycle=()=>{const url=new URL(location.href);url.searchParams.set('CycleFilter',cycle.value);url.searchParams.delete('PageNumber');url.searchParams.delete('Mode');if(!search.value)url.searchParams.delete('Search');else url.searchParams.set('Search',search.value);root.querySelector('.site-loading').hidden=false;root.setAttribute('aria-busy','true');loadTimer=setTimeout(()=>{root.querySelector('.site-load-error').hidden=false;},10000);location.assign(url);};
 cycle.addEventListener('change',loadCycle);root.querySelector('[data-site-retry]').addEventListener('click',loadCycle);
 window.addEventListener('pageshow',()=>{clearTimeout(loadTimer);root.removeAttribute('aria-busy');root.querySelector('.site-loading').hidden=true;root.querySelector('.site-load-error').hidden=true;});
 root.querySelectorAll('.site-group').forEach(g=>{
  const summary=g.querySelector('summary'),body=g.querySelector('.site-group-body');let motion;
  g.addEventListener('toggle',()=>summary.setAttribute('aria-expanded',String(g.open)));
  summary.addEventListener('click',e=>{
   if(reduce.matches)return;e.preventDefault();
   if(motion){motion.cancel();motion=null;return;}
   if(!g.open){g.open=true;body.animate([{opacity:0,transform:'translateY(-4px)'},{opacity:1,transform:'none'}],{duration:200});}
   else{motion=body.animate([{opacity:1},{opacity:0}],{duration:150});motion.onfinish=()=>{g.open=false;motion=null;};}
  });
 });
 root.addEventListener('submit',e=>{
  if(e.target.querySelector('button[value="objective-progress"]')&&e.submitter?.value==='objective-progress')
   sessionStorage.setItem('site-kpi-updated',e.target.querySelector('input[name="Input.Id"]').value);
 });
 const updated=sessionStorage.getItem('site-kpi-updated');
 if(updated){sessionStorage.removeItem('site-kpi-updated');const dialog=document.getElementById(`site-kpi-${updated}`);
  if(dialog&&page.querySelector('.company-alert')&&!page.querySelector('.appraisal-error')?.textContent.trim()){
   dialog.showModal();dialog.querySelector('h2')?.focus();
   if(!reduce.matches&&dialog.querySelector('[data-kpi-status="met"]'))dialog.querySelector('[data-kpi-status="met"]').animate([{opacity:.5,transform:'scale(.97)'},{opacity:1,transform:'scale(1)'}],{duration:350});
  }
 }
 const navbar=document.querySelector('.dashboard-topbar');const size=()=>page.style.setProperty('--topbar-h',`${navbar?.getBoundingClientRect().height||80}px`);size();if(navbar)new ResizeObserver(size).observe(navbar);const sticky=root.querySelector('[data-site-sticky]');new ResizeObserver(()=>page.style.setProperty('--site-filter-h',sticky.offsetHeight+'px')).observe(sticky);
 sync();animate();
})();
