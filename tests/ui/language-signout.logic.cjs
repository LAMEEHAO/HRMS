const {test}=require('node:test');const assert=require('node:assert/strict');const fs=require('node:fs');const vm=require('node:vm');const path=require('node:path');
const root=path.resolve(__dirname,'../..');
test('language form is never bound to the sign-out confirmation',()=>{
 const source=fs.readFileSync(path.join(root,'wwwroot/js/sidebar-polish.js'),'utf8');
 const snippet=source.slice(source.indexOf(' const form=panel.querySelector'),source.indexOf(" cancel.addEventListener('click'"));
 const handlers={language:[],logout:[]};const language={addEventListener:(...a)=>handlers.language.push(a)},logout={addEventListener:(...a)=>handlers.logout.push(a)};
 const panel={querySelector:selector=>selector==='form[data-signout-form]'?logout:language};
 let opened=0,focused=0,closed=0;const error={hidden:false};
 const dialog={querySelector:selector=>selector==='[data-signout-error]'?error:{focus:()=>focused++},showModal:()=>opened++};
 vm.runInNewContext('(()=>{'+snippet+'})();',{panel,dialog,document:{body:{style:{overflow:''}}},close:()=>closed++});
 assert.equal(handlers.language.length,0);assert.equal(handlers.logout.length,1);
 let prevented=false;handlers.logout[0][1]({preventDefault:()=>prevented=true,stopPropagation:()=>{}});
 assert.equal(prevented,true);assert.equal(opened,1);assert.equal(focused,1);assert.equal(closed,1);
});
test('only the actual Logout form carries the sign-out binding',()=>{
 const markup=fs.readFileSync(path.join(root,'Pages/Shared/_DashboardProfileDropdown.cshtml'),'utf8');
 assert.match(markup,/<form[^>]*asp-page="\/Logout"[^>]*data-signout-form/);
 const language=fs.readFileSync(path.join(root,'Pages/Shared/_LanguageSwitcher.cshtml'),'utf8');
 assert.match(language,/action="~\/Language"/);assert.doesNotMatch(language,/data-signout-form|\/Logout/);
});
test('signalr bundle preserves window.t translator and still exposes window.signalR',()=>{
 const signalr=fs.readFileSync(path.join(root,'wwwroot/vendor/signalr/signalr.min.js'),'utf8');
 const sandbox={console,setTimeout,clearTimeout,URL,AbortController,TextEncoder,TextDecoder};
 sandbox.window=sandbox;sandbox.self=sandbox;sandbox.globalThis=sandbox;
 vm.runInNewContext('(function(w){w.t=function(s){return "T:"+s;};})(window);',sandbox);
 vm.runInNewContext(signalr,sandbox);
 assert.equal(typeof sandbox.t,'function');
 assert.equal(sandbox.t('Signing out...'),'T:Signing out...');
 assert.equal(typeof sandbox.signalR?.HubConnectionBuilder,'function');
});
test('sign-out confirm handler transitions label, posts logout and recovers safely if t is missing',async()=>{
 const source=fs.readFileSync(path.join(root,'wwwroot/js/sidebar-polish.js'),'utf8');
 const trLine=source.slice(source.indexOf(' const tr='),source.indexOf('\n',source.indexOf(' const tr=')));
 const confirmBlock=source.slice(source.indexOf(" confirm.addEventListener('click'"),source.indexOf(' // Enhance existing authorised links'));
 let handler,assigned='';
 const cancel={disabled:false,focused:0,focus(){this.focused++;}};
 const confirm={disabled:false,addEventListener:(ev,fn)=>{if(ev==='click')handler=fn;}};
 const label={textContent:'Sign out'},spinner={hidden:true},error={hidden:true,textContent:''};
 const form={action:'/Logout'};
 const sandbox={window:{},busy:false,cancel,confirm,label,spinner,error,form,FormData:function(){},
  fetch:async()=>({ok:true,redirected:true,url:'/Login'}),location:{assign:u=>{assigned=u;}}};
 vm.runInNewContext(trLine+'\n'+confirmBlock,sandbox);
 await handler();
 assert.equal(label.textContent,'Signing out...');
 assert.equal(assigned,'/Login');
});
