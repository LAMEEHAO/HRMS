(() => {
'use strict';
const DAY=86400000, parse=s=>Date.parse(s+'T00:00:00Z');
const rangeAt=(start,span,next,x)=>({start:start+x*(span-next),span:next});
if(typeof module!=='undefined') module.exports={rangeAt};
if(typeof document==='undefined')return;
if(window.hrmsTimeline){window.hrmsTimeline();return;}
window.hrmsTimeline=()=>{
 const root=document.querySelector('.appraisal-roadmap'),grid=root?.querySelector('.appraisal-roadmap-grid'),view=root?.querySelector('.appraisal-roadmap-scroll');
 if(!grid||root.dataset.timelineReady)return;
 // Initialize even if the shared translation script is unavailable.
 const t=(key,...args)=>typeof window.t==='function'
  ? window.t(key,...args)
  : key.replace(/\{(\d+)\}/g,(token,index)=>args[index]??token);
 const reduced=matchMedia('(prefers-reduced-motion: reduce)'),axis=grid.querySelector('.appraisal-roadmap-axis');
 let rows=[...grid.querySelectorAll('.appraisal-roadmap-lane')].map((lane,i)=>({lane,label:lane.previousElementSibling,start:parse(lane.dataset.start),end:parse(lane.dataset.end)+DAY,index:i}));
 grid.querySelectorAll('.appraisal-cycle-drawer').forEach(d=>root.append(d));
 const allRows=[...rows];
 const current=rows.filter(r=>r.lane.dataset.historical!=='true'&&r.end-r.start<=180*DAY),fitRows=current.length?current:rows;
 let min=Math.min(...fitRows.map(r=>r.start)),max=Math.max(...fitRows.map(r=>r.end)),fitSpan=Math.max(7*DAY,(max-min)*1.1),fitStart=min-(fitSpan-(max-min))/2;
 let start=fitStart,span=fitSpan,level='Fit',frame=0,inertia=0,moved=false,drag=null,controlTarget=null;
 const today=parse(root.dataset.today),maxSpan=Math.max(365*DAY,fitSpan),pointers=new Map();
 const measure=document.createElement('canvas').getContext('2d');
 const tools=document.createElement('nav');tools.className='timeline-tools';tools.setAttribute('aria-label',t('Timeline controls'));
 for(const [key,label]of [['out','−'],['in','+'],['fit',t('Fit')],['today',t('Today')],['Year',t('Year')],['Quarter',t('Quarter')],['Month',t('Month')],['Week',t('Week')]]){const b=document.createElement('button');b.type='button';b.textContent=label;b.dataset.timelineAction=key;b.setAttribute('aria-label',({out:t('Zoom out'),in:t('Zoom in'),fit:t('Fit cycles'),today:t('Go to today')})[key]||t('{0} zoom',label));tools.append(b);}
 const groups=[['out','in'],['fit','today'],['Year','Quarter','Month','Week']];
 groups.forEach((keys,i)=>{const group=document.createElement('div');group.className='timeline-control-group';group.setAttribute('role','group');group.setAttribute('aria-label',[t('Zoom'),t('Position'),t('Zoom level')][i]);keys.forEach(key=>group.append(tools.querySelector(`[data-timeline-action="${key}"]`)));tools.append(group);});
 const heading=root.querySelector('.appraisal-roadmap-heading h2');heading.append(root.querySelector('.appraisal-roadmap-heading > .appraisal-badge'));
 root.querySelector('.appraisal-roadmap-heading').append(tools);
 const panWrap=document.createElement('div');panWrap.className='timeline-pan-wrap';
 const panLabel=document.createElement('span');panLabel.textContent=t('Scroll timeline');panLabel.className='timeline-pan-label';
 const panRail=document.createElement('div');panRail.className='timeline-pan-rail';panRail.tabIndex=0;panRail.setAttribute('role','region');panRail.setAttribute('aria-label',t('Scroll timeline left or right to see earlier or later dates'));
 const panContent=document.createElement('div');panRail.append(panContent);panWrap.append(panLabel,panRail);view.after(panWrap);
 let scrollMin=fitStart,expectedScroll=0;
 const datedRows=allRows.filter(r=>Number.isFinite(r.start)&&Number.isFinite(r.end));
 const earliest=Math.min(...datedRows.map(r=>r.start)),latest=Math.max(...datedRows.map(r=>r.end));
 const fmt=(date,opts)=>new Intl.DateTimeFormat(undefined,{timeZone:'UTC',...opts}).format(date);
 const render=()=>{
  frame=0;const width=axis.clientWidth;if(!width)return;
  axis.replaceChildren();
  const effective=span<=8*DAY?'Week':span<=45*DAY?'Month':span<=180*DAY?'Quarter':'Year';
  const monthTicks=[];const md=new Date(start);md.setUTCDate(1);md.setUTCHours(0,0,0,0);
  while(+md<start+span){const a=+md;md.setUTCMonth(md.getUTCMonth()+1);monthTicks.push({start:a,end:+md});}
  const weekStart=Math.floor(start/DAY)*DAY-((new Date(start).getUTCDay()+6)%7)*DAY;
  const weeks=[];for(let t=weekStart;t<start+span;t+=7*DAY)weeks.push(t);
  const days=[];if(effective==='Week')for(let t=Math.floor(start/DAY)*DAY;t<start+span;t+=DAY)days.push(t);
  const strip=document.createElement('div');strip.className='timeline-today-strip';axis.append(strip);
  const top=document.createElement('div');top.className='timeline-month-tier';axis.append(top);
  const bottom=document.createElement('div');bottom.className='timeline-date-tier';axis.append(bottom);
  const placeLabels=(tier,items)=>{
   let edge=-12;
   for(const item of items){
    const label=document.createElement('span');label.textContent=tier===top&&effective!=='Year'&&edge<0?fmt(new Date(Math.max(start,item.start)),{month:'long',year:'numeric'}):item.text;tier.append(label);
    const labelWidth=label.getBoundingClientRect().width;
    const left=Math.max(4,(item.start-start)/span*width+4),right=Math.min(width,(item.end-start)/span*width);
    if(left<edge+10||left+labelWidth>right-4){label.remove();continue;}
    label.style.left=left+'px';edge=left+labelWidth;
   }
  };
  if(effective==='Year'){
    const years=[...new Set(monthTicks.map(t=>new Date(t.start).getUTCFullYear()))];
    placeLabels(top,years.map(y=>({start:Date.UTC(y,0,1),end:Date.UTC(y+1,0,1),text:String(y)})));
  }else placeLabels(top,monthTicks.map((m,i)=>({...m,text:fmt(new Date(m.start),i===0?{month:'long',year:'numeric'}:{month:'long'})})));
  const ticks=effective==='Year'?monthTicks.map(t=>t.start):effective==='Week'?days:weeks;
  const step=effective==='Year'?30*DAY:effective==='Week'?DAY:7*DAY;
  placeLabels(bottom,ticks.map((t,i)=>({start:t,end:effective==='Year'?(monthTicks[i]?.end??t+step):t+step,text:fmt(new Date(t),effective==='Year'?{month:'short'}:effective==='Week'?{day:'numeric',weekday:'short'}:{day:'numeric',month:'short'})})));
  const tx=(today-start)/span*100;
  if(tx>=0&&tx<=100){const mark=document.createElement('span');mark.className='timeline-today-chip';mark.textContent=t('Today')+' · '+fmt(new Date(today),{day:'numeric',month:'short'});strip.append(mark);mark.style.left=Math.max(4,Math.min(width-mark.offsetWidth-4,tx/100*width-mark.offsetWidth/2))+'px';}
  grid.style.gridTemplateRows=`72px repeat(${rows.length},56px)`;
  const first=Math.max(0,Math.floor(view.scrollTop/56)-4),last=first+Math.ceil(view.clientHeight/56)+8;
  rows.forEach((r,index)=>{
   const visible=rows.length<=50||(index>=first&&index<=last);
   for(const el of[r.label,r.lane]){if(!visible){el.remove();continue;}if(!el.isConnected)grid.append(el);el.style.gridRow=String(index+2);}
   if(!visible)return;
   r.label.style.gridColumn='1';r.lane.style.gridColumn='2';
   const bar=r.lane.querySelector('.appraisal-roadmap-bar');
   if(!r.todayLine){
    r.lane.querySelectorAll('.appraisal-roadmap-gridline,.appraisal-roadmap-today').forEach(e=>e.remove());
    r.todayLine=document.createElement('span');r.todayLine.className='appraisal-roadmap-today'+(!root.dataset.timelinePainted?' timeline-pulse':'');r.lane.append(r.todayLine);
   }
   const line=(t,color)=>{const x=(t-start)/span*100;return `linear-gradient(to right,transparent calc(${x}% - 1px),${color} calc(${x}% - 1px),${color} ${x}%,transparent ${x}%)`;};
   const stops=monthTicks.map(t=>line(t.start,'#E2E5F0'));
   if(effective!=='Year')stops.push(...weeks.map(t=>line(t,'#EEF0F6')));
   if(effective==='Week')stops.push(...days.map(t=>line(t,'#EEF0F6')));
   const active=effective==='Year'?monthTicks.find(m=>today>=m.start&&today<m.end):effective==='Quarter'?{start:today-((new Date(today).getUTCDay()+6)%7)*DAY,end:today+(7-(new Date(today).getUTCDay()+6)%7)*DAY}:{start:today,end:today+DAY};
   if(active){const x=(active.start-start)/span*100,y=(active.end-start)/span*100;stops.push(`linear-gradient(to right,transparent ${x}%,rgba(100,116,139,.045) ${x}%,rgba(100,116,139,.045) ${y}%,transparent ${y}%)`);}
   r.lane.style.backgroundImage=stops.join(',');
   r.todayLine.hidden=tx<0||tx>100;r.todayLine.style.setProperty('--roadmap-start',tx+'%');
   const scheduled=Number.isFinite(r.start)&&Number.isFinite(r.end);
   const left=Math.max(start,r.start),right=Math.min(start+span,r.end);bar.hidden=!scheduled||right<=left;
   if(!r.empty){r.empty=document.createElement('span');r.empty.className='timeline-empty-marker';r.lane.append(r.empty);}
   r.empty.hidden=!bar.hidden;
   if(bar.hidden){r.empty.classList.toggle('at-right',scheduled&&r.start>=start+span);r.empty.textContent=!scheduled?t('No schedule set'):r.start>=start+span?t('Starts {0}',fmt(new Date(r.start),{day:'numeric',month:'short'}))+' →':'← '+t('Ended {0}',fmt(new Date(r.end-DAY),{day:'numeric',month:'short'}));}

   bar.style.setProperty('--roadmap-start',((left-start)/span*100)+'%');bar.style.setProperty('--roadmap-width',(Math.max(0,right-left)/span*100)+'%');
   bar.classList.toggle('continues-left',r.start<start);bar.classList.toggle('continues-right',r.end>start+span);
   if(scheduled)bar.title=`${r.label.querySelector('a').textContent.trim()} · ${fmt(new Date(r.start),{dateStyle:'medium'})} – ${fmt(new Date(r.end-DAY),{dateStyle:'medium'})}${r.start<start?' · '+t('Continues before {0}',fmt(new Date(start),{day:'numeric',month:'short'})):''}${r.end>start+span?' · '+t('Continues after {0}',fmt(new Date(start+span),{day:'numeric',month:'short'})):''}`;
   bar.querySelectorAll('[data-start]').forEach(p=>{const a=parse(p.dataset.start),b=parse(p.dataset.end),duration=Math.max(0,Math.min(b,right)-Math.max(a,left));p.style.flexGrow=String(duration);p.style.minWidth=duration?'4px':'0';p.style.display=duration?'':'none';p.title=`${p.dataset.label}: ${fmt(new Date(a),{dateStyle:'medium'})} – ${fmt(new Date(b-DAY),{dateStyle:'medium'})} · ${t('{0} days left',Math.max(0,Math.ceil((b-today)/DAY)))}`;measure.font='600 11px '+getComputedStyle(p).fontFamily;const labelWidth=measure.measureText(p.dataset.label).width;p.classList.toggle('show-phase-label',duration/span*width>=labelWidth+16);});
  });
  scrollMin=Math.min(earliest-span*.05,start);
  const scrollEnd=Math.max(latest+span*.05,start+span);
  panContent.style.width=Math.max(panRail.clientWidth,(scrollEnd-scrollMin)/span*panRail.clientWidth)+'px';
  expectedScroll=(start-scrollMin)/span*panRail.clientWidth;
  panRail.scrollLeft=expectedScroll;
  root.dataset.timelinePainted='true';
  tools.querySelectorAll('button').forEach(b=>{const key=b.dataset.timelineAction;const selected=['Year','Quarter','Month','Week'].includes(key)?key===(level==='Fit'?effective:level):key===level.toLowerCase();b.setAttribute('aria-pressed',String(selected));});
 };
 const schedule=()=>{if(!frame)frame=requestAnimationFrame(render);};
 const setRange=(s,n,animate=false)=>{cancelAnimationFrame(inertia);const endSpan=Math.max(7*DAY,Math.min(maxSpan,n));controlTarget={start:s,span:endSpan};if(!animate||reduced.matches){start=s;span=endSpan;schedule();return;}const a=start,b=span,t=performance.now();const tick=now=>{const p=Math.min(1,(now-t)/250),e=1-(1-p)**3;start=a+(s-a)*e;span=b+(endSpan-b)*e;schedule();if(p<1)inertia=requestAnimationFrame(tick);};inertia=requestAnimationFrame(tick);};
 panRail.addEventListener('scroll',()=>{
  if(Math.abs(panRail.scrollLeft-expectedScroll)<1||!panRail.clientWidth)return;
  setRange(scrollMin+panRail.scrollLeft/panRail.clientWidth*span,span);
 },{passive:true});
 const zoom=(factor,x=.5,animate=false)=>{const n=Math.max(7*DAY,Math.min(maxSpan,span*factor)),r=rangeAt(start,span,n,x);setRange(r.start,r.span,animate);level= n<=7*DAY?'Week':n<=31*DAY?'Month':n<=92*DAY?'Quarter':'Year';};
 const action=key=>{if(controlTarget){cancelAnimationFrame(inertia);start=controlTarget.start;span=controlTarget.span;}if(key==='fit'){level='Fit';setRange(fitStart,fitSpan,true);}else if(key==='today')setRange(today-span/2,span,true);else if(key==='in'||key==='out')zoom(key==='in'?.5:2,.5,true);else{level=key;const n=({Year:365,Quarter:90,Month:30,Week:7})[key]*DAY;setRange(start+(span-n)/2,n,true);}};
 tools.addEventListener('click',e=>{const key=e.target.closest('button')?.dataset.timelineAction;if(key)action(key);});
 view.addEventListener('keydown',e=>{if(e.target.matches('input,select,textarea,button,a'))return;const keys={'+':'in','=':'in','-':'out','0':'fit',t:'today',T:'today'};if(keys[e.key]){e.preventDefault();action(keys[e.key]);}else if(['ArrowLeft','ArrowRight'].includes(e.key)){e.preventDefault();setRange(start+(e.key==='ArrowLeft'?-1:1)*span*.15,span,true);}});
 const xAt=e=>Math.max(0,Math.min(1,(e.clientX-axis.getBoundingClientRect().left)/axis.clientWidth));
 view.addEventListener('wheel',e=>{if(!e.ctrlKey&&!e.metaKey){const delta=e.shiftKey?(e.deltaX||e.deltaY):e.deltaX;if(delta&&(e.shiftKey||Math.abs(e.deltaX)>Math.abs(e.deltaY))){e.preventDefault();const scale=e.deltaMode===1?16:e.deltaMode===2?axis.clientWidth:1;setRange(start+delta*scale/axis.clientWidth*span,span);}return;}e.preventDefault();zoom(Math.exp(Math.max(-.3,Math.min(.3,e.deltaY*.004))),xAt(e));},{passive:false});
 view.addEventListener('pointerdown',e=>{if(!e.target.closest('.appraisal-roadmap-lane')||e.button>0)return;cancelAnimationFrame(inertia);pointers.set(e.pointerId,{x:e.clientX,y:e.clientY});moved=false;drag={x:e.clientX,start,last:e.clientX,time:performance.now(),velocity:0};});
 view.addEventListener('pointermove',e=>{if(!pointers.has(e.pointerId))return;const old=[...pointers.values()];pointers.set(e.pointerId,{x:e.clientX,y:e.clientY});const now=[...pointers.values()];if(now.length===2){const d=a=>Math.hypot(a[0].x-a[1].x,a[0].y-a[1].y);const center=(now[0].x+now[1].x)/2;zoom(d(old)/Math.max(1,d(now)),xAt({clientX:center}));moved=true;drag=null;}else if(drag){const dx=e.clientX-drag.x;if(Math.abs(dx)>5)moved=true;if(!moved)return;view.setPointerCapture(e.pointerId);const time=performance.now();drag.velocity=(e.clientX-drag.last)/Math.max(1,time-drag.time);drag.last=e.clientX;drag.time=time;setRange(drag.start-dx/axis.clientWidth*span,span);}});
 const release=e=>{pointers.delete(e.pointerId);if(moved&&drag&&!reduced.matches){let velocity=drag.velocity;const glide=()=>{if(Math.abs(velocity)<.02||!root.isConnected)return;start-=velocity*16/axis.clientWidth*span;velocity*=.9;schedule();inertia=requestAnimationFrame(glide);};inertia=requestAnimationFrame(glide);}drag=null;};
 view.addEventListener('pointerup',release);view.addEventListener('pointercancel',()=>{pointers.clear();drag=null;});
 view.addEventListener('click',e=>{if(moved){e.preventDefault();e.stopImmediatePropagation();moved=false;}else if(!e.target.closest('a'))e.target.closest('.appraisal-roadmap-lane')?.querySelector('a')?.click();},true);
 view.addEventListener('scroll',schedule,{passive:true});
 const resize=new ResizeObserver(()=>{if(!root.isConnected){resize.disconnect();cancelAnimationFrame(frame);cancelAnimationFrame(inertia);}else schedule();});resize.observe(view);
 rows.forEach(r=>{r.lane.querySelector('.appraisal-roadmap-bar').style.setProperty('--timeline-delay',Math.min(r.index*60,400)+'ms');});
 const form=root.querySelector('.appraisal-filters');
 const stageLabel=form.querySelector('select[name="State"]').closest('label');stageLabel.querySelector('span').textContent=t('Status');stageLabel.querySelector('option[value=""]').textContent=t('All statuses');
 const phaseLabel=document.createElement('label');phaseLabel.innerHTML='<span></span><select><option value=""></option><option value="0"></option><option value="1"></option><option value="2"></option><option value="3"></option><option value="period"></option></select>';phaseLabel.querySelector('span').textContent=t('Schedule phase');phaseLabel.querySelector('select').setAttribute('aria-label',t('Schedule phase'));[t('All phases'),t('Goal agreement'),t('Self-assessment'),t('Manager review'),t('HR finalization'),t('Review period only')].forEach((text,i)=>{phaseLabel.querySelectorAll('option')[i].textContent=text;});
 stageLabel.before(phaseLabel);
 phaseLabel.querySelector('select').addEventListener('change',e=>{
   allRows.forEach(r=>{r.label.remove();r.lane.remove();});
   rows=allRows.filter(r=>{const phases=[...r.lane.querySelectorAll('[data-start]')];const phase=phases.findIndex(p=>today>=parse(p.dataset.start)&&today<parse(p.dataset.end));return !e.target.value||(e.target.value==='period'?phases.length===0:phase===Number(e.target.value));});
   let empty=root.querySelector('[data-timeline-empty]');if(!empty){empty=document.createElement('p');empty.dataset.timelineEmpty='';empty.className='appraisal-empty';empty.textContent=t('No cycles match this schedule phase.');view.after(empty);}empty.hidden=rows.length>0;
   if(rows.length){const relevant=rows.filter(r=>r.lane.dataset.historical!=='true');const chosen=relevant.length?relevant:rows;const a=Math.min(...chosen.map(r=>r.start)),b=Math.max(...chosen.map(r=>r.end));const n=Math.max(7*DAY,(b-a)*1.1);fitStart=a-(n-b+a)/2;fitSpan=n;setRange(fitStart,fitSpan);}else schedule();
 });
 root.querySelector('.appraisal-filters').addEventListener('change',e=>{if(e.target.name==='State'||e.target.name==='Search')e.currentTarget.requestSubmit();});
 root.dataset.timelineReady='true';
 root.classList.add('interactive-roadmap','timeline-loading');requestAnimationFrame(()=>{render();root.classList.remove('timeline-loading');});
};
document.addEventListener('hrms:page-ready',window.hrmsTimeline);window.hrmsTimeline();
})();
