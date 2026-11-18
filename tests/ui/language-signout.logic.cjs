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
