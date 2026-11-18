const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const vm=require('./helpers/localized-vm.cjs');
const root=path.resolve(__dirname,'../..');
const script=fs.readFileSync(path.join(root,'wwwroot/js/dashboard-back-to-top.js'),'utf8');

function setup({top=0,height=800,reduced=false,missing=false}={}) {
    const events={},classes=new Set(),attributes={},frames=[],calls=[],timers=new Map();
    let now=0,timerId=0;
    const button={dataset:{},classList:{toggle:(name,on)=>on?classes.add(name):classes.delete(name)},setAttribute:(name,value)=>attributes[name]=value,addEventListener:(name,fn)=>events['button:'+name]=fn};
    const scroller={scrollTop:top,clientHeight:height,addEventListener:(name,fn,options)=>{events['panel:'+name]=fn; events.scrollOptions=options;},scrollTo:options=>calls.push(options)};
    const context={document:{querySelector:selector=>missing?null:selector==='[data-back-to-top]'?button:scroller,addEventListener:(name,fn)=>events['document:'+name]=fn},window:{requestAnimationFrame:fn=>frames.push(fn),matchMedia:()=>({matches:reduced}),addEventListener:(name,fn)=>events['window:'+name]=fn,setTimeout:(fn,delay)=>{const id=++timerId;timers.set(id,{fn,at:now+delay});return id;},clearTimeout:id=>timers.delete(id)}};
    vm.runInNewContext(script,context);
    return {button,scroller,events,classes,attributes,frames,calls,context,timers,flush:()=>{while(frames.length)frames.shift()();},tick:ms=>{now+=ms;for(const [id,timer] of timers){if(timer.at<=now){timers.delete(id);timer.fn();}}}};
}
test('hidden and not keyboard-focusable until a meaningful dashboard scroll',()=>{
    const s=setup();
    assert.equal(s.button.disabled,true); assert.equal(s.button.tabIndex,-1); assert.equal(s.attributes['aria-hidden'],'true');
    s.scroller.scrollTop=639; s.events['panel:scroll'](); s.flush(); assert.equal(s.classes.has('is-visible'),false);
    s.scroller.scrollTop=640; s.events['panel:scroll'](); s.flush();
    assert.equal(s.classes.has('is-visible'),true); assert.equal(s.button.disabled,false); assert.equal(s.button.tabIndex,0); assert.equal(s.attributes['aria-hidden'],'false');
    s.scroller.scrollTop=0; s.events['panel:scroll'](); s.flush(); assert.equal(s.button.disabled,true);
});
test('uses the content panel, smooth scrolling and reduced-motion preference',()=>{
    for(const reduced of [false,true]){
        const s=setup({top:900,reduced}); s.events['button:click']();
        assert.equal(s.calls[0].top,0); assert.equal(s.calls[0].behavior,reduced?'instant':'smooth');
    }
});
test('short viewports still require 600px, and updates are passive and frame-batched',()=>{
    const s=setup({height:400,top:599}); assert.equal(s.button.disabled,true);
    assert.equal(s.events.scrollOptions.passive,true);
    s.scroller.scrollTop=600; s.events['panel:scroll'](); s.events['panel:scroll'](); assert.equal(s.frames.length,1); s.flush(); assert.equal(s.button.disabled,false);
    s.scroller.scrollTop=0; s.events['document:hrms:page-ready'](); s.flush(); assert.equal(s.button.disabled,true);
    s.scroller.scrollTop=700; s.events['panel:scroll'](); s.flush(); assert.equal(s.button.disabled,false);
    s.events['window:resize'](); s.flush(); assert.equal(s.button.disabled,false);
    s.events['window:pageshow'](); s.flush();
});
test('fades out after two idle seconds and reappears when scrolling resumes',()=>{
    const s=setup({top:900}); assert.equal(s.button.disabled,true);
    s.events['panel:scroll'](); s.flush(); assert.equal(s.button.disabled,false);
    s.tick(1999); s.flush(); assert.equal(s.button.disabled,false);
    s.tick(1); s.flush(); assert.equal(s.classes.has('is-visible'),false);
    assert.equal(s.button.disabled,true); assert.equal(s.button.tabIndex,-1); assert.equal(s.attributes['aria-hidden'],'true');
    s.events['panel:scroll'](); s.flush(); assert.equal(s.classes.has('is-visible'),true);
    s.tick(1500); s.events['panel:scroll'](); s.flush(); assert.equal(s.timers.size,1);
    s.tick(1000); s.flush(); assert.equal(s.button.disabled,false);
    s.tick(1000); s.flush(); assert.equal(s.button.disabled,true);
    s.events['window:resize'](); s.flush(); assert.equal(s.button.disabled,true);
});
test('hover and keyboard focus keep the button available, but never near the top',()=>{
    for(const [enter,leave] of [['pointerenter','pointerleave'],['focus','blur']]){
        const s=setup({top:900}); s.events['panel:scroll'](); s.flush();
        s.events['button:'+enter](); s.tick(2000); s.flush(); assert.equal(s.button.disabled,false);
        s.events['button:'+leave](); s.flush(); assert.equal(s.button.disabled,true);
        s.events['button:'+enter](); s.scroller.scrollTop=0; s.events['panel:scroll'](); s.flush(); assert.equal(s.button.disabled,true);
    }
});
test('navigation resets activity and stale idle timers without flashing on a different page',()=>{
    const s=setup({top:900}); s.events['panel:scroll'](); s.flush();
    s.events['document:hrms:page-ready'](); s.flush(); assert.equal(s.button.disabled,true); assert.equal(s.timers.size,0);
    s.events['panel:scroll'](); s.flush(); assert.equal(s.button.disabled,false);
    s.events['window:pageshow'](); s.flush(); assert.equal(s.button.disabled,true); assert.equal(s.timers.size,0);
});
test('safe when absent, singleton initialization, accessible layout and responsive circular style',()=>{
    assert.doesNotThrow(()=>setup({missing:true}));
    const s=setup(); vm.runInNewContext(script,s.context); assert.equal(s.frames.length,0);
    const layout=fs.readFileSync(path.join(root,'Pages/Shared/_DashboardLayout.cshtml'),'utf8');
    assert.equal((layout.match(/data-back-to-top/g)||[]).length,1);
    assert.match(layout,/type="button"\s+data-back-to-top\s+disabled\s+tabindex="-1"\s+aria-hidden="true"\s+aria-label="@L\["Back to top"\]"/);
    const css=fs.readFileSync(path.join(root,'wwwroot/css/dashboard-back-to-top.css'),'utf8');
    assert.match(css,/border-radius: 50%/); assert.match(css,/prefers-reduced-motion/); assert.match(css,/:focus-visible/); assert.match(css,/width: 44px/);
});
